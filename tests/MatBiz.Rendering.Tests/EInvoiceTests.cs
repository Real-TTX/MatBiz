using System.Globalization;
using System.Text;
using System.Xml.Linq;
using MatBiz.Rendering.EInvoicing;
using UglyToad.PdfPig;
using static MatBiz.Rendering.Tests.EInvoiceSamples;

namespace MatBiz.Rendering.Tests;

/// <summary>The writer of e-invoices (V-08): every category, discounts, gross documents, corrections, units, and the XML inside the PDF.</summary>
public sealed class EInvoiceTests
{
    static EInvoiceTests() => RenderingSetup.Configure();

    public static TheoryData<string, string?, string?> Categories => new()
    {
        { "S", null, null },
        { "Z", null, null },
        { "E", "Gem\u00e4\u00df \u00a7 19 UStG wird keine Umsatzsteuer berechnet.", null },
        { "AE", "Steuerschuldnerschaft des Leistungsempf\u00e4ngers", "VATEX-EU-AE" },
        { "K", "Steuerfreie innergemeinschaftliche Lieferung", "VATEX-EU-IC" },
        { "G", "Steuerfreie Ausfuhrlieferung", "VATEX-EU-G" },
        { "O", "Nicht im Inland steuerbare Leistung", "VATEX-EU-O" },
    };

    [Theory]
    [MemberData(nameof(Categories))]
    public void Every_tax_category_is_written_with_its_exemption_reason(string code, string? reason, string? exemptionCode)
    {
        var category = Enum.Parse<EInvoiceCategory>(code);
        var percent = category == EInvoiceCategory.S ? 19m : 0m;
        var tax = category == EInvoiceCategory.S ? 19m : 0m;
        var buyer = Buyer() with { VatId = category is EInvoiceCategory.AE or EInvoiceCategory.K ? "ATU12345678" : null };
        if (category is EInvoiceCategory.K or EInvoiceCategory.G)
        {
            buyer = buyer with { Address = category == EInvoiceCategory.K ? new EInvoiceAddress("Ring 2", null, "1010", "Wien", "AT") : new EInvoiceAddress("Gasse 3", null, "8001", "Z\u00fcrich", "CH") };
        }

        var data = Standard() with
        {
            Number = "RE-2026-" + code,
            Buyer = buyer,
            Lines = [Line(1, "Leistung " + code, 1, 100m, 100m, category, percent)],
            Taxes = [new EInvoiceTax(category, percent, 100m, tax, reason, exemptionCode)],
            Totals = new EInvoiceTotals(100m, 0m, 100m, tax, 100m + tax, 100m + tax),
        };
        Assert.Empty(EInvoiceRules.Check(data, EInvoiceProfile.XRechnung));

        var xml = EInvoiceWriter.Xml(data, EInvoiceProfile.XRechnung);
        Keep("category-" + code, xml);
        var breakdown = Assert.Single(Read(xml).Descendants(Ram + "ApplicableTradeTax"), t => t.Parent?.Name == Ram + "ApplicableHeaderTradeSettlement");
        Assert.Equal(code, breakdown.Element(Ram + "CategoryCode")?.Value);
        Assert.Equal(reason, breakdown.Element(Ram + "ExemptionReason")?.Value);
        Assert.Equal(exemptionCode, breakdown.Element(Ram + "ExemptionReasonCode")?.Value);
        Assert.Equal(tax, Amount(breakdown.Element(Ram + "CalculatedAmount")));
        var lineTax = Read(xml).Descendants(Ram + "SpecifiedLineTradeSettlement").Single().Element(Ram + "ApplicableTradeTax")!;
        Assert.Equal(code, lineTax.Element(Ram + "CategoryCode")?.Value);
        if (category is EInvoiceCategory.K)
        {
            Assert.Equal("AT", Read(xml).Descendants(Ram + "ShipToTradeParty").Single().Descendants(Ram + "CountryID").Single().Value);
        }
    }

    [Fact]
    public void A_document_discount_is_an_allowance_per_rate()
    {
        // 1 000 at 19 % and 200 at 7 %, 10 % off the document: 100 and 20
        var data = Standard() with
        {
            Number = "RE-2026-0043",
            Lines =
            [
                Line(1, "Verst\u00e4rker", 2, 500m, 1000m),
                Line(2, "Fachbuch", 4, 50m, 200m, percent: 7m),
            ],
            Allowances =
            [
                new EInvoiceAllowance(EInvoiceCategory.S, 19m, 100m, 1000m, 10m),
                new EInvoiceAllowance(EInvoiceCategory.S, 7m, 20m, 200m, 10m),
            ],
            Taxes = [new EInvoiceTax(EInvoiceCategory.S, 19m, 900m, 171m), new EInvoiceTax(EInvoiceCategory.S, 7m, 180m, 12.60m)],
            Totals = new EInvoiceTotals(1200m, 120m, 1080m, 183.60m, 1263.60m, 1263.60m),
            PaymentTerms = new EInvoicePaymentTerms("Zahlbar bis 05.01.2027", 2m, 7),
        };
        Assert.Empty(EInvoiceRules.Check(data, EInvoiceProfile.XRechnung));

        var xml = EInvoiceWriter.Xml(data, EInvoiceProfile.XRechnung);
        Keep("document-discount-two-rates", xml);
        var doc = Read(xml);
        var allowances = doc.Descendants(Ram + "SpecifiedTradeAllowanceCharge").Where(a => a.Parent?.Name == Ram + "ApplicableHeaderTradeSettlement").ToList();
        Assert.Equal(2, allowances.Count);
        Assert.All(allowances, a => Assert.Equal("false", a.Element(Ram + "ChargeIndicator")?.Element(Udt + "Indicator")?.Value));
        Assert.Equal([100m, 20m], allowances.Select(a => Amount(a.Element(Ram + "ActualAmount"))));
        Assert.Equal(["19", "7"], allowances.Select(a => Percent(a.Element(Ram + "CategoryTradeTax")?.Element(Ram + "RateApplicablePercent"))));
        Assert.Equal(120m, Amount(doc.Descendants(Ram + "AllowanceTotalAmount").Single()));
        Assert.Contains("#SKONTO#TAGE=7#PROZENT=2.00#", doc.Descendants(Ram + "SpecifiedTradePaymentTerms").Single().Element(Ram + "Description")?.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void A_gross_document_is_written_net_and_the_totals_agree()
    {
        // entered gross: 119,00 and 10,70 (7 %), 5 % off the line of 119,00; the kernel turns them into net amounts that add up to its tax lines
        var data = Standard() with
        {
            Number = "RE-2026-0044",
            Lines =
            [
                Line(1, "Kabel", 1, 100m, 95m) with { DiscountPercent = 5m, DiscountAmount = 5m },
                Line(2, "Fachbuch", 1, 10m, 10m, percent: 7m),
            ],
            Taxes = [new EInvoiceTax(EInvoiceCategory.S, 19m, 95m, 18.05m), new EInvoiceTax(EInvoiceCategory.S, 7m, 10m, 0.70m)],
            Totals = new EInvoiceTotals(105m, 0m, 105m, 18.75m, 123.75m, 123.75m),
        };
        Assert.Empty(EInvoiceRules.Check(data, EInvoiceProfile.XRechnung));

        var doc = Read(EInvoiceWriter.Xml(data, EInvoiceProfile.XRechnung));
        var sums = doc.Descendants(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Single();
        Assert.Equal(105m, Amount(sums.Element(Ram + "LineTotalAmount")));
        Assert.Equal(105m, Amount(sums.Element(Ram + "TaxBasisTotalAmount")));
        Assert.Equal(18.75m, Amount(sums.Element(Ram + "TaxTotalAmount")));
        Assert.Equal(123.75m, Amount(sums.Element(Ram + "GrandTotalAmount")));
        Assert.Equal(105m, doc.Descendants(Ram + "SpecifiedTradeSettlementLineMonetarySummation").Sum(s => Amount(s.Element(Ram + "LineTotalAmount"))));
        var lineDiscount = doc.Descendants(Ram + "SpecifiedLineTradeSettlement").First().Element(Ram + "SpecifiedTradeAllowanceCharge")!;
        Assert.Equal(5m, Amount(lineDiscount.Element(Ram + "ActualAmount")));
        Assert.Equal(100m, Amount(lineDiscount.Element(Ram + "BasisAmount")));
    }

    [Fact]
    public void A_cancellation_names_the_invoice_it_corrects()
    {
        var data = Standard() with
        {
            Number = "RE-2026-0045",
            Kind = EInvoiceKind.Correction,
            CorrectedInvoiceNumber = "RE-2026-0042",
            CorrectedInvoiceDate = new DateOnly(2026, 12, 22),
            Lines = [Line(1, "Verst\u00e4rker", -2, 500m, -1000m), Line(2, "Einmessen", -3, 100m, -300m, unit: "Std")],
            Taxes = [new EInvoiceTax(EInvoiceCategory.S, 19m, -1300m, -247m)],
            Totals = new EInvoiceTotals(-1300m, 0m, -1300m, -247m, -1547m, -1547m),
            PaymentTerms = null,
        };
        Assert.Empty(EInvoiceRules.Check(data, EInvoiceProfile.XRechnung));

        var xml = EInvoiceWriter.Xml(data, EInvoiceProfile.XRechnung);
        Keep("cancellation", xml);
        var doc = Read(xml);
        Assert.Equal("384", doc.Root!.Element(Rsm + "ExchangedDocument")!.Element(Ram + "TypeCode")!.Value);
        var reference = doc.Descendants(Ram + "InvoiceReferencedDocument").Single();
        Assert.Equal("RE-2026-0042", reference.Element(Ram + "IssuerAssignedID")?.Value);
        Assert.Equal(-1547m, Amount(doc.Descendants(Ram + "GrandTotalAmount").Single()));

        // without terms nothing is to be paid, so no terms at all: never an empty description (PEPPOL-EN16931-R008: no empty elements)
        Assert.Empty(doc.Descendants(Ram + "SpecifiedTradePaymentTerms"));
        Assert.DoesNotContain(doc.Descendants(), e => !e.HasElements && !e.HasAttributes && string.IsNullOrWhiteSpace(e.Value));

        // an invoice with a due date but no terms says until when
        var due = Read(EInvoiceWriter.Xml(Standard() with { PaymentTerms = null }, EInvoiceProfile.XRechnung)).Descendants(Ram + "SpecifiedTradePaymentTerms").Single();
        Assert.Equal("Zahlbar bis 05.01.2027", due.Element(Ram + "Description")?.Value.Trim());
        Assert.Equal("20270105", due.Descendants(Udt + "DateTimeString").Single().Value);
    }

    [Fact]
    public void A_reverse_charge_names_the_buyers_vat_id()
    {
        // § 13b: building work for a German contractor, the buyer owes the tax
        var data = Standard() with
        {
            Number = "RE-2026-0046",
            Buyer = Buyer() with { Name = "Bau Muster GmbH", VatId = "DE987654321" },
            Lines = [Line(1, "Elektroinstallation", 10, 80m, 800m, EInvoiceCategory.AE, 0m, "Std")],
            Taxes = [new EInvoiceTax(EInvoiceCategory.AE, 0m, 800m, 0m, "Steuerschuldnerschaft des Leistungsempf\u00e4ngers (\u00a7 13b UStG)", "VATEX-EU-AE")],
            Totals = new EInvoiceTotals(800m, 0m, 800m, 0m, 800m, 800m),
        };
        Assert.Empty(EInvoiceRules.Check(data, EInvoiceProfile.XRechnung));

        var xml = EInvoiceWriter.Xml(data, EInvoiceProfile.XRechnung);
        Keep("reverse-charge-13b", xml);
        Assert.Contains("DE987654321", Encoding.UTF8.GetString(xml), StringComparison.Ordinal);
    }

    [Fact]
    public void The_standard_invoice_is_an_xrechnung_and_a_zugferd_of_en16931()
    {
        var xrechnung = EInvoiceWriter.Xml(Standard(), EInvoiceProfile.XRechnung);
        Keep("standard", xrechnung);
        Assert.Contains("xrechnung", Encoding.UTF8.GetString(xrechnung), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("04011000-12345-03", Read(xrechnung).Descendants(Ram + "BuyerReference").Single().Value);

        var zugferd = EInvoiceWriter.Xml(Standard(), EInvoiceProfile.ZugferdEn16931);
        Keep("zugferd-standard", zugferd);
        Assert.Equal("urn:cen.eu:en16931:2017", Read(zugferd).Descendants(Ram + "GuidelineSpecifiedDocumentContextParameter").Single().Element(Ram + "ID")?.Value);
    }

    [Theory]
    [InlineData("Stk", "H87")]
    [InlineData("St\u00fcck", "H87")]
    [InlineData("Std.", "HUR")]
    [InlineData("Stunden", "HUR")]
    [InlineData("hour", "HUR")]
    [InlineData("Tag", "DAY")]
    [InlineData("Monat", "MON")]
    [InlineData("pauschal", "LS")]
    [InlineData("kg", "KGM")]
    [InlineData("m\u00b2", "MTK")]
    [InlineData("m\u00b3", "MTQ")]
    [InlineData("lfm", "MTR")]
    [InlineData("Running metre", "MTR")]
    [InlineData("Satz", "SET")]
    [InlineData("t", "TNE")]
    [InlineData("HUR", "HUR")]
    [InlineData("KGM", "KGM")]
    [InlineData("Kiste", "C62")]
    [InlineData("10", "C62")]
    [InlineData("100", "C62")]
    [InlineData("500", "C62")]
    [InlineData("H87", "H87")]
    [InlineData("XYZ", "C62")]
    [InlineData("", "C62")]
    [InlineData(null, "C62")]
    public void Units_become_codes_and_unknown_ones_are_C62(string? unit, string code)
    {
        Assert.Equal(code, EInvoiceWriter.Unit(unit));
        var data = Standard() with { Lines = [Line(1, "Teil", 1, 1300m, 1300m, unit: unit)] };
        var written = Read(EInvoiceWriter.Xml(data, EInvoiceProfile.ZugferdEn16931)).Descendants(Ram + "BilledQuantity").Single();
        Assert.Equal(code, written.Attribute("unitCode")?.Value);
    }

    [Fact]
    public void A_negative_price_becomes_a_negative_quantity()
    {
        var data = Standard() with
        {
            Lines = [Line(1, "Ger\u00e4t", 1, 1400m, 1400m), Line(2, "Gutschein", 1, -100m, -100m)],
        };
        var lines = Read(EInvoiceWriter.Xml(data, EInvoiceProfile.XRechnung)).Descendants(Ram + "IncludedSupplyChainTradeLineItem").ToList();
        Assert.Equal(-1m, Amount(lines[1].Descendants(Ram + "BilledQuantity").Single()));
        Assert.Equal(100m, Amount(lines[1].Descendants(Ram + "NetPriceProductTradePrice").Single().Element(Ram + "ChargeAmount")));
        Assert.Equal(-100m, Amount(lines[1].Descendants(Ram + "LineTotalAmount").Single()));
    }

    [Fact]
    public void Every_text_exists_in_both_languages()
    {
        var de = EInvoiceTexts.For("de").All;
        var en = EInvoiceTexts.For("en").All;
        Assert.Equal(de.Keys.Order(StringComparer.Ordinal), en.Keys.Order(StringComparer.Ordinal));
        Assert.All(EInvoiceFindings.All, code => Assert.True(de.ContainsKey("Finding." + code) || de.Keys.Any(k => k.StartsWith("Finding." + code + ".", StringComparison.Ordinal)), code));
        Assert.All(de, pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value) || string.IsNullOrWhiteSpace(en[pair.Key]), pair.Key));
    }

    internal static decimal Amount(XElement? element) => decimal.Parse(element?.Value ?? "0", CultureInfo.InvariantCulture);

    private static string Percent(XElement? element) => Amount(element).ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>
/// The XML inside the PDF: QuestPDF draws and its document operation (qpdf) embeds. Alone, after the other classes, so that no drawing runs at the
/// same moment as the embedding (the paper's tests draw in parallel and once lost the letters of a font while this ran).
/// </summary>
[Collection(EmbedCollection.Name)]
public sealed class EInvoicePdfTests
{
    static EInvoicePdfTests() => RenderingSetup.Configure();

    [Fact]
    public void The_xml_goes_into_the_pdf_as_factur_x()
    {
        var xml = EInvoiceWriter.Xml(Standard(), EInvoiceProfile.ZugferdEn16931);
        var pdf = EInvoiceWriter.Embed(DocumentPdf.Render(Samples.Invoice(), Samples.Stationery(), pdfA: true), xml);
        KeepPdf("zugferd-standard", pdf);

        using var document = PdfDocument.Open(pdf);
        Assert.True(document.Advanced.TryGetEmbeddedFiles(out var files));
        var file = Assert.Single(files, f => f.Name == EInvoiceWriter.AttachmentName);
        Assert.Equal(xml, file.Bytes.ToArray());
        Assert.Contains("CrossIndustryInvoice", Encoding.UTF8.GetString([.. file.Bytes]), StringComparison.Ordinal);
    }
}

/// <summary>The tests that embed, run without parallel company.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EmbedCollection
{
    public const string Name = "embed";
}
