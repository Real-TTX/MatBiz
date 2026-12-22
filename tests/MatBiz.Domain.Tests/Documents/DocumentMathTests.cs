using MatBill.Domain.Billing;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tests.Tax;

namespace MatBiz.Domain.Tests.Documents;

public sealed class DocumentMathTests
{
    private static readonly TaxProfile De = TaxProfiles.Germany;
    private static readonly DateOnly Day = new(2026, 12, 11);

    private static TaxDecision Decision(string rateClass, string caseKey = TaxCaseKeys.Taxable)
    {
        var result = TaxEngine.Decide(De, caseKey, rateClass, Day);
        Assert.True(result.IsOk, result.Problem?.Code);
        return result.Value!;
    }

    private static readonly TaxDecision Standard = Decision(TaxRateClasses.Standard);
    private static readonly TaxDecision Reduced = Decision(TaxRateClasses.Reduced);

    [Fact]
    public void A_line_is_quantity_times_price_less_discount_rounded_to_cents()
    {
        Assert.Equal(25.98m, DocumentMath.LineAmount(2m, 12.99m));
        Assert.Equal(23.38m, DocumentMath.LineAmount(2m, 12.99m, 10m));
        Assert.Equal(0.33m, DocumentMath.LineAmount(1m, 0.325m));
        Assert.Equal(-25.98m, DocumentMath.LineAmount(-2m, 12.99m));
        Assert.Equal(0m, DocumentMath.LineAmount(3m, 10m, 100m));
    }

    [Fact]
    public void The_quote_of_the_mockup_adds_up()
    {
        // docs/rebuild/mockups/04-beleg.html: six positions at 19 %, 54,82 off, 6.480,00 to pay
        var lines = Inv.Decs("712.00;649.00;136.00;840.00;2040.00;1123.20").Select(a => new DocumentAmount(Standard, a));

        var totals = DocumentMath.Totals(lines, PriceMode.Net, DocumentDiscount.OfAmount(54.82m), De);

        Assert.Equal(5500.20m, totals.LinesTotal);
        Assert.Equal(54.82m, totals.Discount);
        Assert.Equal(5445.38m, totals.Net);
        Assert.Equal(1034.62m, totals.Tax);
        Assert.Equal(6480.00m, totals.Gross);
        var line = Assert.Single(totals.TaxLines);
        Assert.Equal((19m, 5445.38m, 1034.62m), (line.Percent, line.Net, line.Tax));
    }

    [Fact]
    public void A_percent_discount_reduces_every_tax_group()
    {
        var totals = DocumentMath.Totals([new(Standard, 100m), new(Reduced, 50m)], PriceMode.Net, DocumentDiscount.OfPercent(10m), De);

        Assert.Equal(150m, totals.LinesTotal);
        Assert.Equal(15m, totals.Discount);
        Assert.Equal([17.10m, 3.15m], totals.TaxLines.Select(t => t.Tax));
        Assert.Equal([90m, 45m], totals.TaxLines.Select(t => t.Net));
        Assert.Equal(135m, totals.Net);
        Assert.Equal(20.25m, totals.Tax);
        Assert.Equal(155.25m, totals.Gross);
    }

    [Fact]
    public void An_amount_discount_is_spread_and_the_largest_group_takes_the_rest()
    {
        var totals = DocumentMath.Totals([new(Standard, 100m), new(Reduced, 50m)], PriceMode.Net, DocumentDiscount.OfAmount(10m), De);

        // 10 × 50 / 150 = 3,33 for 7 %; the 19 % group takes the rest, 6,67
        Assert.Equal([93.33m, 46.67m], totals.TaxLines.Select(t => t.Net));
        Assert.Equal([17.73m, 3.27m], totals.TaxLines.Select(t => t.Tax));
        Assert.Equal(10m, totals.Discount);
        Assert.Equal(140.00m, totals.Net);
        Assert.Equal(21.00m, totals.Tax);
        Assert.Equal(161.00m, totals.Gross);
    }

    [Fact]
    public void An_amount_discount_never_loses_a_cent_over_three_groups()
    {
        var zero = Decision(TaxRateClasses.Zero);
        var totals = DocumentMath.Totals([new(Standard, 33.33m), new(Reduced, 33.33m), new(zero, 33.34m)], PriceMode.Net, DocumentDiscount.OfAmount(1m), De);

        Assert.Equal(1m, totals.Discount);
        Assert.Equal(99m, totals.TaxLines.Sum(t => t.Net));
    }

    [Fact]
    public void Gross_prices_keep_the_gross_total()
    {
        var totals = DocumentMath.Totals([new(Standard, 119.00m), new(Reduced, 10.70m)], PriceMode.Gross, null, De);

        Assert.Equal(129.70m, totals.LinesTotal);
        Assert.Equal(110.00m, totals.Net);
        Assert.Equal(19.70m, totals.Tax);
        Assert.Equal(129.70m, totals.Gross);
    }

    [Fact]
    public void Without_discount_the_totals_equal_InvoiceMath()
    {
        (decimal Quantity, decimal Price, TaxDecision Decision)[] lines =
        [
            (2m, 12.99m, Standard), (1m, 0.325m, Standard), (3.5m, 7.10m, Reduced), (1m, 1500m, Standard), (0.333m, 3m, Reduced),
        ];

        var ours = DocumentMath.Totals(lines.Select(l => new DocumentAmount(l.Decision, DocumentMath.LineAmount(l.Quantity, l.Price))), PriceMode.Net, null, De);
        var matBill = InvoiceMath.Totals(lines.Select(l => new LineAmounts(l.Quantity, l.Price, l.Decision.Percent)));

        Assert.Equal(matBill.Net, ours.Net);
        Assert.Equal(matBill.Tax, ours.Tax);
        Assert.Equal(matBill.Gross, ours.Gross);
        Assert.Equal(matBill.Taxes.Select(t => (t.Rate, t.Net, t.Tax)), ours.TaxLines.Select(t => (t.Percent, t.Net, t.Tax)));
    }

    [Fact]
    public void A_counter_document_with_negated_lines_and_discount_negates_every_total()
    {
        var original = DocumentMath.Totals([new(Standard, 100m), new(Reduced, 50m)], PriceMode.Net, DocumentDiscount.OfAmount(10m), De);
        var counter = DocumentMath.Totals([new(Standard, -100m), new(Reduced, -50m)], PriceMode.Net, DocumentDiscount.OfAmount(-10m), De);

        Assert.Equal((-original.LinesTotal, -original.Discount, -original.Net, -original.Tax, -original.Gross),
            (counter.LinesTotal, counter.Discount, counter.Net, counter.Tax, counter.Gross));
    }

    [Fact]
    public void Self_assessed_cases_show_no_tax()
    {
        var reverse = Decision(TaxRateClasses.Standard, TaxCaseKeys.ReverseCharge);
        var totals = DocumentMath.Totals([new(reverse, 1000m)], PriceMode.Net, null, De);

        Assert.Equal((1000m, 0m, 1000m), (totals.Net, totals.Tax, totals.Gross));
    }

    [Fact]
    public void Both_forms_of_discount_are_refused_and_no_lines_give_nothing()
    {
        Assert.Throws<ArgumentException>(() => DocumentMath.Totals([new(Standard, 1m)], PriceMode.Net, new DocumentDiscount(5m, 1m)));
        Assert.Same(DocumentTotals.Empty, DocumentMath.Totals([], PriceMode.Net, DocumentDiscount.OfAmount(5m)));
    }

    [Fact]
    public void Cash_discount_and_due_date()
    {
        var cash = CashDiscount.Of(6480.00m, 2m, 7, Day);

        Assert.Equal(129.60m, cash.Amount);
        Assert.Equal(6350.40m, cash.Payable);
        Assert.Equal(new DateOnly(2026, 12, 18), cash.Until);
        Assert.Equal(new DateOnly(2026, 12, 25), DocumentMath.DueDate(Day, 14));
        Assert.Equal(new DateOnly(2026, 12, 25), InvoiceMath.DueDate(Day, 14));
        Assert.Equal(0m, CashDiscount.Of(100m, 0m, 0, Day).Amount);
    }
}
