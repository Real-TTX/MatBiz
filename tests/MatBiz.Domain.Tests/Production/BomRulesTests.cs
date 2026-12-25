using MatBiz.Domain.Production;

namespace MatBiz.Domain.Tests.Production;

/// <summary>The arithmetic of the production (E-08).</summary>
public sealed class BomRulesTests
{
    private static readonly Guid Bench = Id(1), Leg = Id(2), Screw = Id(3), Steel = Id(4);

    private static readonly IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> NoBills = new Dictionary<Guid, IReadOnlyList<Guid>>();

    private static Guid Id(int n) => new(n, 0, 0, new byte[8]);

    [Fact]
    public void A_bill_needs_components_with_a_quantity_each_once()
    {
        Assert.Null(BomRules.Check(Bench, [new BomPart(Leg, 4m), new BomPart(Screw, 0.001m)], NoBills));
        Assert.Equal((BomProblem.Empty, null), BomRules.Check(Bench, [], NoBills));
        Assert.Equal((BomProblem.Quantity, Screw), BomRules.Check(Bench, [new BomPart(Leg, 4m), new BomPart(Screw, 0m)], NoBills));
        Assert.Equal((BomProblem.Quantity, Leg), BomRules.Check(Bench, [new BomPart(Leg, 0.0004m)], NoBills));
        Assert.Equal((BomProblem.Quantity, Leg), BomRules.Check(Bench, [new BomPart(Leg, BomRules.MaxQuantity + 1m)], NoBills));
        Assert.Equal((BomProblem.Twice, Leg), BomRules.Check(Bench, [new BomPart(Leg, 1m), new BomPart(Leg, 2m)], NoBills));
    }

    [Fact]
    public void An_article_is_never_part_of_itself_through_any_level()
    {
        var bills = new Dictionary<Guid, IReadOnlyList<Guid>> { [Bench] = [Leg], [Leg] = [Screw], [Screw] = [Steel] };
        Assert.Equal((BomProblem.Circle, Bench), BomRules.Check(Bench, [new BomPart(Bench, 1m)], NoBills));
        Assert.Equal((BomProblem.Circle, Bench), BomRules.Check(Steel, [new BomPart(Bench, 1m)], bills));
        Assert.Equal((BomProblem.Circle, Leg), BomRules.Check(Steel, [new BomPart(Id(9), 1m), new BomPart(Leg, 1m)], bills));
        Assert.Null(BomRules.Check(Bench, [new BomPart(Leg, 4m), new BomPart(Steel, 1m)], bills));

        // a circle that is stored already does not keep the search running
        Assert.False(BomRules.Contains(Bench, Steel, new Dictionary<Guid, IReadOnlyList<Guid>> { [Bench] = [Leg], [Leg] = [Bench] }));
    }

    [Theory]
    [InlineData("4", "3", "12")]
    [InlineData("0.333", "3", "0.999")]
    [InlineData("0.001", "0.1", "0.001")]
    public void An_order_needs_its_quantity_of_every_component(string perUnit, string ordered, string need) => Assert.Equal(D(need), BomRules.Need(D(perUnit), D(ordered)));

    [Fact]
    public void Parts_of_an_order_take_together_what_the_order_takes()
    {
        // 10 screws for 3 pieces, one by one: 3.333 + 3.334 + the rest
        var taken = new List<decimal>();
        for (var made = 0; made < 3; made++)
        {
            taken.Add(BomRules.Share(10m, taken.Sum(), 3m, made, 1m, isFinal: made == 2));
        }

        Assert.Equal([3.333m, 3.334m, 3.333m], taken);

        // whole pieces only: the next whole one, never more than there is
        Assert.Equal(4m, BomRules.Share(10m, 0m, 3m, 0m, 1m, isFinal: false, whole: true));
        Assert.Equal(3m, BomRules.Share(10m, 4m, 3m, 1m, 1m, isFinal: false, whole: true));
        Assert.Equal(3m, BomRules.Share(10m, 7m, 3m, 2m, 1m, isFinal: true, whole: true));

        // the actual quantity was made less in between: nothing comes back by itself
        Assert.Equal(0m, BomRules.Share(4m, 4m, 3m, 1m, 1m, isFinal: false));
        Assert.Equal(0m, BomRules.Share(3m, 4m, 3m, 1m, 1m, isFinal: true));
    }

    [Fact]
    public void More_pieces_than_ordered_take_as_much_each_unless_somebody_set_the_quantity()
    {
        Assert.Equal(12m, BomRules.Share(8m, 0m, 2m, 0m, 3m, isFinal: true));
        Assert.Equal(8m, BomRules.Share(8m, 4m, 2m, 1m, 2m, isFinal: true));
        Assert.Equal(3.333m, BomRules.Share(10m, 10m, 3m, 3m, 1m, isFinal: true));

        // whole pieces: 1.5 for each, 5 for three
        Assert.Equal(5m, BomRules.Share(3m, 0m, 2m, 0m, 3m, isFinal: true, whole: true));
        Assert.Equal(9m, BomRules.Share(9m, 0m, 2m, 0m, 3m, isFinal: true, isSet: true));
        Assert.Equal(8m, BomRules.Share(8m, 0m, 2m, 0m, 2m, isFinal: true));

        // more was taken by hand before than three pieces need: nothing comes back by itself
        Assert.Equal(0m, BomRules.Share(8m, 20m, 2m, 1m, 2m, isFinal: true));
    }

    [Fact]
    public void A_piece_costs_what_its_components_cost_or_nobody_knows()
    {
        Assert.Equal(17.5m, BomRules.UnitCost([(8m, 4m), (1m, 3m)], 2m));
        Assert.Equal(0.333333m, BomRules.UnitCost([(1m, 1m)], 3m));
        Assert.Null(BomRules.UnitCost([(8m, 4m), (1m, null)], 2m));
        Assert.Equal(16m, BomRules.UnitCost([(8m, 4m), (0m, null)], 2m));
        Assert.Null(BomRules.UnitCost([(8m, 4m)], 0m));
    }

    private static decimal D(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
