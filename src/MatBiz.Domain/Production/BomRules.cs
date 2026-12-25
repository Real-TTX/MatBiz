using MatBiz.Domain.Stock;

namespace MatBiz.Domain.Production;

/// <summary>What is wrong with a bill of materials.</summary>
public enum BomProblem
{
    /// <summary>It has no component.</summary>
    Empty = 0,

    /// <summary>A quantity is not more than 0, or more than <see cref="BomRules.MaxQuantity"/>.</summary>
    Quantity = 1,

    /// <summary>A component stands there twice.</summary>
    Twice = 2,

    /// <summary>The article would be part of itself.</summary>
    Circle = 3,
}

/// <summary>A component of a bill.</summary>
/// <param name="ComponentId">The article.</param>
/// <param name="Quantity">How much one piece needs.</param>
public sealed record BomPart(Guid ComponentId, decimal Quantity);

/// <summary>
/// The arithmetic of the production (E-08, port of generation 2's <c>ProductionService</c>): whether a bill of materials is one, what an order needs, what a part of it takes,
/// what a piece cost.
/// </summary>
public static class BomRules
{
    /// <summary>The largest quantity of a component and of an order.</summary>
    public const decimal MaxQuantity = 1_000_000m;

    /// <summary>Whether a quantity can stand in a bill or an order: more than 0 as it is kept, at most <see cref="MaxQuantity"/>.</summary>
    public static bool IsQuantity(decimal quantity) => StockRules.Round(quantity) > 0m && quantity <= MaxQuantity;

    /// <summary>
    /// What is wrong with the bill of <paramref name="item"/>, the first of it with the component it is about; null when nothing is. <paramref name="bills"/> are the
    /// components of every other article that has a bill, so a circle is found through every level.
    /// </summary>
    public static (BomProblem Problem, Guid? Component)? Check(Guid item, IReadOnlyList<BomPart> parts, IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> bills)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(bills);
        if (parts.Count == 0)
        {
            return (BomProblem.Empty, null);
        }

        if (parts.FirstOrDefault(p => !IsQuantity(p.Quantity)) is { } wrong)
        {
            return (BomProblem.Quantity, wrong.ComponentId);
        }

        if (parts.GroupBy(p => p.ComponentId).FirstOrDefault(g => g.Skip(1).Any()) is { } twice)
        {
            return (BomProblem.Twice, twice.Key);
        }

        return parts.FirstOrDefault(p => Contains(p.ComponentId, item, bills)) is { } circle ? (BomProblem.Circle, circle.ComponentId) : null;
    }

    /// <summary>Whether <paramref name="wanted"/> is <paramref name="item"/> or stands somewhere in its tree.</summary>
    public static bool Contains(Guid item, Guid wanted, IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> bills)
    {
        ArgumentNullException.ThrowIfNull(bills);
        var seen = new HashSet<Guid>();
        var open = new Stack<Guid>([item]);
        while (open.TryPop(out var next))
        {
            if (next == wanted)
            {
                return true;
            }

            if (seen.Add(next) && bills.TryGetValue(next, out var parts))
            {
                foreach (var part in parts)
                {
                    open.Push(part);
                }
            }
        }

        return false;
    }

    /// <summary>What <paramref name="ordered"/> pieces need of a component; never nothing, for a thousandth is the least the stock knows.</summary>
    public static decimal Need(decimal perUnit, decimal ordered) => Math.Max(0.001m, StockRules.Round(perUnit * ordered));

    /// <summary>
    /// What a report of <paramref name="made"/> more pieces takes of a component. The last one takes all that is left. Any other takes the share of everything made so far
    /// less what was taken already: what is rounded in one part is made up for in the next. Never more than what is left, unless more is made than was ordered: then every
    /// piece takes as much as one that was ordered, except of a component whose quantity somebody set.
    /// </summary>
    /// <param name="actual">What the whole order really takes.</param>
    /// <param name="consumed">What was taken already.</param>
    /// <param name="ordered">The pieces of the order.</param>
    /// <param name="madeBefore">The pieces reported before.</param>
    /// <param name="made">The pieces reported now.</param>
    /// <param name="isFinal">Whether the order is done with it.</param>
    /// <param name="whole">Whether the component comes in whole pieces only (it has serial numbers): a part takes the next whole one.</param>
    /// <param name="isSet">Whether somebody set <paramref name="actual"/> by hand: the order takes that, however many pieces it makes.</param>
    public static decimal Share(decimal actual, decimal consumed, decimal ordered, decimal madeBefore, decimal made, bool isFinal, bool whole = false, bool isSet = false)
    {
        var left = Math.Max(0m, actual - consumed);
        var more = ordered > 0m && madeBefore + made > ordered && !isSet;
        if (ordered <= 0m || (isFinal && !more))
        {
            return left;
        }

        // multiplied first: a third of three is one
        var due = more ? actual * (madeBefore + made) / ordered : actual * Math.Min(1m, (madeBefore + made) / ordered);
        due = whole ? Math.Ceiling(StockRules.Round(due)) : StockRules.Round(due);
        return Math.Clamp(due - consumed, 0m, more ? Math.Max(left, due) : left);
    }

    /// <summary>
    /// What a piece cost: everything that was taken at its cost, over the pieces that were made. Null when the cost of something that was taken is not known: a sum
    /// that leaves something out would be wrong and look right.
    /// </summary>
    public static decimal? UnitCost(IEnumerable<(decimal Quantity, decimal? UnitCost)> consumed, decimal made)
    {
        ArgumentNullException.ThrowIfNull(consumed);
        if (made <= 0m)
        {
            return null;
        }

        var sum = 0m;
        foreach (var (quantity, cost) in consumed.Where(c => c.Quantity != 0m))
        {
            if (cost is not { } known)
            {
                return null;
            }

            sum += quantity * known;
        }

        return Rounding.Commercial(sum / made, StockRules.CostPlaces);
    }
}
