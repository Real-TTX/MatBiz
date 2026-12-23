using MatBiz.Domain.Documents;
using MatBiz.Domain.Purchasing;

namespace MatBiz.Domain.Tests.Purchasing;

/// <summary>How much is ordered and from whom (W-03), and what a unit of an order costs.</summary>
public sealed class ReorderRulesTests
{
    [Theory]
    [InlineData(3, 10, 20, 0, 17)] // up to the target level
    [InlineData(3, 10, null, 0, 7)] // without one up to the reorder level
    [InlineData(-1, 2, 5, 0, 6)] // a shortage is ordered too
    [InlineData(3, 10, 5, 0, 7)] // a target below the reorder level counts as that
    [InlineData(3, null, null, 0, 0)] // without a level nothing is missing
    public void An_order_fills_up_to_the_target(int available, int? level, int? target, int onItsWay, int expected) =>
        Assert.Equal(expected, ReorderRules.Quantity(available, level, target, onItsWay));

    [Theory]
    [InlineData(12, 5)] // a part is on its way: the rest
    [InlineData(17, 0)] // exactly enough
    [InlineData(30, 0)] // more than enough
    public void What_is_on_its_way_is_not_ordered_again(int onItsWay, int expected) => Assert.Equal(expected, ReorderRules.Quantity(3m, 10m, 20m, onItsWay));

    [Fact]
    public void A_supplier_gets_no_less_than_it_delivers_and_nothing_when_there_is_enough()
    {
        Assert.Equal(25m, ReorderRules.Quantity(3m, 10m, 20m, 0m, minQuantity: 25m));
        Assert.Equal(17m, ReorderRules.Quantity(3m, 10m, 20m, 0m, minQuantity: 5m));
        Assert.Equal(0m, ReorderRules.Quantity(20m, 10m, 20m, 0m, minQuantity: 25m));
        Assert.Equal(0.5m, ReorderRules.Quantity(1.5m, 2m, null, 0m));
    }

    [Fact]
    public void The_preferred_supplier_comes_first_then_the_cheapest()
    {
        var (cheap, dear, preferred) = (Source(10m), Source(12m), Source(15m, preferred: true));
        Assert.Equal(preferred, ReorderRules.Choose([dear, preferred, cheap], "EUR"));
        Assert.Equal(cheap, ReorderRules.Choose([dear, cheap], "EUR"));

        // a blocked one is no choice, not even the preferred one
        Assert.Equal(cheap, ReorderRules.Choose([dear, preferred with { IsBlocked = true }, cheap], "EUR"));
        Assert.Null(ReorderRules.Choose([cheap with { IsBlocked = true }], "EUR"));
        Assert.Null(ReorderRules.Choose([], "EUR"));

        // another currency is not compared by its figure; the same price goes to who is faster
        Assert.Equal(dear, ReorderRules.Choose([cheap with { Currency = "USD" }, dear], "EUR"));
        var fast = cheap with { Id = Guid.NewGuid(), LeadTimeDays = 1 };
        Assert.Equal(fast, ReorderRules.Choose([cheap with { LeadTimeDays = 9 }, fast], "EUR"));
    }

    [Theory]
    [InlineData(100, 10, 0, 0, 90)] // the discount of the line
    [InlineData(100, 10, 1000, 100, 81)] // and the share of the discount of the order
    [InlineData(100, 0, 0, 0, 100)]
    public void A_unit_costs_its_net_price_after_the_discounts(int price, int discount, int lines, int off, int expected) =>
        Assert.Equal(expected, PurchaseCost.PerUnit(price, discount, PriceMode.Net, 19m, lines, off));

    [Fact]
    public void A_gross_price_loses_its_tax_and_the_cost_keeps_six_places()
    {
        Assert.Equal(100m, PurchaseCost.PerUnit(119m, 0m, PriceMode.Gross, 19m, 119m, 0m));
        Assert.Equal(33.333333m, PurchaseCost.PerUnit(100m, 0m, PriceMode.Net, 19m, 300m, 200m));
    }

    private static ReorderSource Source(decimal price, bool preferred = false) => new(Guid.NewGuid(), price, "EUR", 1m, 5, preferred);
}
