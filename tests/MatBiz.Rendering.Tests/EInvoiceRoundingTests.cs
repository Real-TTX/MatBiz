using MatBiz.Rendering.EInvoicing;
using static MatBiz.Rendering.Tests.EInvoiceSamples;

namespace MatBiz.Rendering.Tests;

/// <summary>
/// X-04: an invoice in CHF whose amount to pay is rounded to 0.05 carries the rounding (BT-114) and the rounded amount to pay (BT-115) in its XML,
/// the same amount as the paper and the QR-bill. Both files go to the validator of the KoSIT in the CI (<see cref="EInvoiceSamples.Keep"/>).
/// </summary>
public sealed class EInvoiceRoundingTests
{
    static EInvoiceRoundingTests() => RenderingSetup.Configure();

    /// <summary>One position of 100.33 at 8.1 %: tax 8.13, total 108.46, to pay 108.45 (rounding -0.01).</summary>
    private static EInvoiceData Swiss() => Standard() with
    {
        Currency = "CHF",
        Seller = Seller() with
        {
            Name = "Seeklang AG",
            Address = new EInvoiceAddress("Bahnhofstrasse 10", null, "8001", "Z\u00fcrich", "CH"),
            VatId = "CHE123456789MWST",
            TaxNumber = null,
        },
        Buyer = Buyer() with { Address = new EInvoiceAddress("Seestrasse 5", null, "6006", "Luzern", "CH") },
        Lines = [Line(1, "Beratung", 1, 100.33m, 100.33m, percent: 8.1m, unit: "Std")],
        Taxes = [new EInvoiceTax(EInvoiceCategory.S, 8.1m, 100.33m, 8.13m)],
        Totals = new EInvoiceTotals(100.33m, 0m, 100.33m, 8.13m, 108.46m, 108.45m) { Rounding = -0.01m },
        BankAccounts = [new EInvoiceBankAccount("CH93 0076 2011 6238 5295 7", null, "Kantonalbank", "Seeklang AG")],
        PaymentReference = SwissQrBills.CreditorReference("2026-0042"),
    };

    [Theory]
    [InlineData(EInvoiceProfile.XRechnung, "x04-chf-rounding-xrechnung")]
    [InlineData(EInvoiceProfile.ZugferdEn16931, "x04-chf-rounding-zugferd")]
    public void The_xml_carries_the_rounding_and_the_amount_to_pay_of_the_paper(EInvoiceProfile profile, string name)
    {
        var data = Swiss();
        Assert.Empty(EInvoiceRules.Check(data, profile));

        var xml = EInvoiceWriter.Xml(data, profile);
        Keep(name, xml);

        var totals = Read(xml).Descendants(Ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Single();
        string Amount(string element) => totals.Element(Ram + element)!.Value;
        Assert.Equal("108.46", Amount("GrandTotalAmount"));
        Assert.Equal("-0.01", Amount("RoundingAmount"));
        Assert.Equal("108.45", Amount("DuePayableAmount"));
        Assert.Equal("CHF", Read(xml).Descendants(Ram + "InvoiceCurrencyCode").Single().Value);

        // francs are no SEPA: a credit transfer outside SEPA (30), with the reference of the payment part (BT-83)
        Assert.Equal("30", Read(xml).Descendants(Ram + "SpecifiedTradeSettlementPaymentMeans").Single().Element(Ram + "TypeCode")!.Value);
        Assert.Equal(data.PaymentReference, Read(xml).Descendants(Ram + "PaymentReference").Single().Value);
    }

    [Fact]
    public void Without_rounding_no_rounding_is_written_and_a_wrong_amount_to_pay_is_found()
    {
        var plain = EInvoiceWriter.Xml(Standard(), EInvoiceProfile.XRechnung);
        Assert.Empty(Read(plain).Descendants(Ram + "RoundingAmount"));
        Assert.Empty(Read(plain).Descendants(Ram + "PaymentReference"));
        Assert.Equal("58", Read(plain).Descendants(Ram + "SpecifiedTradeSettlementPaymentMeans").Single().Element(Ram + "TypeCode")!.Value);

        // BR-CO-16: the amount to pay is the total plus the rounding
        var wrong = Swiss() with { Totals = Swiss().Totals with { DuePayable = 108.46m } };
        var finding = Assert.Single(EInvoiceRules.Check(wrong, EInvoiceProfile.ZugferdEn16931));
        Assert.Equal((EInvoiceFindings.TotalsMismatch, "Totals.DuePayable"), (finding.Code, finding.Field));
    }
}
