using MatBiz.Domain.Stock;

namespace MatBiz.Domain.Tests.Stock;

/// <summary>The pure rules of the stock (W-01): quantities, what is available, the reorder level and the moving average.</summary>
public sealed class StockRulesTests
{
    [Fact]
    public void Quantities_have_three_places_and_zero_is_none()
    {
        Assert.Equal(1.235m, StockRules.Round(1.2345m));
        Assert.Equal(-1.235m, StockRules.Round(-1.2345m));
        Assert.True(StockRules.IsBookable(0.001m));
        Assert.True(StockRules.IsBookable(-10_000_000m));
        Assert.False(StockRules.IsBookable(0m));
        Assert.False(StockRules.IsBookable(0.0004m));
        Assert.False(StockRules.IsBookable(10_000_000.001m));
    }

    [Theory]
    [InlineData(5, 2, 3, 0)]
    [InlineData(1, 2, -1, 1)]
    [InlineData(2, 2, 0, 0)]
    [InlineData(-3, 0, -3, 3)]
    [InlineData(-3, 2, -5, 5)]
    public void Available_is_the_stock_less_what_is_reserved_and_may_be_negative(int onHand, int reserved, int available, int shortage)
    {
        Assert.Equal(available, StockRules.Available(onHand, reserved));
        Assert.Equal(shortage, StockRules.Shortage(onHand, reserved));
    }

    [Fact]
    public void Below_the_reorder_level_means_less_than_it_never_exactly_it()
    {
        Assert.True(StockRules.IsBelowReorderLevel(4.999m, 5m));
        Assert.False(StockRules.IsBelowReorderLevel(5m, 5m));
        Assert.False(StockRules.IsBelowReorderLevel(-1m, null));
        Assert.True(StockRules.IsBelowReorderLevel(0m, 1m));
        Assert.False(StockRules.IsBelowReorderLevel(0m, 0m));
        Assert.True(StockRules.IsBelowReorderLevel(-1m, 0m));
    }

    [Fact]
    public void The_average_moves_with_every_receipt_that_has_a_cost()
    {
        // 10 at 4.00 and 5 at 7.00: 75.00 over 15
        Assert.Equal(5m, StockRules.Average(10m, 4m, 5m, 7m));

        // 1 at 1.00 and 2 at 2.00: 5 / 3, kept with six places
        Assert.Equal(1.666667m, StockRules.Average(1m, 1m, 2m, 2m));

        // a receipt that cost nothing counts with 0
        Assert.Equal(2m, StockRules.Average(5m, 4m, 5m, 0m));
    }

    [Fact]
    public void Without_a_cost_and_for_goods_that_leave_the_average_stays()
    {
        Assert.Equal(4m, StockRules.Average(10m, 4m, 5m, null));
        Assert.Equal(4m, StockRules.Average(10m, 4m, -5m, 7m));
        Assert.Null(StockRules.Average(10m, null, 5m, null));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(-30)]
    public void A_receipt_into_an_empty_or_a_negative_stock_sets_the_average_to_its_cost(int onHand) =>
        Assert.Equal(7m, StockRules.Average(onHand, 4m, 5m, 7m));

    [Fact]
    public void A_receipt_into_a_stock_nobody_knows_the_cost_of_sets_the_average() => Assert.Equal(7m, StockRules.Average(10m, null, 5m, 7m));

    [Fact]
    public void The_value_is_not_rounded_and_adds_up_over_the_locations()
    {
        Assert.Equal(16.66667m, StockRules.Value(10m, 1.666667m));
        Assert.Equal(StockRules.Value(3m, 4m), StockRules.Value(5m, 4m) + StockRules.Value(-2m, 4m));
        Assert.Null(StockRules.Value(3m, null));
        Assert.Equal(0m, StockRules.Value(0m, null));
    }
}
