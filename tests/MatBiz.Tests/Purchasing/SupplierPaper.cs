using System.Globalization;
using System.Security;
using System.Text;

namespace MatBiz.Tests.Purchasing;

/// <summary>A line of a <see cref="SupplierPaper"/>.</summary>
/// <param name="Name">What it is.</param>
/// <param name="Quantity">How many.</param>
/// <param name="Price">The net price of one.</param>
/// <param name="Sku">The number the supplier gives it.</param>
/// <param name="Percent">The rate.</param>
/// <param name="Category">The category (UNTDID 5305).</param>
/// <param name="Net">The amount the paper names; null for quantity times price.</param>
public sealed record PaperLine(string Name, decimal Quantity, decimal Price, string? Sku = null, decimal Percent = 19m, string Category = "S", decimal? Net = null)
{
    public decimal Amount => Net ?? Math.Round(Quantity * Price, 2, MidpointRounding.AwayFromZero);
}

/// <summary>An allowance or a charge of the whole document.</summary>
public sealed record PaperAllowance(decimal Amount, string Reason, bool IsCharge = false, decimal Percent = 19m, string Category = "S");

/// <summary>The invoice of a supplier as an e-invoice (CII, XRechnung), written by hand as somebody else's program would: the tests upload it.</summary>
public sealed record SupplierPaper
{
    public string? Number { get; init; } = "RE-4711";

    /// <summary>380 for an invoice, 381 for a credit note.</summary>
    public string TypeCode { get; init; } = "380";

    public DateOnly Date { get; init; } = new(2026, 6, 10);

    public DateOnly? Supply { get; init; } = new(2026, 6, 5);

    public DateOnly? Due { get; init; } = new(2026, 7, 10);

    public string Seller { get; init; } = "HiFi-Versand";

    public string? SellerVat { get; init; } = "DE136695976";

    public string? SellerTax { get; init; }

    public string SellerCountry { get; init; } = "DE";

    public string? Iban { get; init; } = "DE89370400440532013000";

    public string Buyer { get; init; } = "Einkauf";

    public string? BuyerVat { get; init; }

    public string? Order { get; init; }

    public string? Preceding { get; init; }

    public string Currency { get; init; } = "EUR";

    public IReadOnlyList<PaperLine> Lines { get; init; } = [new("Lautsprecher", 2m, 100m)];

    public IReadOnlyList<PaperAllowance> Allowances { get; init; } = [];

    public decimal Rounding { get; init; }

    public decimal Prepaid { get; init; }

    /// <summary>What the paper adds to the tax it should name: a supplier that rounds in its own way, or wrongly.</summary>
    public decimal TaxOff { get; init; }

    /// <summary>The cash discount as XRechnung writes it (<c>#SKONTO#TAGE=…#PROZENT=…#</c>).</summary>
    public string? Terms { get; init; }

    public string? ExemptionReason { get; init; }

    /// <summary>The amounts per category and rate.</summary>
    public IReadOnlyList<(string Category, decimal Percent, decimal Net, decimal Tax)> Taxes
    {
        get
        {
            var parts = Lines.Select(l => (l.Category, l.Percent, l.Amount)).Concat(Allowances.Select(a => (a.Category, a.Percent, Amount: a.IsCharge ? a.Amount : -a.Amount)))
                .GroupBy(p => (p.Category, p.Percent)).Select(g => (g.Key.Category, g.Key.Percent, Net: g.Sum(p => p.Amount))).ToList();
            return [.. parts.Select((p, i) => (p.Category, p.Percent, p.Net, Math.Round(p.Net * p.Percent / 100m, 2, MidpointRounding.AwayFromZero) + (i == 0 ? TaxOff : 0m)))];
        }
    }

    public decimal Net => Taxes.Sum(t => t.Net);

    public decimal Gross => Taxes.Sum(t => t.Net + t.Tax);

    public decimal Payable => Gross + Rounding - Prepaid;

    /// <summary>The file.</summary>
    public byte[] Xml()
    {
        var text = new StringBuilder();
        void Add(string line) => text.Append(line).Append('\n');
        static string E(string? value) => SecurityElement.Escape(value) ?? string.Empty;
        static string N(decimal value) => value.ToString("0.00##", CultureInfo.InvariantCulture);
        static string D(DateOnly day) => "<udt:DateTimeString format=\"102\">" + day.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "</udt:DateTimeString>";
        Add("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        Add("<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" xmlns:udt=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\">");
        Add("<rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0</ram:ID></ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext>");
        Add($"<rsm:ExchangedDocument><ram:ID>{E(Number)}</ram:ID><ram:TypeCode>{TypeCode}</ram:TypeCode><ram:IssueDateTime>{D(Date)}</ram:IssueDateTime></rsm:ExchangedDocument>");
        Add("<rsm:SupplyChainTradeTransaction>");
        foreach (var (line, index) in Lines.Select((l, i) => (l, i)))
        {
            Add($"<ram:IncludedSupplyChainTradeLineItem><ram:AssociatedDocumentLineDocument><ram:LineID>{index + 1}</ram:LineID></ram:AssociatedDocumentLineDocument>");
            Add($"<ram:SpecifiedTradeProduct>{(line.Sku is null ? null : $"<ram:SellerAssignedID>{E(line.Sku)}</ram:SellerAssignedID>")}<ram:Name>{E(line.Name)}</ram:Name></ram:SpecifiedTradeProduct>");
            Add($"<ram:SpecifiedLineTradeAgreement><ram:NetPriceProductTradePrice><ram:ChargeAmount>{N(line.Price)}</ram:ChargeAmount></ram:NetPriceProductTradePrice></ram:SpecifiedLineTradeAgreement>");
            Add($"<ram:SpecifiedLineTradeDelivery><ram:BilledQuantity unitCode=\"C62\">{N(line.Quantity)}</ram:BilledQuantity></ram:SpecifiedLineTradeDelivery>");
            Add($"<ram:SpecifiedLineTradeSettlement><ram:ApplicableTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:CategoryCode>{line.Category}</ram:CategoryCode><ram:RateApplicablePercent>{N(line.Percent)}</ram:RateApplicablePercent></ram:ApplicableTradeTax>");
            Add($"<ram:SpecifiedTradeSettlementLineMonetarySummation><ram:LineTotalAmount>{N(line.Amount)}</ram:LineTotalAmount></ram:SpecifiedTradeSettlementLineMonetarySummation></ram:SpecifiedLineTradeSettlement></ram:IncludedSupplyChainTradeLineItem>");
        }

        Add("<ram:ApplicableHeaderTradeAgreement><ram:SellerTradeParty>");
        Add($"<ram:Name>{E(Seller)}</ram:Name><ram:PostalTradeAddress><ram:PostcodeCode>80339</ram:PostcodeCode><ram:LineOne>Landsberger Str. 101</ram:LineOne><ram:CityName>Muenchen</ram:CityName><ram:CountryID>{SellerCountry}</ram:CountryID></ram:PostalTradeAddress>");
        if (SellerTax is not null)
        {
            Add($"<ram:SpecifiedTaxRegistration><ram:ID schemeID=\"FC\">{E(SellerTax)}</ram:ID></ram:SpecifiedTaxRegistration>");
        }

        if (SellerVat is not null)
        {
            Add($"<ram:SpecifiedTaxRegistration><ram:ID schemeID=\"VA\">{E(SellerVat)}</ram:ID></ram:SpecifiedTaxRegistration>");
        }

        Add($"</ram:SellerTradeParty><ram:BuyerTradeParty><ram:Name>{E(Buyer)}</ram:Name>{(BuyerVat is null ? null : $"<ram:SpecifiedTaxRegistration><ram:ID schemeID=\"VA\">{E(BuyerVat)}</ram:ID></ram:SpecifiedTaxRegistration>")}</ram:BuyerTradeParty>");
        if (Order is not null)
        {
            Add($"<ram:BuyerOrderReferencedDocument><ram:IssuerAssignedID>{E(Order)}</ram:IssuerAssignedID></ram:BuyerOrderReferencedDocument>");
        }

        Add("</ram:ApplicableHeaderTradeAgreement><ram:ApplicableHeaderTradeDelivery>");
        if (Supply is { } supply)
        {
            Add($"<ram:ActualDeliverySupplyChainEvent><ram:OccurrenceDateTime>{D(supply)}</ram:OccurrenceDateTime></ram:ActualDeliverySupplyChainEvent>");
        }

        Add($"</ram:ApplicableHeaderTradeDelivery><ram:ApplicableHeaderTradeSettlement><ram:InvoiceCurrencyCode>{Currency}</ram:InvoiceCurrencyCode>");
        if (Iban is not null)
        {
            Add($"<ram:SpecifiedTradeSettlementPaymentMeans><ram:TypeCode>58</ram:TypeCode><ram:PayeePartyCreditorFinancialAccount><ram:IBANID>{Iban}</ram:IBANID></ram:PayeePartyCreditorFinancialAccount></ram:SpecifiedTradeSettlementPaymentMeans>");
        }

        foreach (var tax in Taxes)
        {
            Add($"<ram:ApplicableTradeTax><ram:CalculatedAmount>{N(tax.Tax)}</ram:CalculatedAmount><ram:TypeCode>VAT</ram:TypeCode>{(tax.Category == "S" || ExemptionReason is null ? null : $"<ram:ExemptionReason>{E(ExemptionReason)}</ram:ExemptionReason>")}<ram:BasisAmount>{N(tax.Net)}</ram:BasisAmount><ram:CategoryCode>{tax.Category}</ram:CategoryCode><ram:RateApplicablePercent>{N(tax.Percent)}</ram:RateApplicablePercent></ram:ApplicableTradeTax>");
        }

        foreach (var allowance in Allowances)
        {
            Add($"<ram:SpecifiedTradeAllowanceCharge><ram:ChargeIndicator><udt:Indicator>{(allowance.IsCharge ? "true" : "false")}</udt:Indicator></ram:ChargeIndicator><ram:ActualAmount>{N(allowance.Amount)}</ram:ActualAmount><ram:Reason>{E(allowance.Reason)}</ram:Reason><ram:CategoryTradeTax><ram:TypeCode>VAT</ram:TypeCode><ram:CategoryCode>{allowance.Category}</ram:CategoryCode><ram:RateApplicablePercent>{N(allowance.Percent)}</ram:RateApplicablePercent></ram:CategoryTradeTax></ram:SpecifiedTradeAllowanceCharge>");
        }

        if (Due is not null || Terms is not null)
        {
            Add($"<ram:SpecifiedTradePaymentTerms>{(Terms is null ? null : $"<ram:Description>{E(Terms)}</ram:Description>")}{(Due is { } due ? $"<ram:DueDateDateTime>{D(due)}</ram:DueDateDateTime>" : null)}</ram:SpecifiedTradePaymentTerms>");
        }

        Add($"<ram:SpecifiedTradeSettlementHeaderMonetarySummation><ram:LineTotalAmount>{N(Lines.Sum(l => l.Amount))}</ram:LineTotalAmount><ram:ChargeTotalAmount>{N(Allowances.Where(a => a.IsCharge).Sum(a => a.Amount))}</ram:ChargeTotalAmount><ram:AllowanceTotalAmount>{N(Allowances.Where(a => !a.IsCharge).Sum(a => a.Amount))}</ram:AllowanceTotalAmount><ram:TaxBasisTotalAmount>{N(Net)}</ram:TaxBasisTotalAmount><ram:TaxTotalAmount currencyID=\"{Currency}\">{N(Taxes.Sum(t => t.Tax))}</ram:TaxTotalAmount><ram:RoundingAmount>{N(Rounding)}</ram:RoundingAmount><ram:GrandTotalAmount>{N(Gross)}</ram:GrandTotalAmount><ram:TotalPrepaidAmount>{N(Prepaid)}</ram:TotalPrepaidAmount><ram:DuePayableAmount>{N(Payable)}</ram:DuePayableAmount></ram:SpecifiedTradeSettlementHeaderMonetarySummation>");
        if (Preceding is not null)
        {
            Add($"<ram:InvoiceReferencedDocument><ram:IssuerAssignedID>{E(Preceding)}</ram:IssuerAssignedID></ram:InvoiceReferencedDocument>");
        }

        Add("</ram:ApplicableHeaderTradeSettlement></rsm:SupplyChainTradeTransaction></rsm:CrossIndustryInvoice>");
        return Encoding.UTF8.GetBytes(text.ToString());
    }
}
