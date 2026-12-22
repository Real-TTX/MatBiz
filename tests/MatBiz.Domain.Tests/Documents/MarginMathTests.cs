using MatBiz.Domain.Documents;

namespace MatBiz.Domain.Tests.Documents;

public sealed class MarginMathTests
{
    [Fact]
    public void The_margin_of_the_mockup()
    {
        var margin = MarginMath.Of(5445.38m, 3741.38m);
        Assert.Equal(1704.00m, margin.Amount);
        Assert.Equal(31.3m, margin.Percent);
    }

    [Fact]
    public void A_net_total_of_zero_has_no_percent_and_a_loss_is_negative()
    {
        Assert.Equal(new Margin(-12.50m, 0m), MarginMath.Of(0m, 12.50m));
        Assert.Equal(new Margin(-25.00m, -25.0m), MarginMath.Of(100m, 125m));
        Assert.Equal(new Margin(100m, 100.0m), MarginMath.Of(100m, 0m));
    }
}
