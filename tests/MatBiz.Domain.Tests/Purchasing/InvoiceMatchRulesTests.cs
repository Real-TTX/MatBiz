using MatBiz.Domain.Purchasing;

namespace MatBiz.Domain.Tests.Purchasing;

/// <summary>The three-way match of a supplier's invoice (W-04).</summary>
public sealed class InvoiceMatchRulesTests
{
    private static InvoiceMatchFacts Facts(decimal quantity = 10m, decimal received = 10m, decimal before = 0m, decimal price = 5m, decimal? agreed = 5m) =>
        new() { Quantity = quantity, Received = received, BilledBefore = before, UnitPrice = price, OrderPrice = agreed };

    [Fact]
    public void What_was_ordered_came_and_costs_what_was_agreed_is_right() =>
        Assert.Equal(InvoiceMatchResult.Ok, InvoiceMatchRules.Check(Facts(), 1m, 0m));

    [Theory]
    [InlineData(5.05, 1, InvoiceMatchResult.Ok)]
    [InlineData(5.06, 1, InvoiceMatchResult.PriceDeviation)]
    [InlineData(4.95, 1, InvoiceMatchResult.Ok)]
    [InlineData(4.94, 1, InvoiceMatchResult.PriceDeviation)]
    [InlineData(5.01, 0, InvoiceMatchResult.PriceDeviation)]
    [InlineData(5.05, -1, InvoiceMatchResult.PriceDeviation)]
    public void A_price_within_the_tolerance_is_right_and_beyond_it_deviates(double price, double tolerance, InvoiceMatchResult result) =>
        Assert.Equal(result, InvoiceMatchRules.Check(Facts(price: (decimal)price), (decimal)tolerance, 0m));

    [Fact]
    public void Rounding_never_deviates_but_small_prices_of_many_pieces_do()
    {
        // 9.99 for three pieces agreed at 3.3333
        Assert.Equal(InvoiceMatchResult.Ok, InvoiceMatchRules.Check(Facts(3m, 3m, price: 3.33m, agreed: 3.3333m), 0m, 0m));
        Assert.Equal(InvoiceMatchResult.PriceDeviation, InvoiceMatchRules.Check(Facts(10_000m, 10_000m, price: 0.008m, agreed: 0.004m), 1m, 0m));
    }

    [Fact]
    public void A_price_in_another_currency_is_not_compared() =>
        Assert.Equal(InvoiceMatchResult.Ok, InvoiceMatchRules.Check(Facts(price: 99m, agreed: null), 0m, 0m));

    [Theory]
    [InlineData(10, 9, 0, 0, InvoiceMatchResult.QuantityDeviation)]
    [InlineData(10, 9, 0, 1, InvoiceMatchResult.Ok)]
    [InlineData(4, 10, 7, 0, InvoiceMatchResult.QuantityDeviation)]
    [InlineData(3, 10, 7, 0, InvoiceMatchResult.Ok)]
    [InlineData(3, 0, 0, 5, InvoiceMatchResult.NotReceived)]
    public void No_more_is_billed_over_all_invoices_than_came(double quantity, double received, double before, double tolerance, InvoiceMatchResult result) =>
        Assert.Equal(result, InvoiceMatchRules.Check(Facts((decimal)quantity, (decimal)received, (decimal)before), 1m, (decimal)tolerance));

    [Fact]
    public void The_quantity_is_graver_than_the_price() =>
        Assert.Equal(InvoiceMatchResult.QuantityDeviation, InvoiceMatchRules.Check(Facts(12m, 10m, price: 9m), 1m, 0m));

    [Fact]
    public void A_line_without_a_quantity_deviates_from_nothing() =>
        Assert.Equal(InvoiceMatchResult.Ok, InvoiceMatchRules.Check(Facts(0m, 0m, price: 0m), 0m, 0m));

    [Theory]
    [InlineData(-4, 4, InvoiceMatchResult.Ok)]
    [InlineData(-5, 4, InvoiceMatchResult.QuantityDeviation)]
    public void A_credit_note_gives_back_at_most_what_was_billed(double quantity, double before, InvoiceMatchResult result) =>
        Assert.Equal(result, InvoiceMatchRules.Check(Facts((decimal)quantity, 0m, (decimal)before, price: 1m), 0m, 0m));

    [Fact]
    public void A_line_without_an_order_deviates_only_beside_one_with_an_order()
    {
        Assert.Equal(InvoiceMatchResult.NoOrder, InvoiceMatchRules.Check(null, 1m, 0m));
        Assert.False(InvoiceMatchRules.IsDeviation(InvoiceMatchResult.NoOrder, hasOrder: false));
        Assert.True(InvoiceMatchRules.IsDeviation(InvoiceMatchResult.NoOrder, hasOrder: true));
        Assert.False(InvoiceMatchRules.IsDeviation(InvoiceMatchResult.Ok, hasOrder: true));
        Assert.True(InvoiceMatchRules.IsDeviation(InvoiceMatchResult.PriceDeviation, hasOrder: false));
        Assert.True(InvoiceMatchRules.IsDeviation(InvoiceMatchResult.QuantityDeviation, hasOrder: false));
        Assert.True(InvoiceMatchRules.IsDeviation(InvoiceMatchResult.NotReceived, hasOrder: false));
    }
}
