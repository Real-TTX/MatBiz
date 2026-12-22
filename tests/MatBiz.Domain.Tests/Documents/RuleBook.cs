using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Documents;

/// <summary>A book that keeps its documents in memory and asks nothing but the rules, as the server's <c>DocumentService</c> does.</summary>
internal sealed class RuleBook : IChainBook
{
    private static readonly DateTime Moment = new(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc);
    private readonly List<Paper> _papers = [];

    public Task<WalkDocument> NoteAsync(IReadOnlyList<WalkPosition> positions, decimal? discountPercent, decimal? discountAmount) =>
        Task.FromResult(Add(ChainWalk.NoteType, null, [.. positions.Select(p => new Item(Guid.NewGuid(), null, p.Quantity, p))], discountPercent, discountAmount));

    public Task<IReadOnlyList<decimal>> OpenAsync(WalkDocument document, string type)
    {
        var ledger = Ledger(type);
        return Task.FromResult<IReadOnlyList<decimal>>([.. document.Lines.Select(l => ledger.Open(l.Id))]);
    }

    public Task<WalkDocument> SuccessorAsync(string type, IReadOnlyList<WalkDocument> sources, IReadOnlyDictionary<Guid, decimal>? quantities)
    {
        var from = sources.Select(s => Find(s.Id)).ToList();
        if (from.Count > 1 && from.Any(s => s.DiscountAmount is not null || s.DiscountPercent != from[0].DiscountPercent))
        {
            throw new InvalidOperationException("sources_differ");
        }

        var ledger = Ledger(type);
        var items = new List<Item>();
        foreach (var line in from.SelectMany(s => s.Items))
        {
            var quantity = quantities is null ? ledger.Open(line.Id) : quantities.GetValueOrDefault(line.Id);
            if (quantity != 0m)
            {
                Assert.True(Math.Abs(quantity) <= Math.Abs(ledger.Open(line.Id)), "quantity_exceeds_open");
                ledger.Take(line.Id, quantity);
                items.Add(new Item(Guid.NewGuid(), line.Id, quantity, line.Price));
            }
        }

        var discount = 0m;
        if (from[0].DiscountAmount is { } amount)
        {
            // every document made from it has all its lines from it: its discount counts as it stands
            var made = from[0].Items.SelectMany(l => ledger.Targets(l.Id)).Select(t => t.Document).ToHashSet();
            var granted = _papers.Where(p => made.Contains(p.CounterOf ?? p.Id)).Sum(p => p.DiscountAmount ?? 0m);
            var lines = from[0].Items.Select(l => new DiscountLine(
                l.Quantity, l.Price.Price, l.Price.DiscountPercent, ledger.Used(l.Id), items.Where(i => i.Before == l.Id).Sum(i => i.Quantity), ledger.Countered(l.Id)));
            discount = DiscountShare.OfSuccessor(amount, [.. lines], _papers.Where(p => p.CounterOf == from[0].Id).Sum(p => p.DiscountAmount ?? 0m), granted);
        }

        return Task.FromResult(Add(type, null, items, from[0].DiscountPercent, discount == 0m ? null : discount));
    }

    public Task<WalkDocument> CounterAsync(WalkDocument original, IReadOnlyDictionary<Guid, decimal>? quantities)
    {
        var paper = Find(original.Id);
        var after = Lines().ToLookup(l => l.Before);
        var open = Lines().Where(l => l.Document == paper.Id).ToDictionary(l => l.Id, l => DocumentLedger.CounterOpen(l, after[l.Id]));
        var items = paper.Items.Select(l => new Item(Guid.NewGuid(), l.Id, -(quantities is null ? open[l.Id] : quantities.GetValueOrDefault(l.Id)), l.Price)).Where(l => l.Quantity != 0m).ToList();
        decimal? discount = null;
        if (paper.DiscountAmount is { } amount)
        {
            var lines = paper.Items.Select(l =>
            {
                var now = -items.Where(i => i.Before == l.Id).Sum(i => i.Quantity);
                return new DiscountLine(l.Quantity, l.Price.Price, l.Price.DiscountPercent, l.Quantity - open[l.Id] + now, now);
            });
            discount = DiscountShare.OfCounter(amount, [.. lines], _papers.Where(p => p.CounterOf == paper.Id).Sum(p => p.DiscountAmount ?? 0m));
        }

        var counter = Add(paper.Type, paper.Id, items, paper.DiscountPercent, discount == 0m ? null : discount);
        paper.Cancelled = paper.Items.All(l => open[l.Id] == -items.Where(i => i.Before == l.Id).Sum(i => i.Quantity));
        return Task.FromResult(counter);
    }

    public Task WithdrawAsync(WalkDocument note)
    {
        Find(note.Id).Cancelled = true;
        return Task.CompletedTask;
    }

    private Paper Find(Guid id) => _papers.Single(p => p.Id == id);

    private DocumentLedger Ledger(string type) => new(Lines(), type);

    private IEnumerable<ChainLine> Lines() => _papers.SelectMany((p, order) => p.Items.Select(i => new ChainLine
    {
        Id = i.Id,
        Before = i.Before,
        Quantity = i.Quantity,
        Document = p.Id,
        TypeId = p.Type,
        Kind = p.CounterOf is null ? DocumentKind.Regular : DocumentKind.Correction,
        Phase = p.Cancelled ? DocumentPhase.Cancelled : DocumentPhase.Issued,
        IssuedAt = Moment,
        Order = order,
    }));

    private WalkDocument Add(string type, Guid? counterOf, List<Item> items, decimal? percent, decimal? amount)
    {
        var paper = new Paper(Guid.NewGuid(), type, counterOf, items, percent, amount);
        _papers.Add(paper);
        var totals = DocumentMath.Totals(
            items.Select(i => new DocumentAmount(Decision(i.Price.Reduced), DocumentMath.LineAmount(i.Quantity, i.Price.Price, i.Price.DiscountPercent))),
            PriceMode.Net,
            new DocumentDiscount(percent, amount));
        return new WalkDocument(paper.Id, type, [.. items.Select(i => new WalkLine(i.Id, i.Before, i.Quantity))], amount, totals.Net, totals.Tax);
    }

    private static readonly TaxDecision Standard = Decide(TaxRateClasses.Standard);
    private static readonly TaxDecision Lower = Decide(TaxRateClasses.Reduced);

    private static TaxDecision Decision(bool reduced) => reduced ? Lower : Standard;

    private static TaxDecision Decide(string rateClass) => TaxEngine.Decide(TaxProfiles.Germany, TaxCaseKeys.Taxable, rateClass, new DateOnly(2026, 12, 22)).Value!;

    private sealed record Item(Guid Id, Guid? Before, decimal Quantity, WalkPosition Price);

    private sealed record Paper(Guid Id, string Type, Guid? CounterOf, List<Item> Items, decimal? DiscountPercent, decimal? DiscountAmount)
    {
        public bool Cancelled { get; set; }
    }
}
