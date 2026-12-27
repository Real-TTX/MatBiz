using System.Globalization;
using System.IO.Compression;
using System.Text;
using MatBiz.Rendering.EInvoicing;
using Xunit;

namespace MatBiz.Rendering.Tests;

/// <summary>Reading the invoices of suppliers (W-04): what the own writer made, what others write, and files that mean harm.</summary>
public sealed class EInvoiceReaderTests
{
    private static ReadInvoice Read(byte[] content, EInvoiceReadOptions? options = null) => EInvoiceReader.Read(content, options) ?? throw new Xunit.Sdk.XunitException("Nothing was read.");

    /// <summary>Two rates, a discount of the document per rate, a discount of a line, a negative line, a cash discount.</summary>
    private static EInvoiceData Rich() => EInvoiceSamples.Standard() with
    {
        Notes = ["Danke f\u00fcr den Auftrag."],
        CorrectedInvoiceNumber = null,
        Lines =
        [
            EInvoiceSamples.Line(1, "Verst\u00e4rker", 2, 500m, 900m) with { DiscountPercent = 10m, DiscountAmount = 100m, Description = "Silber" },
            EInvoiceSamples.Line(2, "Buch", 3, 20m, 60m, percent: 7m),
            EInvoiceSamples.Line(3, "R\u00fccknahme", 1, -50m, -50m),
        ],
        Allowances = [new EInvoiceAllowance(EInvoiceCategory.S, 19m, 85m, 850m, 10m, "Treuerabatt"), new EInvoiceAllowance(EInvoiceCategory.S, 7m, 6m, 60m, 10m, "Treuerabatt")],
        Taxes = [new EInvoiceTax(EInvoiceCategory.S, 19m, 765m, 145.35m), new EInvoiceTax(EInvoiceCategory.S, 7m, 54m, 3.78m)],
        Totals = new EInvoiceTotals(910m, 91m, 819m, 149.13m, 968.13m, 968.13m),
        PaymentTerms = new EInvoicePaymentTerms("Zahlbar in 14 Tagen.", 2m, 10),
        BankAccounts = [new EInvoiceBankAccount("DE89 3704 0044 0532 0130 00", "COBADEFFXXX", "Bank", "Klangwerk HiFi GmbH")],
    };

    /// <summary>"Fertig, wenn": what the own writer wrote reads back, as XRechnung and out of a ZUGFeRD PDF.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_issued_invoice_reads_back(bool zugferd)
    {
        var data = Rich();
        var file = zugferd
            ? EInvoiceWriter.Embed(DocumentPdf.Render(Samples.Invoice(), Samples.Stationery(), pdfA: true), EInvoiceWriter.Xml(data, EInvoiceProfile.ZugferdEn16931))
            : EInvoiceWriter.Xml(data, EInvoiceProfile.XRechnung);

        var read = Read(file);

        Assert.Equal((zugferd ? ReadInvoiceOrigin.PdfXml : ReadInvoiceOrigin.Xml, true, "CII", false), (read.Origin, read.IsExact, read.Syntax, read.IsCreditNote));
        Assert.Equal((data.Number, data.IssueDate, data.SupplyDate, data.DueDate, "EUR", "B-77"), (read.Number, read.InvoiceDate!.Value, read.SupplyDate, read.DueDate, read.Currency, read.OrderReference));
        Assert.Equal(("Klangwerk HiFi GmbH", "Hauptstrasse 1", "68159", "Mannheim", "DE", "DE123456789"),
            (read.Seller!.Name, read.Seller.Street, read.Seller.PostalCode, read.Seller.City, read.Seller.Country, read.Seller.VatId));
        Assert.Equal(("37/123/45678", "mara@klangwerk.example", "DE89370400440532013000", "COBADEFFXXX"), (read.Seller.TaxNumber, read.Seller.Email, read.Seller.Iban, read.Seller.Bic));
        Assert.Equal("Stadt Musterhausen", read.Buyer!.Name);

        Assert.Equal(3, read.Lines.Count);
        Assert.Equal(("A-1", "Verst\u00e4rker", "Silber", 2m, "Stk", 500m, 900m, "S", 19m),
            (read.Lines[0].SellerNumber, read.Lines[0].Name, read.Lines[0].Description, read.Lines[0].Quantity, read.Lines[0].Unit, read.Lines[0].UnitPrice, read.Lines[0].Net, read.Lines[0].TaxCategory, read.Lines[0].TaxPercent));
        Assert.Equal((3m, 20m, 60m, 7m), (read.Lines[1].Quantity, read.Lines[1].UnitPrice, read.Lines[1].Net, read.Lines[1].TaxPercent));
        Assert.Equal((-1m, 50m, -50m), (read.Lines[2].Quantity, read.Lines[2].UnitPrice, read.Lines[2].Net));
        Assert.Equal([(85m, 19m), (6m, 7m)], read.Allowances.Select(a => (a.Amount, a.TaxPercent)));
        Assert.All(read.Allowances, a => Assert.False(a.IsCharge));
        Assert.Equal([(19m, 765m, 145.35m), (7m, 54m, 3.78m)], read.Taxes.OrderByDescending(t => t.Percent).Select(t => (t.Percent, t.Net, t.Tax)));
        Assert.Equal((910m, 819m, 149.13m, 968.13m, 0m, 968.13m), (read.Totals!.Lines, read.Totals.Net, read.Totals.Tax, read.Totals.Gross, read.Totals.Prepaid, read.Totals.Payable));
        Assert.Equal(("Zahlbar in 14 Tagen.", 2m, 10), (read.PaymentTerms, read.CashDiscountPercent, read.CashDiscountDays));
        Assert.Contains("Danke", read.Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void A_credit_note_is_negative_whatever_sign_the_file_has(int sign)
    {
        var data = EInvoiceSamples.Standard() with
        {
            Kind = EInvoiceKind.CreditNote,
            CorrectedInvoiceNumber = "RE-2026-0001",
            Lines = [EInvoiceSamples.Line(1, "Kabel", sign * 2, 10m, sign * 20m)],
            Taxes = [new EInvoiceTax(EInvoiceCategory.S, 19m, sign * 20m, sign * 3.80m)],
            Totals = new EInvoiceTotals(sign * 20m, 0m, sign * 20m, sign * 3.80m, sign * 23.80m, sign * 23.80m),
        };

        var read = Read(EInvoiceWriter.Xml(data, EInvoiceProfile.ZugferdEn16931));

        Assert.True(read.IsCreditNote);
        Assert.Equal("RE-2026-0001", read.PrecedingInvoice);
        Assert.Equal((-2m, 10m, -20m), (read.Lines[0].Quantity, read.Lines[0].UnitPrice, read.Lines[0].Net));
        Assert.Equal((-20m, -3.80m, -23.80m), (read.Taxes[0].Net, read.Taxes[0].Tax, read.Totals!.Gross));
    }

    [Fact]
    public void A_correction_over_less_is_a_credit_note()
    {
        var data = EInvoiceSamples.Standard() with
        {
            Kind = EInvoiceKind.Correction,
            Lines = [EInvoiceSamples.Line(1, "Kabel", -2, 10m, -20m)],
            Taxes = [new EInvoiceTax(EInvoiceCategory.S, 19m, -20m, -3.80m)],
            Totals = new EInvoiceTotals(-20m, 0m, -20m, -3.80m, -23.80m, -23.80m),
        };
        Assert.True(Read(EInvoiceWriter.Xml(data, EInvoiceProfile.ZugferdEn16931)).IsCreditNote);
    }

    internal const string Ubl = """
        <?xml version="1.0" encoding="UTF-8"?>
        <ubl:Invoice xmlns:ubl="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
          <cbc:CustomizationID>urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0</cbc:CustomizationID>
          <cbc:ID>L-4711</cbc:ID>
          <cbc:IssueDate>2026-12-01</cbc:IssueDate>
          <cbc:DueDate>2026-12-31</cbc:DueDate>
          <cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>
          <cbc:Note>Vielen Dank</cbc:Note>
          <cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>
          <cac:InvoicePeriod><cbc:StartDate>2026-11-01</cbc:StartDate><cbc:EndDate>2026-11-30</cbc:EndDate></cac:InvoicePeriod>
          <cac:OrderReference><cbc:ID>BE-2026-0007</cbc:ID></cac:OrderReference>
          <cac:AccountingSupplierParty><cac:Party>
            <cbc:EndpointID schemeID="EM">rechnung@holz.example</cbc:EndpointID>
            <cac:PartyName><cbc:Name>Holz</cbc:Name></cac:PartyName>
            <cac:PostalAddress><cbc:StreetName>Waldweg 3</cbc:StreetName><cbc:CityName>Freiburg</cbc:CityName><cbc:PostalZone>79098</cbc:PostalZone><cac:Country><cbc:IdentificationCode>DE</cbc:IdentificationCode></cac:Country></cac:PostalAddress>
            <cac:PartyTaxScheme><cbc:CompanyID>06/123/45678</cbc:CompanyID><cac:TaxScheme><cbc:ID>FC</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme>
            <cac:PartyTaxScheme><cbc:CompanyID>DE 987654321</cbc:CompanyID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme>
            <cac:PartyLegalEntity><cbc:RegistrationName>Holz und Klang GmbH</cbc:RegistrationName></cac:PartyLegalEntity>
          </cac:Party></cac:AccountingSupplierParty>
          <cac:AccountingCustomerParty><cac:Party><cac:PartyLegalEntity><cbc:RegistrationName>Klangwerk HiFi GmbH</cbc:RegistrationName></cac:PartyLegalEntity></cac:Party></cac:AccountingCustomerParty>
          <cac:PaymentMeans><cbc:PaymentMeansCode>58</cbc:PaymentMeansCode><cac:PayeeFinancialAccount><cbc:ID>DE02120300000000202051</cbc:ID></cac:PayeeFinancialAccount></cac:PaymentMeans>
          <cac:PaymentTerms><cbc:Note>#SKONTO#TAGE=7#PROZENT=3.00#
        #SKONTO#TAGE=14#PROZENT=2.00#
        </cbc:Note></cac:PaymentTerms>
          <cac:AllowanceCharge><cbc:ChargeIndicator>true</cbc:ChargeIndicator><cbc:AllowanceChargeReason>Fracht</cbc:AllowanceChargeReason><cbc:Amount currencyID="EUR">12.00</cbc:Amount><cac:TaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>19</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:AllowanceCharge>
          <cac:AllowanceCharge><cbc:ChargeIndicator>false</cbc:ChargeIndicator><cbc:AllowanceChargeReason>Rabatt</cbc:AllowanceChargeReason><cbc:Amount currencyID="EUR">2.00</cbc:Amount><cac:TaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>19</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:AllowanceCharge>
          <cac:TaxTotal><cbc:TaxAmount currencyID="CHF">99.00</cbc:TaxAmount></cac:TaxTotal>
          <cac:TaxTotal><cbc:TaxAmount currencyID="EUR">21.23</cbc:TaxAmount>
            <cac:TaxSubtotal><cbc:TaxableAmount currencyID="EUR">110.00</cbc:TaxableAmount><cbc:TaxAmount currencyID="EUR">20.90</cbc:TaxAmount><cac:TaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>19</cbc:Percent></cac:TaxCategory></cac:TaxSubtotal>
            <cac:TaxSubtotal><cbc:TaxableAmount currencyID="EUR">4.70</cbc:TaxableAmount><cbc:TaxAmount currencyID="EUR">0.33</cbc:TaxAmount><cac:TaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>7</cbc:Percent></cac:TaxCategory></cac:TaxSubtotal>
          </cac:TaxTotal>
          <cac:LegalMonetaryTotal><cbc:LineExtensionAmount currencyID="EUR">104.70</cbc:LineExtensionAmount><cbc:TaxExclusiveAmount currencyID="EUR">114.70</cbc:TaxExclusiveAmount><cbc:TaxInclusiveAmount currencyID="EUR">135.93</cbc:TaxInclusiveAmount><cbc:PrepaidAmount currencyID="EUR">35.00</cbc:PrepaidAmount><cbc:PayableRoundingAmount currencyID="EUR">0.07</cbc:PayableRoundingAmount><cbc:PayableAmount currencyID="EUR">101.00</cbc:PayableAmount></cac:LegalMonetaryTotal>
          <cac:InvoiceLine><cbc:ID>1</cbc:ID><cbc:InvoicedQuantity unitCode="H87">1000</cbc:InvoicedQuantity><cbc:LineExtensionAmount currencyID="EUR">100.00</cbc:LineExtensionAmount>
            <cac:Item><cbc:Description>verzinkt</cbc:Description><cbc:Name>Schrauben</cbc:Name><cac:BuyersItemIdentification><cbc:ID>K-9</cbc:ID></cac:BuyersItemIdentification><cac:SellersItemIdentification><cbc:ID>S-1</cbc:ID></cac:SellersItemIdentification><cac:StandardItemIdentification><cbc:ID schemeID="0160">4006381333931</cbc:ID></cac:StandardItemIdentification><cac:ClassifiedTaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>19</cbc:Percent></cac:ClassifiedTaxCategory></cac:Item>
            <cac:Price><cbc:PriceAmount currencyID="EUR">10.00</cbc:PriceAmount><cbc:BaseQuantity unitCode="H87">100</cbc:BaseQuantity></cac:Price></cac:InvoiceLine>
          <cac:InvoiceLine><cbc:ID>2</cbc:ID><cbc:InvoicedQuantity unitCode="XYZ">1</cbc:InvoicedQuantity><cbc:LineExtensionAmount currencyID="EUR">4.70</cbc:LineExtensionAmount><cac:OrderLineReference><cbc:LineID>1</cbc:LineID></cac:OrderLineReference>
            <cac:Item><cbc:Name>Broschuere</cbc:Name><cac:ClassifiedTaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>7</cbc:Percent></cac:ClassifiedTaxCategory></cac:Item><cac:Price><cbc:PriceAmount currencyID="EUR">4.70</cbc:PriceAmount></cac:Price></cac:InvoiceLine>
        </ubl:Invoice>
        """;

    [Fact]
    public void An_invoice_in_the_other_syntax_is_read_too()
    {
        var read = Read(Encoding.UTF8.GetBytes(Ubl));

        Assert.Equal(("UBL", "L-4711", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), "BE-2026-0007"), (read.Syntax, read.Number, read.InvoiceDate!.Value, read.DueDate, read.OrderReference));
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), (read.SupplyDate!.Value, read.SupplyDateTo!.Value));
        Assert.Equal(("Holz und Klang GmbH", "DE987654321", "06/123/45678", "DE02120300000000202051", "rechnung@holz.example"),
            (read.Seller!.Name, read.Seller.VatId, read.Seller.TaxNumber, read.Seller.Iban, read.Seller.Email));
        Assert.Equal((1000m, 10m, 100m, 100m, "S-1", "K-9", "4006381333931"),
            (read.Lines[0].Quantity, read.Lines[0].UnitPrice, read.Lines[0].PriceQuantity, read.Lines[0].Net, read.Lines[0].SellerNumber, read.Lines[0].BuyerNumber, read.Lines[0].Barcode));
        Assert.Equal("XYZ", read.Lines[1].Unit);
        Assert.Equal([(true, 12m, "Fracht"), (false, 2m, "Rabatt")], read.Allowances.Select(a => (a.IsCharge, a.Amount, a.Reason!)));
        Assert.Equal([(19m, 110m, 20.90m), (7m, 4.70m, 0.33m)], read.Taxes.Select(t => (t.Percent, t.Net, t.Tax)));
        Assert.Equal((21.23m, 135.93m, 35m, 0.07m, 101m), (read.Totals!.Tax, read.Totals.Gross, read.Totals.Prepaid, read.Totals.Rounding, read.Totals.Payable));
        Assert.Equal((3m, 7, null), (read.CashDiscountPercent, read.CashDiscountDays, read.PaymentTerms));
    }

    /// <summary>A document has one cash discount for all of it: one for a part of the amount is named and not taken over (BASISBETRAG of the XRechnung).</summary>
    [Theory]
    [InlineData("", 3, 7, null, null)]
    [InlineData("BASISBETRAG=101.00#", 3, 7, null, null)]
    [InlineData("BASISBETRAG=-101#", 3, 7, null, null)]
    [InlineData("BASISBETRAG=50.00#", 0, 0, 50, "#SKONTO#TAGE=7#PROZENT=3.00#BASISBETRAG=50.00#")]
    public void A_cash_discount_for_a_part_of_the_amount_is_not_one_for_all_of_it(string part, int percent, int days, int? of, string? terms)
    {
        var read = Read(Encoding.UTF8.GetBytes(Ubl.Replace("PROZENT=3.00#", "PROZENT=3.00#" + part, StringComparison.Ordinal)));
        Assert.Equal((percent, days, of, terms), (read.CashDiscountPercent, read.CashDiscountDays, read.CashDiscountBase, read.PaymentTerms));

        // the same in the other syntax, in the terms and as elements
        var cii = Encoding.UTF8.GetString(EInvoiceWriter.Xml(Rich(), EInvoiceProfile.XRechnung));
        var line = part.Replace("101", "968.13", StringComparison.Ordinal).Replace("968.13.00", "968.13", StringComparison.Ordinal);
        read = Read(Encoding.UTF8.GetBytes(cii.Replace("PROZENT=2.00#", "PROZENT=2.00#" + line, StringComparison.Ordinal)));
        Assert.Equal((percent == 0 ? 0m : 2m, of), (read.CashDiscountPercent, read.CashDiscountBase));

        var amount = line.Length == 0 ? string.Empty : $"<ram:BasisAmount>{line["BASISBETRAG=".Length..^1]}</ram:BasisAmount>";
        var elements = System.Text.RegularExpressions.Regex.Replace(cii, "#SKONTO#[^\\s<]*", string.Empty)
            .Replace("</ram:SpecifiedTradePaymentTerms>", $"<ram:ApplicableTradePaymentDiscountTerms><ram:BasisPeriodMeasure unitCode=\"DAY\">10</ram:BasisPeriodMeasure>{amount}<ram:CalculationPercent>2</ram:CalculationPercent></ram:ApplicableTradePaymentDiscountTerms></ram:SpecifiedTradePaymentTerms>", StringComparison.Ordinal);
        read = Read(Encoding.UTF8.GetBytes(elements));
        Assert.Equal((percent == 0 ? 0m : 2m, percent == 0 ? 0 : 10, of), (read.CashDiscountPercent, read.CashDiscountDays, read.CashDiscountBase));
    }

    [Fact]
    public void More_days_of_a_cash_discount_than_a_document_has_are_the_most_it_has()
    {
        var read = Read(Encoding.UTF8.GetBytes(Ubl.Replace("TAGE=7#", "TAGE=9999#", StringComparison.Ordinal)));
        Assert.Equal((3m, 3650), (read.CashDiscountPercent, read.CashDiscountDays));
    }

    /// <summary>Freight has an element of its own in ZUGFeRD 1 and Factur-X EXTENDED; without it the lines do not give the total.</summary>
    [Theory]
    [InlineData("RateApplicablePercent")]
    [InlineData("ApplicablePercent")]
    public void Freight_as_an_element_of_its_own_is_a_charge(string percent)
    {
        var cii = Encoding.UTF8.GetString(EInvoiceWriter.Xml(Rich(), EInvoiceProfile.XRechnung));
        var at = cii.IndexOf("<ram:SpecifiedTradePaymentTerms>", StringComparison.Ordinal);
        var read = Read(Encoding.UTF8.GetBytes(cii.Insert(at,
            "<ram:SpecifiedLogisticsServiceCharge><ram:Description>Versand</ram:Description><ram:AppliedAmount>12.50</ram:AppliedAmount>"
            + $"<ram:AppliedTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:CategoryCode>S</ram:CategoryCode><ram:{percent}>19</ram:{percent}></ram:AppliedTradeTax></ram:SpecifiedLogisticsServiceCharge>")));
        Assert.Equal((true, 12.50m, "Versand", "S", 19m), read.Allowances.Where(a => a.IsCharge).Select(a => (a.IsCharge, a.Amount, a.Reason!, a.TaxCategory!, a.TaxPercent)).Single());
    }

    [Theory]
    [InlineData("windows-1252")]
    [InlineData("ISO-8859-15")]
    [InlineData("iso-8859-1")]
    public void The_code_pages_of_old_programs_are_read(string encoding)
    {
        var xml = Ubl.Replace("encoding=\"UTF-8\"", $"encoding=\"{encoding}\"", StringComparison.Ordinal).Replace("Broschuere", "Brosch\u00fcre", StringComparison.Ordinal);
        Assert.Equal("Brosch\u00fcre", Read(CodePagesEncodingProvider.Instance.GetEncoding(encoding)?.GetBytes(xml) ?? Encoding.Latin1.GetBytes(xml)).Lines[1].Name);
    }

    /// <summary>A line that is 5 less than quantity times price: with a discount of its own it adds up, without one it is wrong; whoever compares must be able to tell.</summary>
    [Fact]
    public void A_discount_of_a_line_is_told_apart_from_an_arithmetic_error()
    {
        const string net = "<cbc:LineExtensionAmount currencyID=\"EUR\">100.00</cbc:LineExtensionAmount>";
        const string less = "<cbc:LineExtensionAmount currencyID=\"EUR\">95.00</cbc:LineExtensionAmount>";
        const string allowances = "<cac:AllowanceCharge><cbc:ChargeIndicator>false</cbc:ChargeIndicator><cbc:Amount currencyID=\"EUR\">7.00</cbc:Amount></cac:AllowanceCharge>"
            + "<cac:AllowanceCharge><cbc:ChargeIndicator>true</cbc:ChargeIndicator><cbc:Amount currencyID=\"EUR\">2.00</cbc:Amount></cac:AllowanceCharge>";
        static ReadInvoiceLine First(string xml) => Read(Encoding.UTF8.GetBytes(xml)).Lines[0];

        Assert.Equal((100m, 0m), (First(Ubl).Net, First(Ubl).Adjustment));
        var wrong = First(Ubl.Replace(net, less, StringComparison.Ordinal));
        Assert.Equal((95m, 0m), (wrong.Net, wrong.Adjustment));
        var discount = First(Ubl.Replace(net, less + allowances, StringComparison.Ordinal));
        Assert.Equal((95m, -5m, 1000m, 10m), (discount.Net, discount.Adjustment, discount.Quantity, discount.UnitPrice));
    }

    [Fact]
    public void Its_credit_note_has_a_root_of_its_own()
    {
        var xml = Ubl.Replace("ubl:Invoice", "ubl:CreditNote", StringComparison.Ordinal).Replace("Invoice-2", "CreditNote-2", StringComparison.Ordinal)
            .Replace("cac:InvoiceLine", "cac:CreditNoteLine", StringComparison.Ordinal).Replace("cbc:InvoicedQuantity", "cbc:CreditedQuantity", StringComparison.Ordinal)
            .Replace("cbc:InvoiceTypeCode>380", "cbc:CreditNoteTypeCode>381", StringComparison.Ordinal).Replace("380</cbc:InvoiceTypeCode", "381</cbc:CreditNoteTypeCode", StringComparison.Ordinal)
            .Replace("</cbc:InvoiceTypeCode>", "</cbc:CreditNoteTypeCode>", StringComparison.Ordinal);
        var read = Read(Encoding.UTF8.GetBytes(xml));
        Assert.True(read.IsCreditNote);
        Assert.Equal((-1000m, -100m, -135.93m, -35m), (read.Lines[0].Quantity, read.Lines[0].Net, read.Totals!.Gross, read.Totals.Prepaid));
        Assert.Equal([-12m, -2m], read.Allowances.Select(a => a.Amount));
    }

    [Fact]
    public void Byte_order_marks_and_wide_characters_do_not_matter()
    {
        var wide = Ubl.Replace("encoding=\"UTF-8\"", "encoding=\"UTF-16\"", StringComparison.Ordinal);
        Assert.Equal("L-4711", Read([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(Ubl)]).Number);
        Assert.Equal("L-4711", Read([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(wide)]).Number);
    }

    // ------------------------------------------------------------------------------------------------------------- strangers

    [Fact]
    public void An_outside_entity_is_never_fetched_and_a_document_type_is_refused()
    {
        var secret = Path.GetTempFileName();
        try
        {
            File.WriteAllText(secret, "TOP-SECRET");
            var evil = Ubl.Replace("<ubl:Invoice ", $"<!DOCTYPE x [<!ENTITY e SYSTEM \"{new Uri(secret).AbsoluteUri}\">]>\n<ubl:Invoice ", StringComparison.Ordinal)
                .Replace("L-4711", "&e;", StringComparison.Ordinal);
            Assert.Null(EInvoiceReader.Read(Encoding.UTF8.GetBytes(evil)));

            var bomb = "<!DOCTYPE l [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\"><!ENTITY c \"&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;\">]><CrossIndustryInvoice>&c;</CrossIndustryInvoice>";
            Assert.Null(EInvoiceReader.Read(Encoding.UTF8.GetBytes(bomb)));
        }
        finally
        {
            File.Delete(secret);
        }
    }

    /// <summary>An attribute takes as much memory as an element: many on many elements, and all of them in one start tag, which is taken in whole.</summary>
    [Fact]
    public void The_number_of_attributes_has_an_end()
    {
        Assert.NotNull(EInvoiceReader.Read(Encoding.UTF8.GetBytes(Ubl)));
        var at = Ubl.LastIndexOf("</", StringComparison.Ordinal);
        byte[] With(string more) => Encoding.UTF8.GetBytes(Ubl[..at] + more + Ubl[at..]);
        var few = "<e " + string.Join(' ', Enumerable.Range(0, 50).Select(i => $"a{i}=\"x\"")) + "/>";
        var many = With(string.Concat(Enumerable.Repeat(few, 100)));
        Assert.NotNull(EInvoiceReader.Read(many));
        Assert.Null(EInvoiceReader.Read(many, new EInvoiceReadOptions { MaxElements = 3000 }));

        // 700,000 attributes in one tag, with either quotation mark: nothing of it is taken in
        foreach (var quote in new[] { '"', '\'' })
        {
            var one = With("<e " + string.Join(' ', Enumerable.Range(0, 700_000).Select(i => $"a{i}={quote}x{quote}")) + "/>");
            var before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Null(EInvoiceReader.Read(one));
            Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1024 * 1024);
        }
    }

    [Fact]
    public void Depth_size_and_number_of_elements_have_an_end()
    {
        var deep = "<CrossIndustryInvoice>" + string.Concat(Enumerable.Repeat("<a>", 100_000)) + string.Concat(Enumerable.Repeat("</a>", 100_000)) + "</CrossIndustryInvoice>";
        Assert.Null(EInvoiceReader.Read(Encoding.UTF8.GetBytes(deep)));
        Assert.Null(EInvoiceReader.Read(Encoding.UTF8.GetBytes(Ubl), new EInvoiceReadOptions { MaxElements = 50 }));
        Assert.Null(EInvoiceReader.Read(Encoding.UTF8.GetBytes(Ubl), new EInvoiceReadOptions { MaxBytes = 1000 }));
    }

    [Fact]
    public void An_invoice_with_too_many_lines_keeps_its_amounts_per_tax()
    {
        var read = Read(Encoding.UTF8.GetBytes(Ubl), new EInvoiceReadOptions { MaxLines = 1 });
        Assert.True(read.LinesOmitted);
        Assert.Empty(read.Lines);
        Assert.Equal((2, 135.93m), (read.Taxes.Count, read.Totals!.Gross));
    }

    [Theory]
    [InlineData("99999999999999999999999999999999999999")]
    [InlineData("1e9")]
    [InlineData("1,234.56")]
    [InlineData("NaN")]
    [InlineData("")]
    public void A_number_that_is_none_is_missing_and_not_guessed(string amount)
    {
        var read = Read(Encoding.UTF8.GetBytes(Ubl.Replace(">135.93<", ">" + amount + "<", StringComparison.Ordinal)));
        Assert.Null(read.Totals!.Gross);
        Assert.Equal(114.70m, read.Totals.Net);
    }

    [Fact]
    public void Another_xml_or_no_file_at_all_is_no_invoice()
    {
        Assert.Null(EInvoiceReader.Read([]));
        Assert.Null(EInvoiceReader.Read("<html><body>Rechnung</body></html>"u8.ToArray()));
        Assert.Null(EInvoiceReader.Read("<Invoice/>"u8.ToArray()));
        Assert.Null(EInvoiceReader.Read("<CrossIndustryInvoice"u8.ToArray()));
        Assert.Null(EInvoiceReader.Read(Samples.Png()));
        Assert.NotNull(EInvoiceReader.Read("<CrossIndustryInvoice/>"u8.ToArray()));
    }

    /// <summary>"Fertig, wenn": without XML it is a guess, and a broken file is no error.</summary>
    [Fact]
    public void A_pdf_without_xml_is_a_guess_and_a_broken_file_is_no_error()
    {
        var pdf = DocumentPdf.Render(Samples.Invoice(), Samples.Stationery());
        var read = Read(pdf);
        Assert.False(read.IsExact);
        Assert.True(read.LinesOmitted);
        Assert.NotNull(read.Totals?.Gross);

        for (var cut = 0; cut < 40; cut++)
        {
            // cut off and overwritten at many places: whatever comes back, nothing is thrown
            var broken = pdf[..(pdf.Length * (cut + 1) / 41)].ToArray();
            for (var i = 100; i < broken.Length; i += 997 + cut)
            {
                broken[i] = (byte)(i + cut);
            }

            _ = EInvoiceReader.Read(broken);
        }

        Assert.Null(EInvoiceReader.Read("%PDF-1.7\nnothing"u8.ToArray()));
    }

    [Fact]
    public void A_guess_knows_what_german_invoices_look_like()
    {
        var read = InvoiceGuess.Of(
        [
            "Holz und Klang GmbH",
            "Waldweg 3   79098 Freiburg",
            "Rechnungsnummer: 2026/118   Rechnungsdatum: 03.12.2026",
            "Lieferdatum 01.12.2026",
            "Ihre Bestellung: BE-2026-0007",
            "Bretter Eiche   10   120,00   1.200,00",
            "Summe netto   1.250,00",
            "MwSt 19 % auf 1.200,00   228,00",
            "MwSt 7 % auf 50,00   3,50",
            "Gesamtbetrag   1.481,50 \u20ac",
            "Zahlbar bis 02.01.2027. 2 % Skonto innerhalb von 10 Tagen.",
            "USt-IdNr. DE 987 654 321   Ihre USt-IdNr. DE123456789",
            "IBAN DE02 1203 0000 0000 2020 51",
        ], new EInvoiceReadOptions { Own = ["DE123456789"] })!;

        Assert.Equal(("Holz und Klang GmbH", "DE987654321", "DE02120300000000202051"), (read.Seller!.Name, read.Seller.VatId, read.Seller.Iban));
        Assert.Equal(("2026/118", new DateOnly(2026, 12, 3), new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 2), "BE-2026-0007"),
            (read.Number, read.InvoiceDate!.Value, read.SupplyDate, read.DueDate, read.OrderReference));
        Assert.Equal([(19m, 1200m, 228m), (7m, 50m, 3.50m)], read.Taxes.Select(t => (t.Percent, t.Net, t.Tax)));
        Assert.Equal((1481.50m, 2m, 10), (read.Totals!.Gross, read.CashDiscountPercent, read.CashDiscountDays));
    }

    [Theory]
    [InlineData("Zahlbar innerhalb 10 Tagen mit 2 % Skonto, 30 Tage netto", 0, 0)]
    [InlineData("2 % Skonto, 30 Tage ohne Abzug", 0, 0)]
    [InlineData("2 % Skonto, 30 Tagen rein netto", 0, 0)]
    [InlineData("2 % Skonto innerhalb von 14 Tagen, 30 Tage netto", 2, 14)]
    [InlineData("2 % Skonto 10 Tage, netto 30 Tage", 2, 10)]
    [InlineData("3 % Skonto bei Zahlung in 8 Tagen ohne Abzug innerhalb von 30 Tagen", 3, 8)]
    public void The_days_without_a_discount_are_not_those_of_the_discount(string line, int percent, int days)
    {
        var read = InvoiceGuess.Of(["Rechnung Nr. A-1", line], new EInvoiceReadOptions())!;
        Assert.Equal((percent, days), (read.CashDiscountPercent, read.CashDiscountDays));
    }

    [Fact]
    public void A_guess_leaves_out_what_does_not_add_up()
    {
        var two = InvoiceGuess.Of(["Rechnung Nr. ohne", "19 % MwSt enthalten", "7 % MwSt enthalten", "Gesamt 100,00"], new EInvoiceReadOptions())!;
        Assert.Empty(two.Taxes);
        Assert.Null(two.Number);
        Assert.Equal(100m, two.Totals!.Gross);

        var one = InvoiceGuess.Of(["Gutschrift", "inkl. 19 % MwSt", "Gesamt 119,00"], new EInvoiceReadOptions())!;
        Assert.True(one.IsCreditNote);
        Assert.Equal((-100m, -19m, -119m), (one.Taxes[0].Net, one.Taxes[0].Tax, one.Totals!.Gross));
        Assert.Null(InvoiceGuess.Of([" ", ""], new EInvoiceReadOptions()));
    }

    /// <summary>A small file whose content unpacks to more than the limit is refused before it is unpacked for good.</summary>
    [Fact]
    public void A_pdf_that_unpacks_to_gigabytes_cannot_be_read()
    {
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            var blank = Encoding.ASCII.GetBytes(new string(' ', 1024 * 1024));
            for (var i = 0; i < 64; i++)
            {
                zip.Write(blank);
            }
        }

        var bomb = Pdf(packed.ToArray(), "/Filter /FlateDecode");
        var before = GC.GetTotalAllocatedBytes(precise: true);
        Assert.Null(EInvoiceReader.Read(bomb, new EInvoiceReadOptions { MaxUnpackedBytes = 4 * 1024 * 1024 }));
        Assert.True(GC.GetTotalAllocatedBytes(precise: true) - before < 40L * 1024 * 1024);
    }

    [Fact]
    public void A_pdf_nested_without_end_does_not_break_the_process()
    {
        foreach (var open in new[] { "[", "<<", "<</A ", "(" })
        {
            var content = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat(open, 200_000)));
            _ = EInvoiceReader.Read(Pdf(content, string.Empty));
            _ = EInvoiceReader.Read([.. "%PDF-1.7\n1 0 obj\n"u8, .. content, .. "\nendobj\ntrailer<</Root 1 0 R>>\n%%EOF"u8]);
        }
    }

    /// <summary>A font may say that a glyph means a character no database takes: it becomes a blank.</summary>
    [Fact]
    public void A_glyph_that_means_no_text_is_a_blank()
    {
        const string Map = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /X def /CMapType 2 def 1 begincodespacerange <00> <FF> endcodespacerange\n"
            + "4 beginbfchar <41> <0000> <42> <0042> <43> <D800> <44> <0044> endbfchar endcmap end end";
        var pdf = Pdf("BT /F1 12 Tf 50 700 Td (BADCB) Tj ET"u8.ToArray(), string.Empty, "/Font <</F1 5 0 R>>",
            // with widths of its own: for a bare standard font the library does not look at the map
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /FirstChar 65 /LastChar 68 /Widths [600 600 600 600] /FontDescriptor 7 0 R /ToUnicode 6 0 R>>",
            $"<</Length {Map.Length}>>\nstream\n{Map}\nendstream",
            "<</Type /FontDescriptor /FontName /Helvetica /Flags 32 /FontBBox [0 -200 1000 900] /ItalicAngle 0 /Ascent 800 /Descent -200 /CapHeight 700 /StemV 80>>");
        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        var line = Assert.Single(InvoicePdf.LinesOf(document.GetPage(1)));
        Assert.DoesNotContain(line, c => char.IsControl(c) || char.IsSurrogate(c) || c == '\ufffd');
        Assert.Equal("BDB", line.Replace(" ", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void Reading_ends_when_it_is_told_to()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => EInvoiceReader.Read(DocumentPdf.Render(Samples.Invoice(), Samples.Stationery()), ct: stop.Token));
    }

    /// <summary>A PDF of one page with <paramref name="content"/> as what it draws.</summary>
    private static byte[] Pdf(byte[] content, string filter, string resources = "", params string[] objects)
    {
        using var file = new MemoryStream();
        var offsets = new List<long>();
        void Write(string text) => file.Write(Encoding.Latin1.GetBytes(text));
        void Object(string text)
        {
            offsets.Add(file.Position);
            Write($"{offsets.Count} 0 obj\n{text}\nendobj\n");
        }

        Write("%PDF-1.7\n");
        Object("<</Type /Catalog /Pages 2 0 R>>");
        Object("<</Type /Pages /Kids [3 0 R] /Count 1>>");
        Object("<</Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources <<" + resources + ">> /Contents 4 0 R>>");
        offsets.Add(file.Position);
        Write($"4 0 obj\n<</Length {content.Length} {filter}>>\nstream\n");
        file.Write(content);
        Write("\nendstream\nendobj\n");
        foreach (var text in objects)
        {
            Object(text);
        }

        var xref = file.Position;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        offsets.ForEach(o => Write(o.ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n"));
        Write($"trailer\n<</Size {offsets.Count + 1} /Root 1 0 R>>\nstartxref\n{xref}\n%%EOF");
        return file.ToArray();
    }
}
