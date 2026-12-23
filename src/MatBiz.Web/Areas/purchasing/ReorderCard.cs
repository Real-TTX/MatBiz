using MatBiz.Contracts.Purchasing;

namespace MatBiz.Web.Areas.Purchasing;

/// <summary>What a proposal costs (<c>_ReorderSum</c>); <c>checks.js</c> lets it follow the ticks.</summary>
/// <param name="Totals">The net sum for each currency.</param>
/// <param name="Suppliers">How many suppliers get an order.</param>
public sealed record ReorderSum(IReadOnlyList<ReorderTotalDto> Totals, int Suppliers);

/// <summary>The card "Bestellvorschlag" on the page of the stock (<c>_ReorderCard</c>, W-03): the first items to order with a check each.</summary>
/// <param name="Proposal">What should be ordered.</param>
/// <param name="CanOrder">Whether the one who acts makes orders of it.</param>
public sealed record ReorderCard(ReorderProposalDto Proposal, bool CanOrder)
{
    /// <summary>How many items the card has; the page has all of them.</summary>
    public const int Most = 6;

    /// <summary>The items of the card: only those a supplier has.</summary>
    public IReadOnlyList<ReorderLineDto> Lines { get; } = [.. Proposal.Lines.Where(l => l.SupplierId is not null).Take(Most)];

    /// <summary>The items the card leaves out.</summary>
    public int More => Proposal.Lines.Count - Lines.Count;

    /// <summary>What the items of the card cost, net, for each currency.</summary>
    public IReadOnlyList<ReorderTotalDto> Totals => [.. Lines.GroupBy(l => l.Currency ?? string.Empty).Select(g => new ReorderTotalDto(g.Key, g.Sum(l => l.Amount ?? 0m)))];

    /// <summary>The suppliers of the items of the card.</summary>
    public int Suppliers => Lines.Select(l => l.SupplierId).Distinct().Count();
}
