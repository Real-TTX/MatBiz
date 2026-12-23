using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Documents;

/// <summary>A book that keeps its documents in memory and asks nothing but the rules, as the server's <c>DocumentService</c> does.</summary>
internal sealed class RuleBook : IChainBook
{
    private static readonly DateTime Moment = new(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc);
    private readonly List<Paper> _papers = [];

    public Task<WalkDocument> NoteAsync(IReadOnlyList<WalkPosition> positions, decimal? discountPercent, decimal? discountAmount) =>
        Task.FromResult(Add(ChainWalk.NoteType, [.. positions.Select(p => new Item(Guid.NewGuid(), null, p.Quantity, p))], discountPercent, discountAmount));

    public Task<IReadOnlyList<decimal>> OpenAsync(WalkDocument document, string type)
    {
        var ledger = Ledger(type);
        return Task.FromResult<IReadOnlyList<decimal>>([.. document.Lines.Select(l => ledger.Open(l.Id))]);
    }

    public Task<WalkDocument> SuccessorAsync(string type, IReadOnlyList<WalkDocument> sources, IReadOnlyDictionary<Guid, decimal>? quantities) =>
        Task.FromResult(Successor(type, sources, quantities, DocumentPhase.Issued));

    public Task<WalkDocument> SuccessorDraftAsync(string type, WalkDocument source, IReadOnlyDictionary<Guid, decimal>? quantities) =>
        Task.FromResult(Successor(type, [source], quantities, DocumentPhase.Draft));

    public Task<(WalkDocument Draft, bool Wrong)> ByHandAsync(WalkDocument draft, IReadOnlyDictionary<Guid, decimal> quantities)
    {
        var paper = Find(draft.Id);
        for (var i = 0; i < paper.Items.Count; i++)
        {
            paper.Items[i] = paper.Items[i] with { Quantity = quantities.GetValueOrDefault(paper.Items[i].Id, paper.Items[i].Quantity) };
        }

        return Task.FromResult((Written(paper), IsWrong(paper)));
    }

    private WalkDocument Successor(string type, IReadOnlyList<WalkDocument> sources, IReadOnlyDictionary<Guid, decimal>? quantities, DocumentPhase phase)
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
            // every document made from it has all its lines from it: its discount counts as it stands, a draft of a counter document apart
            var counted = ledger.ForDiscount(from[0].Items.Select(l => l.Id).ToHashSet());
            var made = from[0].Items.SelectMany(l => counted.Targets(l.Id)).Select(t => t.Document).ToHashSet();
            var granted = _papers.Where(p => made.Contains(p.CounterOf ?? p.Id) && (p.CounterOf is null || p.Phase == DocumentPhase.Issued)).Sum(p => p.DiscountAmount ?? 0m);
            var lines = from[0].Items.Select(l => (Line: l, Now: items.Where(i => i.Before == l.Id).Sum(i => i.Quantity))).Select(x => new DiscountLine(
                x.Line.Quantity, x.Line.Price.Price, x.Line.Price.DiscountPercent, counted.Used(x.Line.Id) + x.Now, x.Now, counted.Countered(x.Line.Id), counted.CounterDrafted(x.Line.Id)));
            discount = DiscountShare.OfSuccessor(amount, [.. lines], CounterDiscounts(from[0].Id), granted);
        }

        return Add(type, items, from[0].DiscountPercent, discount == 0m ? null : discount, phase);
    }

    /// <summary>Whether a draft of a successor takes more than is open for it, or a line of it goes the other way.</summary>
    private bool IsWrong(Paper draft)
    {
        var ledger = new DocumentLedger(Lines(), draft.Type, draft.Id);
        var wrong = false;
        foreach (var item in draft.Items)
        {
            var open = ledger.Open(item.Before!.Value);
            wrong |= Math.Sign(item.Quantity) != Math.Sign(open) || Math.Abs(item.Quantity) > Math.Abs(open);
            ledger.Take(item.Before.Value, item.Quantity);
        }

        return wrong;
    }

    public async Task<WalkDocument> CounterAsync(WalkDocument original, IReadOnlyDictionary<Guid, decimal>? quantities) =>
        await IssueAsync(await CounterDraftAsync(original, quantities, null));

    public Task<WalkDocument> CounterDraftAsync(WalkDocument original, IReadOnlyDictionary<Guid, decimal>? quantities, IReadOnlyDictionary<Guid, decimal>? byHand)
    {
        var paper = Find(original.Id);
        var open = CounterOpen(paper, null, drafts: true);
        var items = new List<Item>();
        foreach (var line in paper.Items)
        {
            var quantity = quantities is null ? open[line.Id] : quantities.GetValueOrDefault(line.Id);
            if (quantity != 0m)
            {
                Assert.True(Math.Abs(quantity) <= Math.Abs(open[line.Id]), "quantity_exceeds_open");
                items.Add(new Item(Guid.NewGuid(), line.Id, -(byHand?.GetValueOrDefault(line.Id, quantity) ?? quantity), line.Price));
            }
        }

        var draft = new Paper(Guid.NewGuid(), paper.Type, paper.Id, items, paper.DiscountPercent) { Phase = DocumentPhase.Draft };
        draft.DiscountAmount = CounterDiscount(draft, paper);
        _papers.Add(draft);
        return Task.FromResult(Written(draft));
    }

    public Task<WalkDocument> IssueAsync(WalkDocument draft)
    {
        var counter = Find(draft.Id);
        if (counter.CounterOf is null)
        {
            Assert.False(IsWrong(counter), "quantity_exceeds_open");
            counter.Phase = DocumentPhase.Issued;
            return Task.FromResult(Written(counter));
        }

        var paper = Find(counter.CounterOf.Value);
        var open = CounterOpen(paper, counter.Id, drafts: true);
        Assert.True(paper.Phase == DocumentPhase.Issued, "source_cancelled");
        Assert.All(counter.Items, i => Assert.True(Math.Sign(-i.Quantity) == Math.Sign(open[i.Before!.Value]) && Math.Abs(i.Quantity) <= Math.Abs(open[i.Before.Value]), "quantity_exceeds_open"));
        counter.DiscountAmount = CounterDiscount(counter, paper);
        counter.Phase = DocumentPhase.Issued;
        if (CounterOpen(paper, null, drafts: false).Values.All(o => o == 0m))
        {
            paper.Phase = DocumentPhase.Cancelled;
        }

        return Task.FromResult(Written(counter));
    }

    public Task DeleteAsync(WalkDocument draft)
    {
        _papers.Remove(Find(draft.Id));
        return Task.CompletedTask;
    }

    public Task WithdrawAsync(WalkDocument note)
    {
        Find(note.Id).Phase = DocumentPhase.Cancelled;
        return Task.CompletedTask;
    }

    /// <summary>The share of the discount a counter document takes back: over the issued ones and itself, other drafts count for nothing.</summary>
    private decimal? CounterDiscount(Paper counter, Paper original)
    {
        if (original.DiscountAmount is not { } amount)
        {
            return null;
        }

        var open = CounterOpen(original, counter.Id, drafts: false);
        var lines = original.Items.Select(l =>
        {
            var now = -counter.Items.Where(i => i.Before == l.Id).Sum(i => i.Quantity);
            return new DiscountLine(l.Quantity, l.Price.Price, l.Price.DiscountPercent, l.Quantity - open[l.Id] + now, now);
        });
        var discount = DiscountShare.OfCounter(amount, [.. lines], CounterDiscounts(original.Id));
        return discount == 0m ? null : discount;
    }

    /// <summary>What the issued counter documents of a document took back of its discount.</summary>
    private decimal CounterDiscounts(Guid original) => _papers.Where(p => p.CounterOf == original && p.Phase == DocumentPhase.Issued).Sum(p => p.DiscountAmount ?? 0m);

    private Dictionary<Guid, decimal> CounterOpen(Paper original, Guid? counter, bool drafts)
    {
        var after = Lines().Where(l => drafts || l.Phase == DocumentPhase.Issued).ToLookup(l => l.Before);
        return Lines().Where(l => l.Document == original.Id).ToDictionary(l => l.Id, l => DocumentLedger.CounterOpen(l, after[l.Id], counter));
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
        Phase = p.Phase,
        IssuedAt = p.Phase == DocumentPhase.Draft ? null : Moment,
        Order = order,
    }));

    private WalkDocument Add(string type, List<Item> items, decimal? percent, decimal? amount, DocumentPhase phase = DocumentPhase.Issued)
    {
        var paper = new Paper(Guid.NewGuid(), type, null, items, percent) { DiscountAmount = amount, Phase = phase };
        _papers.Add(paper);
        return Written(paper);
    }

    private static WalkDocument Written(Paper paper)
    {
        var totals = DocumentMath.Totals(
            paper.Items.Select(i => new DocumentAmount(Decision(i.Price.Reduced), DocumentMath.LineAmount(i.Quantity, i.Price.Price, i.Price.DiscountPercent))),
            PriceMode.Net,
            new DocumentDiscount(paper.DiscountPercent, paper.DiscountAmount));
        return new WalkDocument(paper.Id, paper.Type, [.. paper.Items.Select(i => new WalkLine(i.Id, i.Before, i.Quantity))], paper.DiscountAmount, totals.Net, totals.Tax);
    }

    private static readonly TaxDecision Standard = Decide(TaxRateClasses.Standard);
    private static readonly TaxDecision Lower = Decide(TaxRateClasses.Reduced);

    private static TaxDecision Decision(bool reduced) => reduced ? Lower : Standard;

    private static TaxDecision Decide(string rateClass) => TaxEngine.Decide(TaxProfiles.Germany, TaxCaseKeys.Taxable, rateClass, new DateOnly(2026, 12, 22)).Value!;

    private sealed record Item(Guid Id, Guid? Before, decimal Quantity, WalkPosition Price);

    private sealed record Paper(Guid Id, string Type, Guid? CounterOf, List<Item> Items, decimal? DiscountPercent)
    {
        public decimal? DiscountAmount { get; set; }

        public DocumentPhase Phase { get; set; } = DocumentPhase.Issued;
    }
}
