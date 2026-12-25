using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Used;

/// <summary>A line of an invoice under the margin scheme, whether its margin is known yet or not.</summary>
/// <param name="Id">The line.</param>
/// <param name="Quantity">What was sold.</param>
/// <param name="SalePrice">What the customer pays for the line, after every discount on the invoice.</param>
/// <param name="Sale">The sale as it was booked; null while nobody knows what the piece cost.</param>
public sealed record MarginFamilyLine(Guid Id, decimal Quantity, decimal SalePrice, MarginSale? Sale = null);

/// <summary>A credit note of an invoice or a booking of its cash discount.</summary>
/// <param name="Source">The credit note or the booking.</param>
/// <param name="At">When it happened: a credit note with its issue, a booking when it was written.</param>
public sealed record MarginFact(Guid Source, DateTime At)
{
    /// <summary>What a credit note changes at the quantities of the lines, below zero.</summary>
    public IReadOnlyDictionary<Guid, decimal> Quantities { get; init; } = new Dictionary<Guid, decimal>();

    /// <summary>The cash discount of a booking on the lines under the margin scheme together; below zero when it takes one back.</summary>
    public decimal Discount { get; init; }

    /// <summary>The booking this one takes back; null for none.</summary>
    public Guid? Reverses { get; init; }
}

/// <summary>What a source changed at a line.</summary>
/// <param name="Source">The invoice, the credit note or the booking.</param>
/// <param name="Line">The line of the invoice.</param>
/// <param name="Discount">The part of the cash discount the line has.</param>
/// <param name="Amounts">What it changed at the amounts.</param>
public sealed record MarginEntry(Guid Source, Guid Line, decimal Discount, MarginAmounts Amounts);

/// <summary>
/// An invoice under the margin scheme with everything that happened to it. Its credit notes and cash discounts are always gone through in the order in which they
/// happened, whenever they are booked, and over all its lines, also those whose margin is not known yet: so the same facts give the same entries, booked at once or
/// afterwards.
/// </summary>
public static class MarginFamily
{
    /// <summary>
    /// The entries that are still missing at the lines with a known sale. A cash discount is spread over the lines by the price of what was still sold when it was
    /// booked; taking one back takes from each line what it had been given. What <paramref name="booked"/> has of a source stays, only the rest is spread. With an
    /// entry for the sale of each known line in <paramref name="booked"/> the entries of a line then add up to <see cref="MarginScheme.State"/>.
    /// </summary>
    public static IReadOnlyList<MarginEntry> Missing(IReadOnlyList<MarginFamilyLine> lines, IReadOnlyCollection<MarginFact> facts, IReadOnlyCollection<MarginEntry> booked)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(booked);
        var had = booked.ToDictionary(e => (e.Source, e.Line), e => e.Discount);
        var sums = lines.ToDictionary(l => l.Id, l => booked.Where(e => e.Line == l.Id).Aggregate((Discount: 0m, Amounts: MarginAmounts.Zero), (sum, e) => (sum.Discount + e.Discount, sum.Amounts.Plus(e.Amounts))));
        var left = lines.Select(l => l.Quantity).ToArray();
        var discounted = new decimal[lines.Count];
        var given = new Dictionary<Guid, decimal[]>();
        var missing = new List<MarginEntry>();
        foreach (var fact in InOrder(facts))
        {
            var shares = Shares(lines, fact, left, discounted, given, had);
            given[fact.Source] = shares;
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                var quantity = fact.Quantities.GetValueOrDefault(line.Id);
                left[i] += quantity;
                discounted[i] += shares[i];
                if (line.Sale is not { } sale || had.ContainsKey((fact.Source, line.Id)) || (quantity == 0m && shares[i] == 0m))
                {
                    continue;
                }

                var (discount, before) = sums[line.Id];
                var now = MarginScheme.State(sale, before.Quantity + quantity, discount + shares[i]);
                missing.Add(new MarginEntry(fact.Source, line.Id, shares[i], now.Less(before)));
                sums[line.Id] = (discount + shares[i], now);
            }
        }

        return missing;
    }

    /// <summary>By time; at the same moment the credit notes first; a booking that takes another one back never before it.</summary>
    private static IEnumerable<MarginFact> InOrder(IReadOnlyCollection<MarginFact> facts)
    {
        var times = facts.ToDictionary(f => f.Source, f => f.At);
        return facts
            .OrderBy(f => f.Reverses is { } origin && times.TryGetValue(origin, out var at) && at > f.At ? at : f.At)
            .ThenBy(f => f.Reverses is not null ? 2 : f.Discount != 0m ? 1 : 0);
    }

    private static decimal[] Shares(
        IReadOnlyList<MarginFamilyLine> lines, MarginFact fact, decimal[] left, decimal[] discounted, Dictionary<Guid, decimal[]> given, Dictionary<(Guid Source, Guid Line), decimal> had)
    {
        if (fact.Discount == 0m)
        {
            return new decimal[lines.Count];
        }

        var weights = Weights(lines, fact, left, discounted);
        var shares = fact.Reverses is { } origin && given.TryGetValue(origin, out var before) && before.Sum() == -fact.Discount
            ? [.. before.Select(s => -s)]
            : Spread(fact.Discount, weights);

        // booked otherwise by now (a credit note became known later): that stays, the other lines share the rest
        var fixedShares = lines.Select(l => had.TryGetValue((fact.Source, l.Id), out var share) ? share : (decimal?)null).ToArray();
        if (Enumerable.Range(0, lines.Count).All(i => fixedShares[i] is not { } share || share == shares[i]))
        {
            return shares;
        }

        var rest = Spread(fact.Discount - fixedShares.Sum(s => s ?? 0m), [.. weights.Select((w, i) => fixedShares[i] is null ? w : 0m)]);
        return [.. fixedShares.Select((s, i) => s ?? rest[i])];
    }

    /// <summary>What a cash discount is spread by: the price of what is still sold, for taking back what is discounted, and without either the prices of the invoice.</summary>
    private static decimal[] Weights(IReadOnlyList<MarginFamilyLine> lines, MarginFact fact, decimal[] left, decimal[] discounted)
    {
        var weights = fact.Discount < 0m ? [.. discounted] : lines.Select((l, i) => l.Quantity == 0m ? 0m : left[i] / l.Quantity * l.SalePrice).ToArray();
        return weights.Sum() != 0m ? weights : [.. lines.Select(l => l.SalePrice)];
    }

    /// <summary>The parts of <paramref name="amount"/> by <paramref name="weights"/>; they add up to it, to the cent.</summary>
    private static decimal[] Spread(decimal amount, decimal[] weights)
    {
        var total = weights.Sum();
        var parts = new decimal[weights.Length];
        decimal passed = 0m, spread = 0m;
        for (var i = 0; i < weights.Length; i++)
        {
            passed += weights[i];
            var upTo = total == 0m ? 0m : TaxMath.Round(amount * passed / total);
            (parts[i], spread) = (upTo - spread, upTo);
        }

        return parts;
    }
}
