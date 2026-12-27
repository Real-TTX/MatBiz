using MatBiz.Domain.Site;

namespace MatBiz.Domain.Tests.Site;

/// <summary>What a progress or final invoice bills and what its statement says (E-07).</summary>
public sealed class ProgressBillingTests
{
    private static readonly Guid Line = Guid.Parse("00000000-0000-0000-0000-000000000001");

    // ordered, done, taken, drafted -> quantity of this invoice, excess
    [Theory]
    [InlineData(100, 40, 0, 0, 40, 0)] // the first progress invoice
    [InlineData(100, 70, 40, 0, 30, 0)] // the second bills only what is new
    [InlineData(100, 70, 40, 10, 20, 0)] // a draft somebody made counts as billed
    [InlineData(100, 100, 70, 0, 30, 0)] // the rest
    [InlineData(100, 112.5, 70, 0, 30, 12.5)] // more than was ordered
    [InlineData(100, 112.5, 100, 0, 0, 12.5)]
    [InlineData(0, 5, 0, 0, 0, 5)]
    [InlineData(-10, -4, 0, 0, -4, 0)] // a deduction runs the other way
    [InlineData(-10, -10, -4, 0, -6, 0)]
    [InlineData(-10, -12, -4, 0, -6, -2)]
    public void An_invoice_bills_only_what_is_new(decimal ordered, decimal done, decimal taken, decimal drafted, decimal quantity, decimal excess)
    {
        var shares = ProgressBilling.Shares([new ProgressLine(Line, ordered, done, taken, drafted)]);
        Assert.Equal([new ProgressShare(Line, quantity, excess)], shares.Lines);
        Assert.Empty(shares.BelowBilled);
        Assert.Empty(shares.Unknown);
    }

    [Theory]
    [InlineData(100, 40, 40, 0)]
    [InlineData(100, 0, 0, 0)]
    [InlineData(100, 100, 60, 40)]
    public void Nothing_new_is_nothing_to_bill(decimal ordered, decimal done, decimal taken, decimal drafted) =>
        Assert.Empty(ProgressBilling.Shares([new ProgressLine(Line, ordered, done, taken, drafted)]).Lines);

    [Theory]
    [InlineData(100, 30, 40, 0)]
    [InlineData(100, 30, 20, 20)]
    [InlineData(-10, -3, -4, 0)]
    [InlineData(-10, 3, 0, 0)]
    public void Less_than_is_billed_is_an_error(decimal ordered, decimal done, decimal taken, decimal drafted)
    {
        var shares = ProgressBilling.Shares([new ProgressLine(Line, ordered, done, taken, drafted)]);
        Assert.Equal([Line], shares.BelowBilled);
        Assert.Empty(shares.Lines);
    }

    [Fact]
    public void A_line_nobody_said_anything_about_is_unknown_and_not_zero()
    {
        Assert.Equal([Line], ProgressBilling.Shares([new ProgressLine(Line, 10m, null, 4m, 0m)]).Unknown);
        Assert.Empty(ProgressBilling.Shares([new ProgressLine(Line, 10m, null, 10m, 0m)]).Unknown);
        Assert.Empty(ProgressBilling.Shares([new ProgressLine(Line, 10m, 0m, 0m, 0m)]).Unknown);
    }

    [Fact]
    public void The_statement_takes_every_invoice_off_once_with_the_tax_it_was_billed_with()
    {
        // the first was billed at 19 % and 7 %, then the rate rose to 20 %; a credit note took a part of the second back
        BilledInvoice first = new(Guid.NewGuid(), [new("taxable", 19m, 1000m, 190m), new("taxable", 7m, 100m, 7m)], 5m);
        BilledInvoice second = new(Guid.NewGuid(), ProgressBilling.Sum([new("taxable", 19m, 500m, 95m), new("taxable", 19m, -200m, -38m)]), 5m);
        BilledInvoice current = new(Guid.NewGuid(), [new("taxable", 20m, 400m, 80m)], 5m);
        var statement = ProgressBilling.Statement([first, second], current);

        Assert.Equal([new("taxable", 20m, 400m, 80m), new("taxable", 19m, 1300m, 247m), new("taxable", 7m, 100m, 7m)], statement.Total);
        Assert.Equal(statement.Total.Sum(t => t.Gross) - statement.Earlier.Sum(e => e.Gross), statement.Current.Gross);
        Assert.Equal((1297m, 357m, 480m), (first.Gross, second.Gross, current.Gross));

        // 5 % of the gross amounts: 64.85 + 17.85 + 24.00
        Assert.Equal((24m, 106.70m, 456m), (statement.Retention, statement.RetentionTotal, statement.Payable));
        Assert.Equal(80m, statement.Current.Tax);
    }

    [Theory]
    [InlineData(1190, 5, 59.50)]
    [InlineData(100.10, 5, 5.01)] // 5.005 goes away from zero
    [InlineData(1000, 0, 0)]
    [InlineData(-100.10, 5, -5.01)]
    public void What_is_kept_back_is_a_share_of_the_gross_amount(decimal gross, decimal percent, decimal expected) => Assert.Equal(expected, ProgressBilling.Retention(gross, percent));

    [Fact]
    public void A_state_in_percent_has_three_places()
    {
        Assert.Equal(3.333m, ProgressBilling.DoneAt(10m, 33.33m));
        Assert.Equal(0.334m, ProgressBilling.DoneAt(1m, 33.35m));
        Assert.Equal(-0.5m, ProgressBilling.DoneAt(-1m, 50m));
    }

    [Fact]
    public void Labour_is_a_share_of_each_rate_with_its_discount()
    {
        // 1000 of lines at 19 % with 10 % off: half of the lines is labour, so 450 of 900
        TaxShare[] taxes = [new("taxable", 19m, 900m, 171m), new("taxable", 7m, 100m, 7m)];
        var labour = ProgressBilling.Labour([new("taxable", 19m, 400m, 100m), new("taxable", 19m, 200m, 50m), new("taxable", 19m, 400m, 0m), new("taxable", 7m, 100m, 0m)], taxes);
        Assert.Equal([new TaxShare("taxable", 19m, 450m, 85.5m)], labour);

        // what nobody said is never taken for nothing
        Assert.Null(ProgressBilling.Labour([new("taxable", 19m, 400m, null)], taxes));
        Assert.Empty(ProgressBilling.Labour([new("taxable", 19m, 400m, 0m)], taxes)!);
    }
}
