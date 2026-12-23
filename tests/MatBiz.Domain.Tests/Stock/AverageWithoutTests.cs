using MatBiz.Domain.Stock;

namespace MatBiz.Domain.Tests.Stock;

/// <summary>The average after goods left that had come in by mistake (W-03).</summary>
public sealed class AverageWithoutTests
{
    [Fact]
    public void Taking_a_receipt_back_leaves_the_average_as_it_was()
    {
        // ten at 20, ten more at 40: 30; without them 20 again
        var together = StockRules.Average(10m, 20m, 10m, 40m);
        Assert.Equal(30m, together);
        Assert.Equal(20m, StockRules.AverageWithout(20m, together, 10m, 40m));
    }

    [Fact]
    public void The_average_never_falls_below_nothing_and_stays_when_nothing_is_left()
    {
        Assert.Equal(30m, StockRules.AverageWithout(10m, 30m, 10m, 40m)); // nothing left
        Assert.Equal(30m, StockRules.AverageWithout(5m, 30m, 10m, 40m)); // others took them meanwhile
        Assert.Equal(10m, StockRules.AverageWithout(12m, 10m, 10m, 40m)); // the rest would be worth less than nothing
        Assert.Null(StockRules.AverageWithout(12m, null, 2m, 40m));
    }
}
