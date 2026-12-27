using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MatBiz.Rendering.EInvoicing;

/// <summary>
/// The XML of an invoice as a <see cref="ReadInvoice"/>: UN/CEFACT CII (ZUGFeRD 1 and 2, Factur-X, XRechnung) and UBL 2.1 (invoice and credit note). Elements
/// are found by their local names, so another prefix or an older namespace does not matter.
/// </summary>
internal static partial class InvoiceXml
{
    /// <summary>The largest amount a file may name; beyond it a number is unreadable, not large.</summary>
    private const decimal MaxNumber = 1_000_000_000_000m;

    /// <summary>Whether <paramref name="content"/> begins like an XML (a byte order mark and white space before it do not matter; UTF-16 counts too).</summary>
    public static bool LooksLikeXml(byte[] content)
    {
        var i = content is [0xEF, 0xBB, 0xBF, ..] ? 3 : content is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..] ? 2 : 0;
        for (var end = Math.Min(content.Length, i + 1024); i < end; i++)
        {
            if (content[i] is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0))
            {
                return content[i] == (byte)'<';
            }
        }

        return false;
    }

    /// <summary>Whether <paramref name="content"/> begins with the element of an invoice, whatever comes after it: what is broken cannot be loaded to ask.</summary>
    public static bool LooksLikeInvoice(ReadOnlySpan<byte> content)
    {
        // without its zeros UTF-16 reads as the letters it has
        var head = Encoding.Latin1.GetString(content[..Math.Min(content.Length, 16 * 1024)]).Replace("\0", string.Empty, StringComparison.Ordinal);
        return RootOfInvoice().IsMatch(head);
    }

    /// <summary>What the XML says; null when it is broken, too large or no invoice.</summary>
    public static ReadInvoice? Read(byte[] xml, ReadInvoiceOrigin origin, EInvoiceReadOptions options, CancellationToken ct)
    {
        if (Load(xml, options, ct)?.Root is not { } root)
        {
            return null;
        }

        var invoice = root.Name.LocalName switch
        {
            "CrossIndustryInvoice" or "CrossIndustryDocument" => Cii(root, origin, options),
            "Invoice" or "CreditNote" when Child(root, "LegalMonetaryTotal") is not null || Child(root, "AccountingSupplierParty") is not null => Ubl(root, origin, options),
            _ => null,
        };
        return invoice is null ? null : Signed(invoice);
    }

    /// <summary>
    /// The document, when it stays within the limits: without a document type definition (so without entities of its own) and without anything from
    /// elsewhere. It is walked once before it is built, so depth and size are known first.
    /// </summary>
    private static XDocument? Load(byte[] xml, EInvoiceReadOptions options, CancellationToken ct)
    {
        // a start tag is taken in whole before anything of it can be counted, and an attribute has two quotation marks: a file with more of them than all
        // attributes it may have is not opened (W-04)
        if (xml.AsSpan().Count((byte)'"') + xml.AsSpan().Count((byte)'\'') > 2L * options.MaxElements)
        {
            return null;
        }

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = options.MaxBytes,
            MaxCharactersFromEntities = 1024,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
            CloseInput = true,
        };
        var text = OldEncodingOf(xml)?.GetString(xml);
        XmlReader Open() => text is null ? XmlReader.Create(new MemoryStream(xml, writable: false), settings) : XmlReader.Create(new StringReader(text), settings);
        try
        {
            using (var walk = Open())
            {
                var (elements, nodes) = (0, 0);
                while (walk.Read())
                {
                    elements += walk.NodeType == XmlNodeType.Element ? 1 + walk.AttributeCount : 0;
                    if (walk.Depth > options.MaxDepth || elements > options.MaxElements)
                    {
                        return null;
                    }

                    if ((++nodes & 0x3FF) == 0)
                    {
                        ct.ThrowIfCancellationRequested();
                    }
                }
            }

            using var reader = Open();
            return XDocument.Load(reader);
        }
        catch (Exception e) when (e is XmlException or InvalidOperationException or ArgumentException or NotSupportedException or System.Text.DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>The two western code pages old programs still write and the XML reader does not know by itself; null for every other encoding.</summary>
    private static Encoding? OldEncodingOf(byte[] xml) =>
        OldEncoding().Match(Encoding.Latin1.GetString(xml, 0, Math.Min(xml.Length, 200))) is { Success: true } match
            ? CodePagesEncodingProvider.Instance.GetEncoding(match.Groups[1].Value)
            : null;

    // ------------------------------------------------------------------------------------------------------------- CII

    private static ReadInvoice Cii(XElement root, ReadInvoiceOrigin origin, EInvoiceReadOptions options)
    {
        var header = Child(root, "ExchangedDocument", "HeaderExchangedDocument");
        var trade = Child(root, "SupplyChainTradeTransaction", "SpecifiedSupplyChainTradeTransaction");
        var agreement = Child(trade, "ApplicableHeaderTradeAgreement", "ApplicableSupplyChainTradeAgreement");
        var delivery = Child(trade, "ApplicableHeaderTradeDelivery", "ApplicableSupplyChainTradeDelivery");
        var settlement = Child(trade, "ApplicableHeaderTradeSettlement", "ApplicableSupplyChainTradeSettlement");
        var sums = Child(settlement, "SpecifiedTradeSettlementHeaderMonetarySummation", "SpecifiedTradeSettlementMonetarySummation");
        var currency = Text(Child(settlement, "InvoiceCurrencyCode"), 3)?.ToUpperInvariant();

        // a group or a note among the lines (Factur-X EXTENDED) has no amount of its own: its parts have
        var items = Children(trade, "IncludedSupplyChainTradeLineItem")
            .Where(l => Text(Child(Child(l, "AssociatedDocumentLineDocument"), "LineStatusReasonCode"), 20) is not ("GROUP" or "INFORMATION"))
            .Where(l => Child(l, "SpecifiedLineTradeSettlement", "SpecifiedSupplyChainTradeSettlement") is not null)
            .Take(options.MaxLines + 1)
            .ToList();
        var omitted = items.Count > options.MaxLines || items.Count == 0;
        var payment = Children(settlement, "SpecifiedTradePaymentTerms").ToList();
        var terms = string.Join('\n', payment.Select(p => Text(Child(p, "Description"), 2000)).OfType<string>());
        var due = Amount(Child(sums, "DuePayableAmount")) ?? Amount(InCurrency(Children(sums, "GrandTotalAmount"), currency));
        var discount = Skonto(terms, due) ?? payment.Select(p => Child(p, "ApplicableTradePaymentDiscountTerms")).OfType<XElement>()
            .Select(d => (Percent: Number(Child(d, "CalculationPercent")), Days: Child(d, "BasisPeriodMeasure") is { } m && Attribute(m, "unitCode") is null or "DAY" ? Number(Child(d, "BasisPeriodMeasure")) : null, Base: Amount(Child(d, "BasisAmount"))))
            .Where(d => d is { Percent: > 0m and < 100m, Days: >= 0m and <= 3650m })
            .Select(d => CashDiscount.Of(d.Percent!.Value, (int)d.Days!.Value, d.Base, due))
            .FirstOrDefault();
        var means = Children(settlement, "SpecifiedTradeSettlementPaymentMeans").ToList();
        var supply = Date(Child(Child(delivery, "ActualDeliverySupplyChainEvent"), "OccurrenceDateTime"));
        var period = Period([Child(settlement, "BillingSpecifiedPeriod")]) ?? Period(items.Select(l => Child(Child(l, "SpecifiedLineTradeSettlement", "SpecifiedSupplyChainTradeSettlement"), "BillingSpecifiedPeriod")));

        return new ReadInvoice
        {
            Origin = origin,
            Syntax = "CII",
            Profile = Text(Child(Child(Child(root, "ExchangedDocumentContext", "SpecifiedExchangedDocumentContext"), "GuidelineSpecifiedDocumentContextParameter"), "ID"), 200),
            IsCreditNote = InvoiceCodes.IsCreditNote(Text(Child(header, "TypeCode"), 10)),
            Seller = CiiParty(Child(agreement, "SellerTradeParty"),
                means.Select(m => Text(Child(Child(m, "PayeePartyCreditorFinancialAccount"), "IBANID"), 50)).FirstOrDefault(i => i is not null),
                means.Select(m => Text(Child(Child(m, "PayeeSpecifiedCreditorFinancialInstitution"), "BICID"), 20)).FirstOrDefault(i => i is not null)),
            Buyer = CiiParty(Child(agreement, "BuyerTradeParty"), null, null),
            Number = Text(Child(header, "ID"), 100),
            InvoiceDate = Date(Child(header, "IssueDateTime")),
            SupplyDate = supply ?? period?.From,
            SupplyDateTo = supply is null ? period?.To : null,
            DueDate = payment.Select(p => Date(Child(p, "DueDateDateTime"))).FirstOrDefault(d => d is not null),
            OrderReference = Reference(Child(Child(agreement, "BuyerOrderReferencedDocument"), "IssuerAssignedID", "ID")),
            PrecedingInvoice = Reference(Child(Child(settlement, "InvoiceReferencedDocument"), "IssuerAssignedID", "ID")),
            Currency = currency,
            Lines = omitted ? [] : [.. items.Select(CiiLine)],
            LinesOmitted = omitted,
            Allowances =
            [
                .. Children(settlement, "SpecifiedTradeAllowanceCharge").Take(100).Select(a =>
                {
                    var tax = Child(a, "CategoryTradeTax");
                    return new ReadInvoiceAllowance(
                        IsTrue(Child(Child(a, "ChargeIndicator"), "Indicator") ?? Child(a, "ChargeIndicator")),
                        Amount(Child(a, "ActualAmount")) ?? 0m,
                        Text(Child(a, "Reason"), 200),
                        Category(Child(tax, "CategoryCode")),
                        Rate(Child(tax, "RateApplicablePercent", "ApplicablePercent")));
                }).Where(a => a.Amount != 0m),

                // freight as an element of its own (ZUGFeRD 1, Factur-X EXTENDED)
                .. Children(settlement, "SpecifiedLogisticsServiceCharge").Take(100).Select(c =>
                {
                    var tax = Child(c, "AppliedTradeTax");
                    return new ReadInvoiceAllowance(
                        true,
                        Amount(Child(c, "AppliedAmount")) ?? 0m,
                        Text(Child(c, "Description"), 200),
                        Category(Child(tax, "CategoryCode")),
                        Rate(Child(tax, "RateApplicablePercent", "ApplicablePercent")));
                }).Where(c => c.Amount != 0m),
            ],
            Taxes = Taxes(Children(settlement, "ApplicableTradeTax").Select(t => new ReadInvoiceTax(
                Category(Child(t, "CategoryCode")) ?? "S",
                Rate(Child(t, "RateApplicablePercent", "ApplicablePercent")),
                Amount(Child(t, "BasisAmount")) ?? 0m,
                Amount(Child(t, "CalculatedAmount")) ?? 0m,
                Text(Child(t, "ExemptionReason"), 500)))),
            Totals = sums is null ? null : new ReadInvoiceTotals(
                Amount(Child(sums, "LineTotalAmount")),
                Amount(Child(sums, "TaxBasisTotalAmount")),
                Amount(InCurrency(Children(sums, "TaxTotalAmount"), currency)),
                Amount(InCurrency(Children(sums, "GrandTotalAmount"), currency)),
                Amount(Child(sums, "TotalPrepaidAmount")) ?? 0m,
                Amount(Child(sums, "RoundingAmount")) ?? 0m,
                Amount(Child(sums, "DuePayableAmount"))),
            PaymentTerms = WithoutSkonto(terms, due),
            CashDiscountPercent = discount.Percent,
            CashDiscountDays = discount.Days,
            CashDiscountBase = discount.Base,
            Note = Notes(Children(header, "IncludedNote").Select(n => Child(n, "Content"))),
        };
    }

    private static ReadInvoiceLine CiiLine(XElement line)
    {
        var product = Child(line, "SpecifiedTradeProduct");
        var agreement = Child(line, "SpecifiedLineTradeAgreement", "SpecifiedSupplyChainTradeAgreement");
        var settlement = Child(line, "SpecifiedLineTradeSettlement", "SpecifiedSupplyChainTradeSettlement");
        var price = Child(agreement, "NetPriceProductTradePrice");
        var quantity = Child(Child(line, "SpecifiedLineTradeDelivery", "SpecifiedSupplyChainTradeDelivery"), "BilledQuantity");
        var tax = Children(settlement, "ApplicableTradeTax").FirstOrDefault();
        return LineOf(
            quantity,
            Child(price, "ChargeAmount"),
            Child(price, "BasisQuantity"),
            Child(Child(settlement, "SpecifiedTradeSettlementLineMonetarySummation", "SpecifiedTradeSettlementMonetarySummation"), "LineTotalAmount"),
            Child(tax, "CategoryCode"),
            Child(tax, "RateApplicablePercent", "ApplicablePercent")) with
        {
            SellerNumber = Text(Child(product, "SellerAssignedID"), 100),
            BuyerNumber = Text(Child(product, "BuyerAssignedID"), 100),
            Barcode = Text(Child(product, "GlobalID"), 50),
            Name = Text(Child(product, "Name"), 1000),
            Description = Text(Child(product, "Description"), 5000) ?? Notes(Children(Child(line, "AssociatedDocumentLineDocument"), "IncludedNote").Select(n => Child(n, "Content"))),
            OrderReference = Reference(Child(Child(agreement, "BuyerOrderReferencedDocument"), "IssuerAssignedID", "ID")),
            Adjustment = Children(settlement, "SpecifiedTradeAllowanceCharge").Take(100)
                .Sum(a => Added(Child(Child(a, "ChargeIndicator"), "Indicator") ?? Child(a, "ChargeIndicator"), Child(a, "ActualAmount"))),
        };
    }

    private static ReadInvoiceParty? CiiParty(XElement? party, string? iban, string? bic)
    {
        if (party is null)
        {
            return null;
        }

        var address = Child(party, "PostalTradeAddress");
        string? Registration(string scheme) =>
            Text(Children(party, "SpecifiedTaxRegistration").Select(r => Child(r, "ID")).FirstOrDefault(i => i is not null && Attribute(i, "schemeID") == scheme), 50);
        var uri = Child(Child(party, "URIUniversalCommunication"), "URIID");
        return new ReadInvoiceParty
        {
            Name = Text(Child(party, "Name"), 200),
            Street = Text(Child(address, "LineOne"), 200),
            Street2 = Text(Child(address, "LineTwo"), 200),
            PostalCode = Text(Child(address, "PostcodeCode"), 20),
            City = Text(Child(address, "CityName"), 100),
            Country = Country(Child(address, "CountryID")),
            VatId = Compact(Registration("VA")),
            TaxNumber = Registration("FC"),
            Email = Text(Child(Child(Child(party, "DefinedTradeContact"), "EmailURIUniversalCommunication"), "URIID"), 200)
                ?? (uri is not null && Attribute(uri, "schemeID") == "EM" ? Text(uri, 200) : null),
            Iban = Compact(iban),
            Bic = Compact(bic),
        };
    }

    // ------------------------------------------------------------------------------------------------------------- UBL

    private static ReadInvoice Ubl(XElement root, ReadInvoiceOrigin origin, EInvoiceReadOptions options)
    {
        var isCredit = root.Name.LocalName == "CreditNote";
        var currency = Text(Child(root, "DocumentCurrencyCode"), 3)?.ToUpperInvariant();
        var items = Children(root, isCredit ? "CreditNoteLine" : "InvoiceLine").Take(options.MaxLines + 1).ToList();
        var omitted = items.Count > options.MaxLines || items.Count == 0;
        var sums = Child(root, "LegalMonetaryTotal");
        var terms = string.Join('\n', Children(root, "PaymentTerms").Select(p => Text(Child(p, "Note"), 2000)).OfType<string>());
        var due = Amount(Child(sums, "PayableAmount")) ?? Amount(Child(sums, "TaxInclusiveAmount"));
        var discount = Skonto(terms, due) ?? default;
        var means = Children(root, "PaymentMeans").ToList();
        var account = means.Select(m => Child(m, "PayeeFinancialAccount")).FirstOrDefault(a => a is not null);
        var supply = Children(root, "Delivery").Select(d => Date(Child(d, "ActualDeliveryDate"))).FirstOrDefault(d => d is not null);
        var period = Period([Child(root, "InvoicePeriod")]) ?? Period(items.Select(l => Child(l, "InvoicePeriod")));

        // a second total is the tax in the currency of the books (BT-111): it has no parts
        var taxes = Children(root, "TaxTotal").ToList();
        var tax = taxes.FirstOrDefault(t => Child(t, "TaxSubtotal") is not null) ?? taxes.FirstOrDefault(t => Attribute(Child(t, "TaxAmount"), "currencyID") == currency) ?? taxes.FirstOrDefault();
        return new ReadInvoice
        {
            Origin = origin,
            Syntax = "UBL",
            Profile = Text(Child(root, "CustomizationID"), 200),
            IsCreditNote = isCredit || InvoiceCodes.IsCreditNote(Text(Child(root, "InvoiceTypeCode"), 10)),
            Seller = UblParty(Child(Child(root, "AccountingSupplierParty"), "Party"),
                Text(Child(account, "ID"), 50),
                Text(Child(Child(account, "FinancialInstitutionBranch"), "ID"), 20)),
            Buyer = UblParty(Child(Child(root, "AccountingCustomerParty"), "Party"), null, null),
            Number = Text(Child(root, "ID"), 100),
            InvoiceDate = Date(Child(root, "IssueDate")),
            SupplyDate = supply ?? period?.From,
            SupplyDateTo = supply is null ? period?.To : null,
            DueDate = Date(Child(root, "DueDate")) ?? means.Select(m => Date(Child(m, "PaymentDueDate"))).FirstOrDefault(d => d is not null),
            OrderReference = Reference(Child(Child(root, "OrderReference"), "ID")),
            PrecedingInvoice = Reference(Child(Child(Child(root, "BillingReference"), "InvoiceDocumentReference"), "ID")),
            Currency = currency,
            Lines = omitted ? [] : [.. items.Select(UblLine)],
            LinesOmitted = omitted,
            Allowances =
            [
                .. Children(root, "AllowanceCharge").Take(100).Select(a => new ReadInvoiceAllowance(
                    IsTrue(Child(a, "ChargeIndicator")),
                    Amount(Child(a, "Amount")) ?? 0m,
                    Text(Child(a, "AllowanceChargeReason"), 200),
                    Category(Child(Child(a, "TaxCategory"), "ID")),
                    Rate(Child(Child(a, "TaxCategory"), "Percent")))).Where(a => a.Amount != 0m),
            ],
            Taxes = Taxes(Children(tax, "TaxSubtotal").Select(t => new ReadInvoiceTax(
                Category(Child(Child(t, "TaxCategory"), "ID")) ?? "S",
                Rate(Child(Child(t, "TaxCategory"), "Percent")),
                Amount(Child(t, "TaxableAmount")) ?? 0m,
                Amount(Child(t, "TaxAmount")) ?? 0m,
                Text(Child(Child(t, "TaxCategory"), "TaxExemptionReason"), 500)))),
            Totals = sums is null ? null : new ReadInvoiceTotals(
                Amount(Child(sums, "LineExtensionAmount")),
                Amount(Child(sums, "TaxExclusiveAmount")),
                Amount(Child(tax, "TaxAmount")),
                Amount(Child(sums, "TaxInclusiveAmount")),
                Amount(Child(sums, "PrepaidAmount")) ?? 0m,
                Amount(Child(sums, "PayableRoundingAmount")) ?? 0m,
                Amount(Child(sums, "PayableAmount"))),
            PaymentTerms = WithoutSkonto(terms, due),
            CashDiscountPercent = discount.Percent,
            CashDiscountDays = discount.Days,
            CashDiscountBase = discount.Base,
            Note = Notes(Children(root, "Note")),
        };
    }

    private static ReadInvoiceLine UblLine(XElement line)
    {
        var item = Child(line, "Item");
        var price = Child(line, "Price");
        var tax = Child(item, "ClassifiedTaxCategory");
        return LineOf(
            Child(line, "InvoicedQuantity", "CreditedQuantity"),
            Child(price, "PriceAmount"),
            Child(price, "BaseQuantity"),
            Child(line, "LineExtensionAmount"),
            Child(tax, "ID"),
            Child(tax, "Percent")) with
        {
            SellerNumber = Text(Child(Child(item, "SellersItemIdentification"), "ID"), 100),
            BuyerNumber = Text(Child(Child(item, "BuyersItemIdentification"), "ID"), 100),
            Barcode = Text(Child(Child(item, "StandardItemIdentification"), "ID"), 50),
            Name = Text(Child(item, "Name"), 1000),
            Description = Text(Child(item, "Description"), 5000) ?? Text(Child(line, "Note"), 5000),
            OrderReference = Reference(Child(Child(Child(line, "OrderLineReference"), "OrderReference"), "ID")),
            Adjustment = Children(line, "AllowanceCharge").Take(100).Sum(a => Added(Child(a, "ChargeIndicator"), Child(a, "Amount"))),
        };
    }

    private static ReadInvoiceParty? UblParty(XElement? party, string? iban, string? bic)
    {
        if (party is null)
        {
            return null;
        }

        var address = Child(party, "PostalAddress");
        var legal = Child(party, "PartyLegalEntity");
        var endpoint = Child(party, "EndpointID");
        var schemes = Children(party, "PartyTaxScheme").Select(s => (Id: Text(Child(s, "CompanyID"), 50), Scheme: Text(Child(Child(s, "TaxScheme"), "ID"), 20))).ToList();
        return new ReadInvoiceParty
        {
            Name = Text(Child(legal, "RegistrationName"), 200) ?? Text(Child(Child(party, "PartyName"), "Name"), 200),
            Street = Text(Child(address, "StreetName"), 200),
            Street2 = Text(Child(address, "AdditionalStreetName"), 200),
            PostalCode = Text(Child(address, "PostalZone"), 20),
            City = Text(Child(address, "CityName"), 100),
            Country = Country(Child(Child(address, "Country"), "IdentificationCode")),
            VatId = Compact(schemes.FirstOrDefault(s => string.Equals(s.Scheme, "VAT", StringComparison.OrdinalIgnoreCase)).Id),
            TaxNumber = schemes.FirstOrDefault(s => s.Scheme is not null && !string.Equals(s.Scheme, "VAT", StringComparison.OrdinalIgnoreCase)).Id,
            Email = Text(Child(Child(party, "Contact"), "ElectronicMail"), 200) ?? (endpoint is not null && Attribute(endpoint, "schemeID") == "EM" ? Text(endpoint, 200) : null),
            Iban = Compact(iban),
            Bic = Compact(bic),
        };
    }

    // ------------------------------------------------------------------------------------------------------------- both

    /// <summary>What a discount or an extra cost of a line adds: a discount takes off.</summary>
    private static decimal Added(XElement? isCharge, XElement? amount) => (Amount(amount) ?? 0m) * (IsTrue(isCharge) ? 1m : -1m);

    private static ReadInvoiceLine LineOf(XElement? quantity, XElement? price, XElement? priceQuantity, XElement? net, XElement? category, XElement? percent)
    {
        var pieces = Number(quantity) ?? 0m;
        var unitPrice = Number(price) ?? 0m;
        var per = Number(priceQuantity) is { } basis and > 0m ? basis : 1m;
        return new ReadInvoiceLine
        {
            Quantity = pieces,
            Unit = InvoiceCodes.Unit(Attribute(quantity, "unitCode")),
            UnitPrice = unitPrice,
            PriceQuantity = per,

            // every profile with lines must name the amount; one that does not has at least quantity and price
            Net = Amount(net) ?? Cents(pieces * unitPrice / per),
            TaxCategory = Category(category),
            TaxPercent = Rate(percent),
        };
    }

    /// <summary>
    /// The invoice with the signs MatBiz has: a credit note takes back, so its amounts are negative; most files write them positive. An invoice whose total is
    /// negative (a correction over less, 384) is a credit note, whatever it calls itself.
    /// </summary>
    private static ReadInvoice Signed(ReadInvoice invoice)
    {
        var total = invoice.Totals is { } t ? t.Gross ?? t.Net ?? t.Payable : null;
        var gross = total ?? (invoice.Taxes.Count > 0 ? invoice.Taxes.Sum(x => x.Net + x.Tax) : invoice.Lines.Sum(l => l.Net));
        if (!invoice.IsCreditNote)
        {
            return gross < 0m ? invoice with { IsCreditNote = true } : invoice;
        }

        return gross <= 0m ? invoice : invoice with
        {
            Lines = [.. invoice.Lines.Select(l => l with { Quantity = -l.Quantity, Net = -l.Net, Adjustment = -l.Adjustment })],
            Allowances = [.. invoice.Allowances.Select(a => a with { Amount = -a.Amount })],
            Taxes = [.. invoice.Taxes.Select(x => x with { Net = -x.Net, Tax = -x.Tax })],
            Totals = invoice.Totals is not { } s ? null : new ReadInvoiceTotals(-s.Lines, -s.Net, -s.Tax, -s.Gross, -s.Prepaid, -s.Rounding, -s.Payable),
        };
    }

    /// <summary>One entry per category and rate, as an invoice must have it; a file that repeats one is added up.</summary>
    private static IReadOnlyList<ReadInvoiceTax> Taxes(IEnumerable<ReadInvoiceTax> taxes) =>
    [
        .. taxes.Take(200).GroupBy(t => (t.Category, t.Percent))
            .Select(g => new ReadInvoiceTax(g.Key.Category, g.Key.Percent, g.Sum(t => t.Net), g.Sum(t => t.Tax), g.Select(t => t.ExemptionReason).FirstOrDefault(r => r is not null))),
    ];

    private static (DateOnly From, DateOnly? To)? Period(IEnumerable<XElement?> periods)
    {
        var all = periods.OfType<XElement>().Select(p => (From: Date(Child(p, "StartDateTime", "StartDate")), To: Date(Child(p, "EndDateTime", "EndDate")))).ToList();
        var from = all.Min(p => p.From ?? p.To);
        var to = all.Max(p => p.To ?? p.From);
        return from is not { } start ? null : (start, to is { } end && end > start ? end : null);
    }

    /// <summary>
    /// The cash discount the terms name as the XRechnung asks for (<c>#SKONTO#TAGE=14#PROZENT=2.00#</c>, with <c>BASISBETRAG=…#</c> behind it for a part of the
    /// amount <paramref name="due"/>); the first one, which lasts the shortest.
    /// </summary>
    private static CashDiscount? Skonto(string terms, decimal? due)
    {
        var match = SkontoLine().Match(terms);
        return match.Success
            && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var days)
            && decimal.TryParse(match.Groups[2].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var percent)
            && percent is > 0m and < 100m
                ? CashDiscount.Of(percent, days, BaseOf(match), due)
                : null;
    }

    private static decimal? BaseOf(Match skonto) =>
        skonto.Groups[3].Success && decimal.TryParse(skonto.Groups[3].Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var part) ? part : null;

    /// <summary>The terms without the lines a machine reads; one MatBiz cannot take over (a discount for a part of the amount) stays for a person.</summary>
    private static string? WithoutSkonto(string terms, decimal? due) =>
        EInvoiceText.Clean(AnySkontoLine().Replace(terms, m => CashDiscount.IsPart(BaseOf(SkontoLine().Match(m.Value)), due) ? m.Value : string.Empty));

    /// <summary>A cash discount as a document can have it: for the whole amount. One for a part of it is only named (<see cref="Base"/>).</summary>
    private readonly record struct CashDiscount(decimal Percent, int Days, decimal? Base)
    {
        /// <summary>The most days a document can hold.</summary>
        private const int MaxDays = 3650;

        public static CashDiscount Of(decimal percent, int days, decimal? part, decimal? due) =>
            IsPart(part, due) ? new(0m, 0, Math.Abs(part!.Value)) : new(percent, Math.Min(days, MaxDays), null);

        public static bool IsPart(decimal? part, decimal? due) => part is { } amount && (due is not { } whole || Math.Abs(amount) != Math.Abs(whole));
    }

    private static XElement? InCurrency(IEnumerable<XElement> amounts, string? currency)
    {
        var all = amounts.ToList();
        return all.FirstOrDefault(a => Attribute(a, "currencyID") == currency) ?? all.FirstOrDefault(a => Attribute(a, "currencyID") is null) ?? all.FirstOrDefault();
    }

    /// <summary>The first child with one of <paramref name="names"/> (the names of newer versions first).</summary>
    private static XElement? Child(XElement? parent, params ReadOnlySpan<string> names)
    {
        foreach (var name in names)
        {
            foreach (var child in parent?.Elements() ?? [])
            {
                if (child.Name.LocalName == name)
                {
                    return child;
                }
            }
        }

        return null;
    }

    private static IEnumerable<XElement> Children(XElement? parent, string name) => parent?.Elements().Where(e => e.Name.LocalName == name) ?? [];

    private static string? Attribute(XElement? element, string name) => element?.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value.Trim();

    private static string? Text(XElement? element, int max)
    {
        if (element is null || element.HasElements)
        {
            return null;
        }

        var text = EInvoiceText.Clean(element.Value);
        return text is null || text.Length <= max ? text : text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)];
    }

    private static string? Notes(IEnumerable<XElement?> notes) =>
        string.Join('\n', notes.Take(50).Select(n => Text(n, 5000)).OfType<string>()) is { Length: > 0 } text ? text[..Math.Min(text.Length, 5000)] : null;

    /// <summary>A reference to another document; a syntax that must name one although there is none says NA.</summary>
    private static string? Reference(XElement? element) => Text(element, 100) is { } text && !string.Equals(text, "NA", StringComparison.OrdinalIgnoreCase) ? text : null;

    private static string? Compact(string? text) => EInvoiceText.Clean(text?.Replace(" ", string.Empty, StringComparison.Ordinal))?.ToUpperInvariant();

    private static string? Country(XElement? element) => EInvoiceCountries.Normalize(Text(element, 3)) is { Length: 2 } code ? code == "1A" ? "XK" : code : null;

    private static string? Category(XElement? element) => Text(element, 3)?.ToUpperInvariant();

    private static decimal Rate(XElement? element) => Number(element) is { } rate and >= 0m and <= 100m ? Math.Round(rate, 2, MidpointRounding.AwayFromZero) : 0m;

    private static bool IsTrue(XElement? element) => Text(element, 5) is { } text && (text == "1" || string.Equals(text, "true", StringComparison.OrdinalIgnoreCase));

    private static decimal? Amount(XElement? element) => Number(element) is { } number ? Cents(number) : null;

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static decimal? Number(XElement? element) =>
        Text(element, 40) is { } text
        && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
        && Math.Abs(number) < MaxNumber
            ? number
            : null;

    /// <summary>A date of either syntax: <c>20261211</c> (format 102, inside a <c>DateTimeString</c>) or <c>2026-12-11</c>, also with a time or a zone behind it.</summary>
    private static DateOnly? Date(XElement? element)
    {
        var text = Text(element is { HasElements: true } ? Child(element, "DateTimeString", "DateString", "DateTime") : element, 40);
        if (text is null)
        {
            return null;
        }

        return (text.Length >= 10 && DateOnly.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            || (text.Length >= 8 && DateOnly.TryParseExact(text[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
                ? day.Year is >= 1990 and <= 2200 ? day : null
                : null;
    }

    [GeneratedRegex(@"#SKONTO#TAGE=(\d{1,4})#PROZENT=(\d{1,2}(?:\.\d{1,2})?)#(?:BASISBETRAG=(-?\d{1,15}(?:\.\d{1,2})?)#)?", RegexOptions.CultureInvariant)]
    private static partial Regex SkontoLine();

    [GeneratedRegex("""^\s*<\?xml\s[^<>]*?encoding\s*=\s*["'](windows-1252|iso-8859-15)["']""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex OldEncoding();

    [GeneratedRegex(@"<(?:[A-Za-z0-9_.-]{1,50}:)?(?:CrossIndustryInvoice|CrossIndustryDocument|Invoice|CreditNote)[\s>]", RegexOptions.CultureInvariant)]
    private static partial Regex RootOfInvoice();

    [GeneratedRegex(@"#(?:SKONTO|VERZUG)#[A-Z0-9=.#-]*", RegexOptions.CultureInvariant)]
    private static partial Regex AnySkontoLine();
}
