using System.Text;
using System.Xml.Linq;
using MatBiz.Rendering.EInvoicing;
using static MatBiz.Rendering.Tests.EInvoiceSamples;

namespace MatBiz.Rendering.Tests;

/// <summary>What the review of V-08 found in the package: discounts, countries, category O, places of delivery, characters, addresses, sellers.</summary>
public sealed class EInvoiceReviewTests
{
    [Fact]
    public void A_discount_whose_percent_does_not_give_its_amount_is_found_and_written_without_percent()
    {
        // 10 % of 8.40 is 0.84, not 0.81 (PEPPOL-EN16931-R040 allows 0.02)
        var wrong = Standard() with
        {
            Lines = [Line(1, "Kabel", 1, 8.4034m, 7.59m) with { DiscountPercent = 10m, DiscountAmount = 0.81m }, Line(2, "Rest", 1, 1292.41m, 1292.41m)],
        };
        var finding = Assert.Single(EInvoiceRules.Check(wrong, EInvoiceProfile.XRechnung));
        Assert.Equal((EInvoiceFindings.LineDiscountMismatch, "Lines.DiscountAmount"), (finding.Code, finding.Field));
        Assert.Contains("0.84", finding.Text("de"), StringComparison.Ordinal);

        // the amount alone: neither basis nor percent (R041, R042), and the rules are content
        var amountOnly = wrong with { Lines = [wrong.Lines[0] with { DiscountPercent = 0m }, wrong.Lines[1]] };
        Assert.Empty(EInvoiceRules.Check(amountOnly, EInvoiceProfile.XRechnung));
        var allowance = Read(EInvoiceWriter.Xml(amountOnly, EInvoiceProfile.XRechnung)).Descendants(Ram + "SpecifiedLineTradeSettlement").First()
            .Element(Ram + "SpecifiedTradeAllowanceCharge")!;
        Assert.Equal("0.81", allowance.Element(Ram + "ActualAmount")?.Value);
        Assert.Null(allowance.Element(Ram + "BasisAmount"));
        Assert.Null(allowance.Element(Ram + "CalculationPercent"));

        // the same for the discount of the document
        var document = Standard() with
        {
            Allowances = [new EInvoiceAllowance(EInvoiceCategory.S, 19m, 100m, 1300m, 10m)],
            Taxes = [new EInvoiceTax(EInvoiceCategory.S, 19m, 1200m, 228m)],
            Totals = new EInvoiceTotals(1300m, 100m, 1200m, 228m, 1428m, 1428m),
        };
        Assert.Equal(EInvoiceFindings.AllowanceMismatch, Assert.Single(EInvoiceRules.Check(document, EInvoiceProfile.ZugferdEn16931)).Code);
    }

    [Theory]
    [InlineData("EL", "GR")]
    [InlineData("el", "GR")]
    [InlineData("UK", "GB")]
    [InlineData("XK", "1A")]
    [InlineData("AT", "AT")]
    public void A_country_is_written_as_the_code_of_the_e_invoice(string typed, string written)
    {
        var data = Standard() with { Buyer = Buyer() with { Address = new EInvoiceAddress("Odos 1", null, "10431", "Athen", typed) } };
        Assert.Empty(EInvoiceRules.Check(data, EInvoiceProfile.XRechnung));
        var xml = EInvoiceWriter.Xml(data, EInvoiceProfile.XRechnung);
        Assert.Equal(written, Read(xml).Descendants(Ram + "BuyerTradeParty").Single().Descendants(Ram + "CountryID").Single().Value);
        if (typed == "XK")
        {
            Keep("country-kosovo", xml);
        }
    }

    [Fact]
    public void An_unknown_country_or_currency_is_found_and_never_written_as_another_one()
    {
        var data = Standard() with
        {
            Currency = "RMB",
            Buyer = Buyer() with { Address = new EInvoiceAddress("Street 1", null, "12345", "Somewhere", "XX") },
            DeliverTo = new EInvoiceAddress("Ring 2", null, "1010", "Wien", "Austria"),
        };
        var findings = EInvoiceRules.Check(data, EInvoiceProfile.ZugferdEn16931);
        Assert.Equal(
            [
                (EInvoiceFindings.CountryUnknown, "Buyer.Address.Country"),
                (EInvoiceFindings.CountryUnknown, "DeliverTo.Country"),
                (EInvoiceFindings.CurrencyUnknown, "Currency"),
            ],
            findings.Select(f => (f.Code, f.Field!)));
        Assert.Contains("Rechnungsanschrift", findings[0].Text("de"), StringComparison.Ordinal);
        Assert.Contains("\u201eXX\u201c", findings[0].Text("de"), StringComparison.Ordinal);
        Assert.Contains("Lieferanschrift", findings[1].Text("de"), StringComparison.Ordinal);
        Assert.Contains("RMB", findings[2].Text("en"), StringComparison.Ordinal);

        Assert.Throws<ArgumentException>(() => EInvoiceWriter.Xml(Standard() with { Currency = "RMB" }, EInvoiceProfile.ZugferdEn16931));
        Assert.Throws<ArgumentException>(() => EInvoiceWriter.Xml(Standard() with { Buyer = data.Buyer }, EInvoiceProfile.ZugferdEn16931));
    }

    [Fact]
    public void Outside_scope_with_a_document_discount_names_no_rate_in_the_discount()
    {
        var data = Standard() with
        {
            Number = "RE-2026-O10",
            Buyer = Buyer() with { Address = new EInvoiceAddress("Gasse 3", null, "8001", "Z\u00fcrich", "CH") },
            Lines = [Line(1, "Beratung", 10, 100m, 1000m, EInvoiceCategory.O, 0m, "Std")],
            Allowances = [new EInvoiceAllowance(EInvoiceCategory.O, 0m, 100m, 1000m, 10m, "Treue")],
            Taxes = [new EInvoiceTax(EInvoiceCategory.O, 0m, 900m, 0m, "Nicht im Inland steuerbare Leistung", "VATEX-EU-O")],
            Totals = new EInvoiceTotals(1000m, 100m, 900m, 0m, 900m, 900m),
        };
        Assert.Empty(EInvoiceRules.Check(data, EInvoiceProfile.XRechnung));
        foreach (var profile in new[] { EInvoiceProfile.XRechnung, EInvoiceProfile.ZugferdEn16931 })
        {
            var xml = EInvoiceWriter.Xml(data, profile);
            Keep(profile == EInvoiceProfile.XRechnung ? "category-O-discount" : "zugferd-category-O-discount", xml);
            var tax = Read(xml).Descendants(Ram + "SpecifiedTradeAllowanceCharge").Single(a => a.Parent?.Name == Ram + "ApplicableHeaderTradeSettlement")
                .Element(Ram + "CategoryTradeTax")!;
            Assert.Equal("O", tax.Element(Ram + "CategoryCode")?.Value);
            Assert.Null(tax.Element(Ram + "RateApplicablePercent"));
            Assert.StartsWith("<?xml", Encoding.UTF8.GetString(xml), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void An_XRechnung_needs_postal_code_and_city_of_the_place_of_delivery()
    {
        var gap = Standard() with { DeliverTo = new EInvoiceAddress(null, null, null, "Musterhausen", "DE", "Baustelle Kita Nord") };
        var finding = Assert.Single(EInvoiceRules.Check(gap, EInvoiceProfile.XRechnung));
        Assert.Equal((EInvoiceFindings.DeliverToAddressMissing, "DeliverTo"), (finding.Code, finding.Field));
        Assert.Empty(EInvoiceRules.Check(gap, EInvoiceProfile.ZugferdEn16931));

        var complete = Standard() with { DeliverTo = new EInvoiceAddress("Nordweg 5", null, "12346", "Musterhausen", "DE", "Baustelle Kita Nord") };
        Assert.Empty(EInvoiceRules.Check(complete, EInvoiceProfile.XRechnung));
        var xml = EInvoiceWriter.Xml(complete, EInvoiceProfile.XRechnung);
        Keep("deliver-to", xml);
        var place = Read(xml).Descendants(Ram + "ShipToTradeParty").Single();
        Assert.Equal("Baustelle Kita Nord", place.Element(Ram + "Name")?.Value);
        Assert.Equal("12346", place.Descendants(Ram + "PostcodeCode").Single().Value);
    }

    [Fact]
    public void Characters_xml_forbids_do_not_stop_the_e_invoice()
    {
        var data = Standard() with
        {
            Number = "RE-2026-0047",
            Notes = ["Betreff\fmit Seitenumbruch", "\u0001"],
            Lines =
            [
                Line(1, "Kabel\u000Bschwarz", 2, 500m, 1000m) with { Description = "Zeile 1\u000BZeile 2\u0002 \ud83d\ude00" },
                Line(2, "Einmessen", 3, 100m, 300m, unit: "Std"),
            ],
        };
        Assert.Equal("Zeile 1\nZeile 2 \ud83d\ude00", EInvoiceText.Clean(data.Lines[0].Description));
        Assert.Null(EInvoiceText.Clean("\u0001\u0002"));
        Assert.Empty(EInvoiceRules.Check(data, EInvoiceProfile.XRechnung));

        var xml = EInvoiceWriter.Xml(data, EInvoiceProfile.XRechnung);
        Keep("control-characters", xml);
        var line = Read(xml).Descendants(Ram + "IncludedSupplyChainTradeLineItem").First();
        Assert.Equal("Kabel\nschwarz", line.Descendants(Ram + "Name").First().Value);
        Assert.Equal("Zeile 1\nZeile 2 \ud83d\ude00", line.Descendants(Ram + "Description").First().Value);
        Assert.Equal(["Betreff\nmit Seitenumbruch"], Read(xml).Descendants(Ram + "IncludedNote").Select(n => n.Element(Ram + "Content")!.Value));

        // a name of nothing but such characters is no name
        Assert.Contains(EInvoiceRules.Check(data with { Buyer = Buyer() with { Name = "\u0001" } }, EInvoiceProfile.XRechnung), f => f.Code == EInvoiceFindings.BuyerNameMissing);
    }

    [Fact]
    public void A_buyer_without_street_or_without_postal_code_abroad_is_accepted()
    {
        // an authority with a large-customer postal code and no street
        var authority = Standard() with { Buyer = Buyer() with { Address = new EInvoiceAddress(null, null, "90327", "N\u00fcrnberg", "DE") } };
        Assert.Empty(EInvoiceRules.Check(authority, EInvoiceProfile.XRechnung));
        Assert.Empty(EInvoiceRules.Check(authority, EInvoiceProfile.ZugferdEn16931));
        Keep("large-customer-address", EInvoiceWriter.Xml(authority, EInvoiceProfile.XRechnung));

        // Hong Kong has no postal codes: fine for ZUGFeRD, an XRechnung asks for one (BR-DE-9)
        var hongKong = Standard() with
        {
            Number = "RE-2026-0048",
            Buyer = Buyer() with { Name = "Harbour Audio Ltd.", Address = new EInvoiceAddress("1 Queen's Road Central", null, null, "Hong Kong", "HK"), VatId = null },
            Lines = [Line(1, "Verst\u00e4rker", 2, 500m, 1000m, EInvoiceCategory.G, 0m), Line(2, "Kabel", 3, 100m, 300m, EInvoiceCategory.G, 0m)],
            Taxes = [new EInvoiceTax(EInvoiceCategory.G, 0m, 1300m, 0m, "Steuerfreie Ausfuhrlieferung", "VATEX-EU-G")],
            Totals = new EInvoiceTotals(1300m, 0m, 1300m, 0m, 1300m, 1300m),
        };
        Assert.Empty(EInvoiceRules.Check(hongKong, EInvoiceProfile.ZugferdEn16931));
        Assert.Equal(EInvoiceFindings.BuyerAddressMissing, Assert.Single(EInvoiceRules.Check(hongKong, EInvoiceProfile.XRechnung)).Code);
        Keep("zugferd-hong-kong", EInvoiceWriter.Xml(hongKong, EInvoiceProfile.ZugferdEn16931));

        // Ireland: an address is complete without its Eircode (ZUGFeRD)
        Assert.Empty(EInvoiceRules.Check(Standard() with { Buyer = Buyer() with { Address = new EInvoiceAddress("12 Main Street", null, null, "Kilkenny", "IE") } }, EInvoiceProfile.ZugferdEn16931));

        // a German buyer without postal code is still incomplete, also for ZUGFeRD; so is one without a city
        Assert.Single(EInvoiceRules.Check(Standard() with { Buyer = Buyer() with { Address = new EInvoiceAddress("Weg 1", null, null, "Musterhausen", "DE") } }, EInvoiceProfile.ZugferdEn16931));
        Assert.Single(EInvoiceRules.Check(hongKong with { Buyer = hongKong.Buyer with { Address = new EInvoiceAddress("1 Queen's Road", null, null, null, "HK") } }, EInvoiceProfile.ZugferdEn16931));
    }

    [Fact]
    public void A_seller_with_only_a_tax_number_is_identified_by_it()
    {
        var data = Standard() with { Number = "RE-2026-0049", Seller = Seller() with { VatId = null } };
        Assert.Empty(EInvoiceRules.Check(data, EInvoiceProfile.XRechnung));
        var xml = EInvoiceWriter.Xml(data, EInvoiceProfile.XRechnung);
        Keep("seller-tax-number-only", xml);
        Assert.Equal("37/123/45678", Read(xml).Descendants(Ram + "SellerTradeParty").Single().Element(Ram + "ID")?.Value);

        // with a VAT id it names the seller (BT-31), no identifier besides
        Assert.Null(Read(EInvoiceWriter.Xml(Standard(), EInvoiceProfile.XRechnung)).Descendants(Ram + "SellerTradeParty").Single().Element(Ram + "ID"));
    }

    [Fact]
    public void An_export_needs_the_vat_id_of_the_seller()
    {
        var export = Standard() with
        {
            Seller = Seller() with { VatId = null },
            Buyer = Buyer() with { Address = new EInvoiceAddress("Gasse 3", null, "8001", "Z\u00fcrich", "CH") },
            Lines = [Line(1, "Verst\u00e4rker", 2, 650m, 1300m, EInvoiceCategory.G, 0m)],
            Taxes = [new EInvoiceTax(EInvoiceCategory.G, 0m, 1300m, 0m, "Steuerfreie Ausfuhrlieferung", "VATEX-EU-G")],
            Totals = new EInvoiceTotals(1300m, 0m, 1300m, 0m, 1300m, 1300m),
        };
        var finding = Assert.Single(EInvoiceRules.Check(export, EInvoiceProfile.ZugferdEn16931));
        Assert.Equal((EInvoiceFindings.ExportSellerVatIdMissing, "Seller.VatId"), (finding.Code, finding.Field));
        Assert.Contains("USt-IdNr.", finding.Text("de"), StringComparison.Ordinal);
        Keep("export", EInvoiceWriter.Xml(export with { Seller = Seller() }, EInvoiceProfile.XRechnung));
    }

    [Fact]
    public void Outside_scope_asks_for_the_tax_number()
    {
        var data = Standard() with
        {
            Seller = Seller() with { TaxNumber = null },
            Buyer = Buyer() with { Address = new EInvoiceAddress("Gasse 3", null, "8001", "Z\u00fcrich", "CH") },
            Lines = [Line(1, "Beratung", 13, 100m, 1300m, EInvoiceCategory.O, 0m, "Std")],
            Taxes = [new EInvoiceTax(EInvoiceCategory.O, 0m, 1300m, 0m, "Nicht im Inland steuerbare Leistung", "VATEX-EU-O")],
            Totals = new EInvoiceTotals(1300m, 0m, 1300m, 0m, 1300m, 1300m),
        };
        var finding = Assert.Single(EInvoiceRules.Check(data, EInvoiceProfile.ZugferdEn16931));
        Assert.Equal((EInvoiceFindings.SellerTaxNumberMissing, "Seller.TaxNumber"), (finding.Code, finding.Field));
        Assert.DoesNotContain("USt-IdNr.", finding.Text("de"), StringComparison.Ordinal);
    }

    [Fact]
    public void Notes_are_written_in_their_order()
    {
        var data = Standard() with { Notes = ["Ihre Bestellung", "Vergabe-Nr. 2026-114", "Leistungen gem\u00e4\u00df Aufma\u00df", "Danke"] };
        var xml = EInvoiceWriter.Xml(data, EInvoiceProfile.XRechnung);
        Assert.Equal(data.Notes, Read(xml).Descendants(Ram + "IncludedNote").Select(n => n.Element(Ram + "Content")!.Value));
    }

    [Fact]
    public void A_discount_is_compared_with_basis_times_percent_unrounded()
    {
        // 5 % of 9.66 is 0.483: 0.46 lies 0.023 away (R040 allows 0.02), although 0.48 rounded would be only 0.02 away
        var data = Standard() with
        {
            Lines = [Line(1, "Kabel", 1, 9.6639m, 9.20m) with { DiscountPercent = 5m, DiscountAmount = 0.46m }, Line(2, "Rest", 1, 1290.80m, 1290.80m)],
        };
        var finding = Assert.Single(EInvoiceRules.Check(data, EInvoiceProfile.XRechnung));
        Assert.Equal(EInvoiceFindings.LineDiscountMismatch, finding.Code);
        Assert.Contains("0.483", finding.Text("en"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_line_whose_name_is_nothing_but_forbidden_characters_has_no_name()
    {
        var data = Standard() with { Lines = [Line(1, "\u0001", 2, 500m, 1000m), Line(2, "Einmessen", 3, 100m, 300m, unit: "Std")] };
        foreach (var profile in new[] { EInvoiceProfile.XRechnung, EInvoiceProfile.ZugferdEn16931 })
        {
            var finding = Assert.Single(EInvoiceRules.Check(data, profile));
            Assert.Equal((EInvoiceFindings.LineNameMissing, "Lines.Name"), (finding.Code, finding.Field));
            Assert.Equal("Gib der Position 1 einen Namen.", finding.Text("de"));
        }
    }

    [Fact]
    public void A_place_of_delivery_without_country_is_found_in_both_profiles()
    {
        var data = Standard() with { DeliverTo = new EInvoiceAddress("Ring 2", null, "1010", "Wien", null) };
        foreach (var profile in new[] { EInvoiceProfile.XRechnung, EInvoiceProfile.ZugferdEn16931 })
        {
            var finding = Assert.Single(EInvoiceRules.Check(data, profile));
            Assert.Equal((EInvoiceFindings.DeliverToAddressMissing, "DeliverTo.Country"), (finding.Code, finding.Field));
            Assert.Contains("Land", finding.Text("de"), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_library_writes_its_second_street_as_the_first_line()
    {
        // ZUGFeRD-csharp 18.0.1 on its own: Street2 becomes LineOne, Street LineTwo (the reason why the writer hands them over swapped)
        var d = s2industries.ZUGFeRD.InvoiceDescriptor.CreateInvoice("1", new DateTime(2026, 12, 22), s2industries.ZUGFeRD.CurrencyCodes.EUR);
        d.SetBuyer("K", "20459", "Hamburg", "Strasse", s2industries.ZUGFeRD.CountryCodes.DE, null, null, null, null);
        d.Buyer.Street2 = "Zusatz";
        using var stream = new MemoryStream();
        d.Save(stream, s2industries.ZUGFeRD.ZUGFeRDVersion.Version23, s2industries.ZUGFeRD.Profile.Comfort, s2industries.ZUGFeRD.ZUGFeRDFormats.CII);
        var address = Read(stream.ToArray()).Descendants(Ram + "BuyerTradeParty").Single().Element(Ram + "PostalTradeAddress")!;
        Assert.Equal(("Zusatz", "Strasse"), (address.Element(Ram + "LineOne")?.Value, address.Element(Ram + "LineTwo")?.Value));
    }

    [Fact]
    public void Street_is_the_first_line_and_the_addition_the_second()
    {
        var data = Standard() with
        {
            Seller = Seller() with { Address = new EInvoiceAddress("Hauptstrasse 1", "Aufgang B", "68159", "Mannheim", "DE") },
            Buyer = Buyer() with { Address = new EInvoiceAddress("Nordweg 5", "Hinterhaus", "20459", "Hamburg", "DE") },
            DeliverTo = new EInvoiceAddress("Nordweg 5", "Hinterhaus", "20459", "Hamburg", "DE", "Lager"),
        };
        var xml = EInvoiceWriter.Xml(data, EInvoiceProfile.XRechnung);
        Keep("street-and-addition", xml);
        foreach (var (party, street, addition) in new[] { ("SellerTradeParty", "Hauptstrasse 1", "Aufgang B"), ("BuyerTradeParty", "Nordweg 5", "Hinterhaus"), ("ShipToTradeParty", "Nordweg 5", "Hinterhaus") })
        {
            var address = Read(xml).Descendants(Ram + party).Single().Element(Ram + "PostalTradeAddress")!;
            Assert.Equal((street, addition), (address.Element(Ram + "LineOne")?.Value, address.Element(Ram + "LineTwo")?.Value));
        }

        // without an addition the street stands alone in the first line
        var plain = Read(EInvoiceWriter.Xml(Standard(), EInvoiceProfile.XRechnung)).Descendants(Ram + "BuyerTradeParty").Single().Element(Ram + "PostalTradeAddress")!;
        Assert.Equal(("Rathausplatz 1", (string?)null), (plain.Element(Ram + "LineOne")?.Value, plain.Element(Ram + "LineTwo")?.Value));
    }
}
