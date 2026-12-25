using MatBiz.Domain.Tests.Tax;
using MatBiz.Domain.Used;

namespace MatBiz.Domain.Tests.Used;

/// <summary>The margin scheme (E-01): the margin of a piece, and what later documents and bookings make of it.</summary>
public sealed class MarginSchemeTests
{
    private static readonly MarginSale Turntable = new(1m, 449m, 249m, 19m);

    [Theory]
    [InlineData("449.00", "249.00", "19", "200.00", "168.07", "31.93")]
    [InlineData("449.00", "249.00", "7", "200.00", "186.92", "13.08")]
    [InlineData("449.00", "249.00", "0", "200.00", "200.00", "0.00")]
    [InlineData("0.05", "0.04", "19", "0.01", "0.01", "0.00")]
    [InlineData("249.00", "249.00", "19", "0", "0", "0")]
    [InlineData("200.00", "249.00", "19", "0", "0", "0")]
    [InlineData("-10.00", "0.00", "19", "0", "0", "0")]
    public void The_tax_is_in_the_margin_and_a_loss_counts_as_zero(string sale, string purchase, string percent, string margin, string net, string vat)
    {
        var result = MarginScheme.Compute(Inv.Dec(sale), Inv.Dec(purchase), Inv.Dec(percent));

        Assert.Equal(new MarginResult(Inv.Dec(margin), Inv.Dec(net), Inv.Dec(vat)), result);
    }

    [Fact]
    public void Taking_the_whole_piece_back_books_exactly_what_the_invoice_booked()
    {
        var sold = MarginScheme.State(Turntable, 1m);
        Assert.Equal(new MarginAmounts(1m, 449m, 249m, 200m, 168.07m, 31.93m), sold);

        Assert.Equal(new MarginAmounts(-1m, -449m, -249m, -200m, -168.07m, -31.93m), MarginAmounts.Zero.Less(sold));
    }

    [Fact]
    public void Parts_taken_back_one_after_another_add_up_to_zero_to_the_cent()
    {
        var sale = new MarginSale(3m, 100m, 33.33m, 19m);
        var states = new[] { 3m, 2m, 1m, 0m }.Select(left => MarginScheme.State(sale, left)).ToList();
        var entries = states.Skip(1).Zip(states, (after, before) => after.Less(before)).Prepend(states[0]).ToList();

        Assert.All(entries, e => Assert.Equal(e.Margin, e.MarginNet + e.MarginVat));
        Assert.Equal(0m, entries.Sum(e => e.Quantity));
        Assert.Equal(0m, entries.Sum(e => e.SalePrice));
        Assert.Equal(0m, entries.Sum(e => e.PurchasePrice));
        Assert.Equal(0m, entries.Sum(e => e.Margin));
        Assert.Equal(0m, entries.Sum(e => e.MarginVat));
    }

    [Fact]
    public void A_part_taken_back_is_a_share_of_the_margin_of_the_invoice()
    {
        // two pieces: 200.00 margin, 31.93 tax. Half of it is no new computation: 15.97 stay, 15.96 go
        var back = MarginScheme.State(new MarginSale(2m, 449m, 249m, 19m), 1m).Less(MarginScheme.State(new MarginSale(2m, 449m, 249m, 19m), 2m));

        Assert.Equal(-100m, back.Margin);
        Assert.Equal(-15.96m, back.MarginVat);
    }

    [Fact]
    public void A_cash_discount_lowers_the_sales_price_and_so_the_margin()
    {
        var after = MarginScheme.State(Turntable, 1m, 8.98m);

        Assert.Equal(440.02m, after.SalePrice);
        Assert.Equal(191.02m, after.Margin);
        Assert.Equal(160.52m, after.MarginNet);
        Assert.Equal(30.50m, after.MarginVat);
    }

    [Fact]
    public void A_cash_discount_above_the_margin_leaves_none()
    {
        var after = MarginScheme.State(new MarginSale(1m, 250m, 249m, 19m), 1m, 5m);

        Assert.Equal(245m, after.SalePrice);
        Assert.Equal(0m, after.Margin);
        Assert.Equal(0m, after.MarginVat);
    }

    [Fact]
    public void After_a_cancellation_nothing_is_left_whether_the_discount_was_taken_back_before_or_after()
    {
        // sold, discount, cancelled, discount taken back
        var first = new[] { MarginScheme.State(Turntable, 1m), MarginScheme.State(Turntable, 1m, 8.98m), MarginScheme.State(Turntable, 0m, 8.98m), MarginScheme.State(Turntable, 0m) };

        // sold, discount, discount taken back, cancelled
        var second = new[] { MarginScheme.State(Turntable, 1m), MarginScheme.State(Turntable, 1m, 8.98m), MarginScheme.State(Turntable, 1m), MarginScheme.State(Turntable, 0m) };

        Assert.Equal(MarginAmounts.Zero, first[^1]);
        Assert.Equal(MarginAmounts.Zero, second[^1]);
        Assert.Equal(first[0], second[2]);
    }
}
