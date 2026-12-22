using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Documents;

/// <summary>Counter documents, successors, open quantities and the chain of a document.</summary>
internal sealed partial class DocumentService
{
    // ------------------------------------------------------------------------------------------------------------- counter documents

    public async Task<DocumentDto> CreateCounterAsync(Guid appId, CounterInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var original = await LoadAsync(appId, tracking: false, ct) ?? throw NotFound();
        var originalType = Read(original.TypeId);
        Actor.Demand(originalType.IssuePermission);
        if (original.Phase != DocumentPhase.Issued || original.Kind != DocumentKind.Regular)
        {
            throw new BizException("counter_not_allowed", "doc.Error.CounterNotAllowed");
        }

        var type = Write(originalType.CounterTypeId ?? originalType.Id);
        await RequireFreeIdAsync(input.Id, ct);
        var items = original.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToDictionary(l => l.AppId);
        var open = new Dictionary<Guid, decimal>();
        foreach (var line in items.Values)
        {
            open[line.AppId] = await CounterOpenAsync(line.AppId, null, ct);
        }

        Dictionary<Guid, decimal> quantities;
        var partial = input.Lines is { Count: > 0 };
        if (partial)
        {
            quantities = [];
            foreach (var wanted in input.Lines!)
            {
                if (!items.TryGetValue(wanted.LineId, out var line) || quantities.ContainsKey(wanted.LineId) || Signed(wanted.Quantity, line.Quantity) is not { } quantity)
                {
                    throw new BizException("invalid", "doc.Error.CounterLine") { Field = "Lines" };
                }

                if (Exceeds(quantity, open[wanted.LineId]))
                {
                    throw new BizException(Codes.QuantityExceedsOpen, "doc.Problem.quantity_exceeds_open", Format(open[wanted.LineId])) { Field = "Lines" };
                }

                quantities[wanted.LineId] = quantity;
            }
        }
        else
        {
            quantities = open.Where(o => o.Value != 0m).ToDictionary(o => o.Key, o => o.Value);
            if (quantities.Count == 0)
            {
                throw new BizException(Codes.QuantityExceedsOpen, "doc.Problem.quantity_exceeds_open", Format(0m)) { Field = "Lines" };
            }
        }

        var counter = await NewAsync(type, input.Id, ct);
        CopyHead(original, counter, type);
        counter.Kind = partial ? DocumentKind.Correction : DocumentKind.Cancellation;
        counter.CounterOfAppId = original.AppId;
        counter.SupplyDate = original.SupplyDate ?? original.DocumentDate;
        counter.SupplyDateTo = original.SupplyDateTo;
        counter.DiscountPercent = original.DiscountPercent;
        counter.DiscountLabel = original.DiscountLabel;
        counter.Reference = original.Number;
        counter.Fields = KeepFields(original.Fields, type.Fields);
        counter.DueDate = DocumentMath.DueDate(counter.DocumentDate, counter.PaymentTermDays);

        var position = 0;
        foreach (var line in original.Lines.OrderBy(l => l.Position))
        {
            if (line.Kind == DocumentLineKind.Text)
            {
                if (!partial)
                {
                    counter.Lines.Add(CopyLine(line, counter, ++position, 0m, type));
                }

                continue;
            }

            if (quantities.TryGetValue(line.AppId, out var quantity))
            {
                counter.Lines.Add(CopyLine(line, counter, ++position, -quantity, type));
            }
        }

        db.Add(counter);
        return await SaveWithLinksAsync(counter, type, [original.Id], DocumentLinkKind.Counter, ct);
    }

    // ------------------------------------------------------------------------------------------------------------- successors

    public async Task<DocumentDto> CreateSuccessorAsync(SuccessorInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var type = Write(input.TypeId);
        await RequireFreeIdAsync(input.Id, ct);
        if (input.Sources is not { Count: > 0 })
        {
            throw new BizException("required", "doc.Error.SourcesMissing") { Field = nameof(SuccessorInput.Sources) };
        }

        var sources = new List<Document>();
        foreach (var id in input.Sources.Distinct())
        {
            var source = await LoadAsync(id, tracking: false, ct) ?? throw NotFound();
            Read(source.TypeId);
            if (!type.Predecessors.Contains(source.TypeId, StringComparer.Ordinal))
            {
                throw new BizException("predecessor_not_allowed", "doc.Error.PredecessorNotAllowed") { Field = nameof(SuccessorInput.Sources) };
            }

            if (source.Phase != DocumentPhase.Issued || source.Kind != DocumentKind.Regular)
            {
                throw new BizException("source_not_issued", "doc.Error.SourceNotIssued") { Field = nameof(SuccessorInput.Sources) };
            }

            sources.Add(source);
        }

        var first = sources[0];
        if (sources.Any(s => !SameBuyer(s, first) || s.PriceMode != first.PriceMode || s.TaxCase != first.TaxCase || s.Currency != first.Currency))
        {
            throw new BizException("sources_differ", "doc.Error.SourcesDiffer") { Field = nameof(SuccessorInput.Sources) };
        }

        if (sources.Any(s => s.DiscountPercent != first.DiscountPercent))
        {
            throw new BizException("sources_differ", "doc.Error.SourcesDifferDiscount") { Field = nameof(SuccessorInput.Sources) };
        }

        // what one line takes is gone for the next one, also when both go back to the same line of an earlier document
        var lines = sources.SelectMany(s => s.Lines.OrderBy(l => l.Position)).ToList();
        var items = lines.Where(l => l.Kind == DocumentLineKind.Item).ToDictionary(l => l.AppId);
        var ledger = new Ledger(this, type.Id, null);
        var wanted = new Dictionary<Guid, decimal>();
        if (input.Lines is { Count: > 0 })
        {
            foreach (var line in input.Lines)
            {
                if (!items.TryGetValue(line.LineId, out var item) || wanted.ContainsKey(line.LineId) || Signed(line.Quantity, item.Quantity) is not { } quantity)
                {
                    throw new BizException("invalid", "doc.Error.SuccessorLine") { Field = nameof(SuccessorInput.Lines) };
                }

                var open = await ledger.OpenAsync(line.LineId, ct);
                if (Exceeds(quantity, open))
                {
                    throw new BizException(Codes.QuantityExceedsOpen, "doc.Problem.quantity_exceeds_open", Format(open)) { Field = nameof(SuccessorInput.Lines) };
                }

                wanted[line.LineId] = quantity;
                await ledger.TakeAsync(line.LineId, quantity, ct);
            }
        }
        else
        {
            foreach (var id in lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.AppId))
            {
                var open = await ledger.OpenAsync(id, ct);
                if (open != 0m)
                {
                    wanted[id] = open;
                    await ledger.TakeAsync(id, open, ct);
                }
            }
        }

        if (wanted.Count == 0)
        {
            throw new BizException(Codes.QuantityExceedsOpen, "doc.Problem.quantity_exceeds_open", Format(0m)) { Field = nameof(SuccessorInput.Lines) };
        }

        var successor = await NewAsync(type, input.Id, ct);
        CopyHead(first, successor, type);

        // sources with different Leitweg-IDs give none (a source without one counts as its contact's): the rule of the e-invoice asks for it (V-08)
        if (sources.Select(s => s.BuyerReference ?? Clean(Read<DocumentPartyDto>(s.Contact)?.BuyerReference)).Distinct(StringComparer.Ordinal).Count() > 1)
        {
            successor.BuyerReference = null;
        }

        successor.DiscountPercent = first.DiscountPercent;
        successor.DiscountAmount = await DiscountOfAsync(sources, wanted, ledger, ct);
        successor.DiscountLabel = successor.DiscountPercent is null && successor.DiscountAmount is null ? null : sources.Select(s => s.DiscountLabel).FirstOrDefault(l => l is not null);

        // the rate follows the date of supply; the date of an order or a quote is none, so only a date the sources have
        var lastSupply = sources.Max(s => s.SupplyDateTo ?? s.SupplyDate);
        successor.SupplyDate = sources.Min(s => s.SupplyDate);
        successor.SupplyDateTo = lastSupply == successor.SupplyDate ? null : lastSupply;
        if (sources.Count > 1 && successor.SupplyDate is { } supply && await RatesDifferAsync(items.Values.Where(l => wanted.ContainsKey(l.AppId)), supply, Read<DocumentPartyDto>(first.Contact)?.Country, ct))
        {
            throw new BizException("sources_differ", "doc.Error.SourcesDiffer") { Field = nameof(SuccessorInput.Sources) };
        }

        successor.Reference = first.Reference;
        successor.DueDate = DocumentMath.DueDate(successor.DocumentDate, successor.PaymentTermDays);
        successor.Fields = KeepFields(first.Fields, type.Fields);

        var position = 0;
        foreach (var line in lines)
        {
            if (line.Kind == DocumentLineKind.Text)
            {
                successor.Lines.Add(CopyLine(line, successor, ++position, 0m, type));
            }
            else if (wanted.TryGetValue(line.AppId, out var quantity))
            {
                successor.Lines.Add(CopyLine(line, successor, ++position, quantity, type));
            }
        }

        db.Add(successor);
        return await SaveWithLinksAsync(successor, type, [.. sources.Select(s => s.Id)], DocumentLinkKind.Successor, ct);
    }

    /// <summary>Whether two documents go to the same buyer: the same contact, or without one the same name and billing address.</summary>
    private static bool SameBuyer(Document a, Document b) =>
        a.ContactAppId == b.ContactAppId
        && (a.ContactAppId is not null || (a.ContactName == b.ContactName && Read<DocumentAddressDto>(a.BillingAddress) == Read<DocumentAddressDto>(b.BillingAddress)));

    /// <summary>
    /// Whether one of <paramref name="lines"/> gets another rate than it has when all of them are supplied on <paramref name="supply"/>: one
    /// document has one date of supply, so lines from both sides of a change of a rate do not fit into it.
    /// </summary>
    private async Task<bool> RatesDifferAsync(IEnumerable<DocumentLine> lines, DateOnly supply, string? country, CancellationToken ct)
    {
        var profile = await taxes.ForCompanyAsync(ct);
        return lines.Any(l => TaxEngine.Decide(profile, l.TaxCase, l.RateClass, supply, country).Value is { } decision && decision.Percent != l.TaxPercent);
    }

    /// <summary>
    /// The amount discount a successor takes along: the shares of its sources (<see cref="DiscountShareAsync"/>). A discount is spread over the
    /// rates of the whole document, so sources whose discounts would then change the tax are refused (<c>sources_differ</c>).
    /// </summary>
    private async Task<decimal?> DiscountOfAsync(IReadOnlyList<Document> sources, Dictionary<Guid, decimal> wanted, Ledger ledger, CancellationToken ct)
    {
        if (sources.All(s => s.DiscountAmount is null))
        {
            return null;
        }

        var parts = new List<(List<DocumentAmount> Amounts, decimal Discount)>();
        foreach (var source in sources)
        {
            var amounts = source.Lines.Where(l => wanted.ContainsKey(l.AppId) && l.Decision is not null)
                .Select(l => new DocumentAmount(l.Decision!, DocumentMath.LineAmount(wanted[l.AppId], l.UnitPrice, l.DiscountPercent))).ToList();
            parts.Add((amounts, await DiscountShareAsync(source, sources, wanted, ledger, ct)));
        }

        var discount = parts.Sum(p => p.Discount);
        if (parts.Count > 1)
        {
            var mode = sources[0].PriceMode;
            var alone = parts.SelectMany(p => TotalsOf(p.Amounts, mode, null, p.Discount, null).TaxLines).ToLookup(t => (t.CaseKey, t.Percent), t => t.Net);
            var together = TotalsOf(parts.SelectMany(p => p.Amounts), mode, null, discount, null).TaxLines;
            if (together.Any(t => Math.Abs(t.Net - alone[(t.CaseKey, t.Percent)].Sum()) > 0.01m * parts.Count))
            {
                throw new BizException("sources_differ", "doc.Error.SourcesDifferDiscount") { Field = nameof(SuccessorInput.Sources) };
            }
        }

        return discount == 0m ? null : discount;
    }

    /// <summary>
    /// The share of the amount discount of <paramref name="source"/> for the quantities a successor takes: by their value in the value of all
    /// lines, and what is left of the discount for the successor that takes the last open quantity. So the parts add up to the discount. What
    /// counter documents took back and what the successor takes from other <paramref name="sources"/> made from this one has its share there.
    /// </summary>
    private async Task<decimal> DiscountShareAsync(Document source, IReadOnlyList<Document> sources, Dictionary<Guid, decimal> wanted, Ledger ledger, CancellationToken ct)
    {
        var items = source.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToDictionary(l => l.AppId);
        if (source.DiscountAmount is not { } discount || !items.Keys.Any(wanted.ContainsKey))
        {
            return 0m;
        }

        var total = items.Values.Sum(l => l.Amount);
        var last = true;
        var taken = new Dictionary<Guid, decimal>();
        foreach (var line in items.Values)
        {
            last &= await ledger.RestAsync(line.AppId, ct) == 0m;
            foreach (var (document, quantity) in await ledger.TargetsAsync(line.AppId, ct))
            {
                taken[document] = taken.GetValueOrDefault(document) + ValueOf(quantity, line);
            }
        }

        // an order made from this note, both in one bill: the pieces of the order bring their share of the discount with them
        var elsewhere = 0m;
        foreach (var other in sources.Where(s => s.Id != source.Id))
        {
            var value = 0m;
            foreach (var line in other.Lines.Where(l => wanted.ContainsKey(l.AppId)))
            {
                var through = (await ledger.PathAsync(line.AppId, ct)).Select(e => items.GetValueOrDefault(e.LineId)).FirstOrDefault(l => l is not null);
                value += through is null ? 0m : ValueOf(wanted[line.AppId], through);
            }

            elsewhere += Share(discount, value, total);
        }

        // the documents made before: the discount that stands on them, or their share by value when they have other sources too
        var ids = taken.Keys.ToList();
        var before = await db.Set<Document>().AsNoTracking().Where(d => ids.Contains(d.AppId))
            .Select(d => new
            {
                d.AppId,
                d.DiscountAmount,
                Countered = db.Set<Document>().Where(c => c.CounterOfAppId == d.AppId && c.Phase == DocumentPhase.Issued).Sum(c => c.DiscountAmount),
                Alone = db.Set<DocumentLink>().Where(l => l.ToDocumentId == d.Id && l.Kind == DocumentLinkKind.Successor).All(l => l.FromDocumentId == source.Id),
            })
            .ToListAsync(ct);
        var countered = await db.Set<Document>().AsNoTracking().Where(c => c.CounterOfAppId == source.AppId && c.Phase != DocumentPhase.Cancelled).SumAsync(c => c.DiscountAmount ?? 0m, ct);
        var rest = discount + countered - elsewhere - before.Sum(d => d.Alone ? (d.DiscountAmount ?? 0m) + (d.Countered ?? 0m) : Share(discount, taken[d.AppId], total));
        var share = last ? rest : Share(discount, items.Values.Where(l => wanted.ContainsKey(l.AppId)).Sum(l => ValueOf(wanted[l.AppId], l)), total);

        // never more than is left, never more than the whole, never the other way round
        return Math.Sign(discount) * Math.Clamp(Math.Sign(discount) * share, 0m, Math.Clamp(Math.Sign(discount) * rest, 0m, Math.Abs(discount)));

        static decimal ValueOf(decimal quantity, DocumentLine line) => DocumentMath.LineAmount(quantity, line.UnitPrice, line.DiscountPercent);
    }

    /// <summary>The share of a discount for lines worth <paramref name="value"/> of <paramref name="total"/>, as the discount is spread over the lines.</summary>
    private static decimal Share(decimal discount, decimal value, decimal total)
    {
        try
        {
            return total == 0m ? 0m : Domain.Rounding.Commercial(discount * (value / total), 2);
        }
        catch (OverflowException)
        {
            throw new BizException("invalid", "doc.Error.AmountTooLarge") { Field = nameof(DocumentInput.Lines) };
        }
    }

    // ------------------------------------------------------------------------------------------------------------- chain and open quantities

    public async Task<DocumentChainDto> ChainAsync(Guid appId, CancellationToken ct = default)
    {
        var document = await db.Set<Document>().AsNoTracking().FirstOrDefaultAsync(d => d.AppId == appId, ct) ?? throw NotFound();
        Read(document.TypeId);
        var counters = await db.Set<DocumentLink>().AsNoTracking()
            .Where(l => l.FromDocumentId == document.Id && l.Kind == DocumentLinkKind.Counter).Select(l => l.ToDocumentId).ToListAsync(ct);
        var predecessors = await WalkAsync(document.Id, back: true, ct);
        var successors = await WalkAsync(document.Id, back: false, ct);
        var ids = predecessors.Concat(successors).Concat(counters).Distinct().ToList();

        // number and total of a document only for someone who may open it
        var readable = types.On(Actor.CompanyId).Where(t => Actor.Has(t.Definition.ReadPermission)).Select(t => t.Definition.Id).ToList();
        var items = await db.Set<Document>().AsNoTracking()
            .Where(d => ids.Contains(d.Id) && readable.Contains(d.TypeId))
            .Select(d => new { d.Id, Item = new DocumentChainItem(d.AppId, d.TypeId, d.Kind, d.Number, d.State, d.Phase, d.DocumentDate, d.GrossTotal) })
            .ToDictionaryAsync(x => x.Id, x => x.Item, ct);
        return new DocumentChainDto(Pick(predecessors), Pick(successors), Pick(counters));

        List<DocumentChainItem> Pick(List<long> list) => [.. list.Where(items.ContainsKey).Select(id => items[id])];
    }

    public async Task<bool> HasSuccessorsAsync(Guid appId, CancellationToken ct = default)
    {
        var document = await db.Set<Document>().AsNoTracking().FirstOrDefaultAsync(d => d.AppId == appId, ct) ?? throw NotFound();
        Read(document.TypeId);
        var successors = await WalkAsync(document.Id, back: false, ct);
        return await db.Set<Document>().AsNoTracking().AnyAsync(d => successors.Contains(d.Id) && d.Phase == DocumentPhase.Issued, ct);
    }

    public async Task<IReadOnlyList<DocumentOpenQuantity>> OpenQuantitiesAsync(Guid appId, string targetTypeId, CancellationToken ct = default)
    {
        var document = await LoadAsync(appId, tracking: false, ct) ?? throw NotFound();
        Read(document.TypeId);
        var target = types.Find(targetTypeId) is null
            ? throw new BizException("not_found", "doc.Error.TypeUnknown", targetTypeId ?? string.Empty) { Field = "target" }
            : Read(targetTypeId);
        var ledger = new Ledger(this, target.Id, null);
        var result = new List<DocumentOpenQuantity>();
        foreach (var line in document.Lines.Where(l => l.Kind == DocumentLineKind.Item).OrderBy(l => l.Position))
        {
            var entry = await ledger.EntryAsync(line.AppId, ct);
            result.Add(new DocumentOpenQuantity(line.AppId, line.Name, line.Quantity, entry?.Taken ?? 0m, entry?.Drafted ?? 0m, await ledger.OpenAsync(line.AppId, ct)));
        }

        return result;
    }

    /// <summary>
    /// What is left of lines for documents of one type, while one document takes from them: what it takes is gone from the line and from every
    /// line before it, so two lines of one document never take the same quantity (10 pieces reach a bill once, through one order or two).
    /// </summary>
    private sealed class Ledger(DocumentService documents, string targetTypeId, Guid? exclude)
    {
        private readonly Dictionary<Guid, LedgerEntry?> _entries = [];

        /// <summary>The line in the ledger; null when it does not exist.</summary>
        public async Task<LedgerEntry?> EntryAsync(Guid lineId, CancellationToken ct)
        {
            if (!_entries.TryGetValue(lineId, out var entry))
            {
                _entries[lineId] = entry = await documents.EntryAsync(lineId, targetTypeId, exclude, ct);
            }

            return entry;
        }

        /// <summary>
        /// What may still be taken of a line, with the sign of its quantity (a deduction of -1 has -1 open): its rest, and never more than the
        /// lines before it have left. A cancelled document has nothing open. What a correction or a cancellation took back is gone from the
        /// lines after it only as far as they were not made already: what was delivered is billed, also when the order behind the delivery is
        /// cancelled later, but no piece twice (<see cref="LedgerEntry.Standing"/>).
        /// </summary>
        public async Task<decimal> OpenAsync(Guid lineId, CancellationToken ct)
        {
            var path = await PathAsync(lineId, ct);
            if (path.Count == 0 || path[0].Cancelled)
            {
                return 0m;
            }

            var sign = Math.Sign(path[0].Quantity);
            return sign * path.Skip(1).Select(e => Math.Max(0m, sign * (e.Standing - e.Used))).Append(Math.Abs(await RestAsync(lineId, ct))).Min();
        }

        /// <summary>What is left of the line itself, less its counter documents, whatever the lines before it have.</summary>
        public async Task<decimal> RestAsync(Guid lineId, CancellationToken ct) =>
            await EntryAsync(lineId, ct) is { } entry ? Left(entry.Quantity, entry.Quantity + entry.Countered - entry.Used) : 0m;

        /// <summary>The documents that took from the line (drafts and issued, less their counter documents) and how much.</summary>
        public async Task<IReadOnlyList<(Guid Document, decimal Quantity)>> TargetsAsync(Guid lineId, CancellationToken ct) =>
            (await EntryAsync(lineId, ct))?.Targets ?? [];

        /// <summary>Takes <paramref name="quantity"/> off the line and every line before it.</summary>
        public async Task TakeAsync(Guid lineId, decimal quantity, CancellationToken ct)
        {
            foreach (var entry in await PathAsync(lineId, ct))
            {
                entry.Used += quantity;
            }
        }

        /// <summary>The line and the lines before it, back to the first document.</summary>
        public async Task<List<LedgerEntry>> PathAsync(Guid lineId, CancellationToken ct)
        {
            var path = new List<LedgerEntry>();
            Guid? current = lineId;
            for (var depth = 0; current is { } id && depth < 32 && await EntryAsync(id, ct) is { } entry; depth++)
            {
                path.Add(entry);
                current = entry.Before;
            }

            return path;
        }
    }

    /// <summary>A line in the ledger: what documents of the type took from it (issued, less their counter documents, and drafted) and what is left.</summary>
    private sealed class LedgerEntry
    {
        public required Guid LineId { get; init; }

        public required decimal Quantity { get; init; }

        /// <summary>The line it was made from.</summary>
        public Guid? Before { get; init; }

        /// <summary>Whether its document is cancelled.</summary>
        public bool Cancelled { get; init; }

        public decimal Taken { get; init; }

        public decimal Drafted { get; init; }

        /// <summary>What counter documents of its own document take back (drafts too): with the other sign.</summary>
        public decimal Countered { get; init; }

        /// <summary>
        /// What the lines after it may take in all: the quantity less its counter documents, or what issued documents of other types took
        /// before the correction, when that is more (note 10, order 4, 6 or all 10 of the note taken back: the 4 of the order still stand).
        /// </summary>
        public required decimal Standing { get; init; }

        public required IReadOnlyList<(Guid Document, decimal Quantity)> Targets { get; init; }

        /// <summary>What is taken, drafted, and taken by the document at hand.</summary>
        public decimal Used { get; set; }
    }

    /// <summary>
    /// Reads a line for the ledger: the quantities on documents of <paramref name="targetTypeId"/> whose lines go back to it, directly or
    /// through documents of other types; <paramref name="exclude"/> is the document at hand.
    /// </summary>
    private async Task<LedgerEntry?> EntryAsync(Guid lineId, string targetTypeId, Guid? exclude, CancellationToken ct)
    {
        var line = await db.Set<DocumentLine>().AsNoTracking()
            .Where(l => l.AppId == lineId)
            .Select(l => new { l.Quantity, l.SourceLineAppId, l.Document!.Phase })
            .FirstOrDefaultAsync(ct);
        if (line is null)
        {
            return null;
        }

        // every line that goes back to it, level by level; after a document of the type only its counter documents matter
        var nodes = new List<Node>();
        var ends = new HashSet<Guid>();
        var frontier = new List<Guid?> { lineId };
        for (var depth = 0; frontier.Count > 0 && depth < 32; depth++)
        {
            var children = (await Children(frontier, ct)).Where(c => c.Kind != DocumentKind.Regular || (c.DocumentAppId != exclude && !ends.Contains(c.Parent))).ToList();
            nodes.AddRange(children);
            var next = children.Where(c => c.Kind == DocumentKind.Regular).ToList();
            ends.UnionWith(next.Where(c => c.TypeId == targetTypeId).Select(c => c.AppId));
            frontier = [.. next.Select(c => (Guid?)c.AppId)];
        }

        var after = nodes.ToLookup(n => n.Parent);
        var targets = new List<(Guid Document, decimal Quantity)>();
        var drafted = 0m;
        var (taken, kept) = After(lineId);
        var countered = Countered(lineId);
        return new LedgerEntry
        {
            LineId = lineId,
            Quantity = line.Quantity,
            Before = line.SourceLineAppId,
            Cancelled = line.Phase == DocumentPhase.Cancelled,
            Taken = taken,
            Drafted = drafted,
            Countered = countered,
            Standing = Most(line.Quantity + countered, kept),
            Targets = targets,
            Used = taken + drafted,
        };

        decimal Countered(Guid id) => after[id].Where(IsCounter).Sum(c => c.Quantity);

        // the largest in the direction of the line
        decimal Most(params decimal[] quantities) => Math.Sign(line.Quantity) * quantities.Max(q => Math.Max(0m, Math.Sign(line.Quantity) * q));

        // what documents of the type took through a line, and what issued documents of other types hold of it: what is left of their own
        // quantity, or what was made from them already when they were taken back later
        (decimal Taken, decimal Kept) After(Guid id)
        {
            decimal takenHere = 0m, keptHere = 0m;
            foreach (var child in after[id].Where(c => c.Kind == DocumentKind.Regular))
            {
                if (child.TypeId != targetTypeId)
                {
                    var (takenThere, keptThere) = After(child.AppId);
                    takenHere += takenThere;
                    keptHere += Most(child.Phase == DocumentPhase.Issued ? child.Quantity + Countered(child.AppId) : 0m, keptThere, takenThere);
                }
                else if (child.Phase == DocumentPhase.Issued)
                {
                    var quantity = child.Quantity + after[child.AppId].Where(c => c.Phase == DocumentPhase.Issued).Sum(c => c.Quantity);
                    takenHere += quantity;
                    targets.Add((child.DocumentAppId, quantity));
                }
                else if (child.Phase == DocumentPhase.Draft)
                {
                    drafted += child.Quantity;
                    targets.Add((child.DocumentAppId, child.Quantity));
                }
            }

            return (takenHere, keptHere);
        }
    }

    /// <summary>What may still be taken back of a line of an original, with its sign: its quantity less the lines of its other counter documents (drafts and issued).</summary>
    private async Task<decimal> CounterOpenAsync(Guid lineId, Guid? exclude, CancellationToken ct)
    {
        var quantity = await db.Set<DocumentLine>().AsNoTracking().Where(l => l.AppId == lineId).Select(l => l.Quantity).FirstOrDefaultAsync(ct);
        var countered = (await Children([lineId], ct)).Where(c => IsCounter(c) && c.DocumentAppId != exclude).Sum(c => c.Quantity);
        return Left(quantity, quantity + countered);
    }

    /// <summary>A line of a counter document that counts: a cancelled one took nothing back.</summary>
    private static bool IsCounter(Node node) => node.Kind != DocumentKind.Regular && node.Phase != DocumentPhase.Cancelled;

    /// <summary>The rest of a line with the sign of its quantity; nothing when more than all of it is taken.</summary>
    private static decimal Left(decimal quantity, decimal rest) => Math.Sign(quantity) * Math.Max(0m, Math.Sign(quantity) * rest);

    /// <summary>Whether <paramref name="quantity"/> is more than <paramref name="open"/> or goes the other way.</summary>
    private static bool Exceeds(decimal quantity, decimal open) => quantity != 0m && (Math.Sign(quantity) != Math.Sign(open) || Math.Abs(quantity) > Math.Abs(open));

    /// <summary>
    /// The quantity a person asks for of a line, with the sign of the line: 1 and -1 both mean one piece of a deduction. Null for nothing and
    /// for a negative quantity of a normal line.
    /// </summary>
    private static decimal? Signed(decimal quantity, decimal line)
    {
        var rounded = Domain.Rounding.Commercial(quantity, 3);
        return rounded == 0m || (rounded < 0m && line >= 0m) ? null : line < 0m ? -Math.Abs(rounded) : rounded;
    }

    private sealed record Node(Guid AppId, Guid Parent, decimal Quantity, Guid DocumentAppId, string TypeId, DocumentKind Kind, DocumentPhase Phase);

    private async Task<List<Node>> Children(List<Guid?> parents, CancellationToken ct) =>
        await db.Set<DocumentLine>().AsNoTracking()
            .Where(l => parents.Contains(l.SourceLineAppId) && l.Kind == DocumentLineKind.Item)
            .Join(db.Set<Document>(), l => l.DocumentId, d => d.Id, (l, d) => new Node(l.AppId, l.SourceLineAppId!.Value, l.Quantity, d.AppId, d.TypeId, d.Kind, d.Phase))
            .ToListAsync(ct);

    /// <summary>The documents before (or after) a document, level by level, nearest first: one query per level of the chain.</summary>
    private async Task<List<long>> WalkAsync(long start, bool back, CancellationToken ct)
    {
        var seen = new HashSet<long> { start };
        var order = new List<long>();
        var level = new List<long> { start };
        for (var depth = 0; level.Count > 0 && depth < 32; depth++)
        {
            var links = db.Set<DocumentLink>().AsNoTracking();
            var next = back
                ? await links.Where(l => level.Contains(l.ToDocumentId)).OrderBy(l => l.Id).Select(l => l.FromDocumentId).ToListAsync(ct)
                : await links.Where(l => level.Contains(l.FromDocumentId) && l.Kind == DocumentLinkKind.Successor).OrderBy(l => l.Id).Select(l => l.ToDocumentId).ToListAsync(ct);
            level = [.. next.Where(seen.Add)];
            order.AddRange(level);
        }

        return order;
    }

    // ------------------------------------------------------------------------------------------------------------- copying

    /// <summary>Saves a new document made from others with its links, in one transaction (with its number when its type numbers at creation).</summary>
    private async Task<DocumentDto> SaveWithLinksAsync(Document document, DocumentTypeDefinition type, IReadOnlyList<long> from, DocumentLinkKind kind, CancellationToken ct)
    {
        var problems = await ComputeAsync(document, type, Contracts.Extensions.LineStage.Draft, [], ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (type.NumberAt == NumberAt.Created)
        {
            document.Number = await numbers.NextAsync(db, type.NumberRange, document.DocumentDate, ct);
        }

        await db.SaveChangesAsync(ct);
        foreach (var source in from)
        {
            db.Add(new DocumentLink { FromDocumentId = source, ToDocumentId = document.Id, Kind = kind });
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToDto(document, type, problems);
    }

    private static void CopyHead(Document from, Document to, DocumentTypeDefinition type)
    {
        to.ContactAppId = from.ContactAppId;
        to.Contact = from.Contact;
        to.ContactName = from.ContactName;
        to.BillingAddress = from.BillingAddress;
        to.ShippingAddress = from.ShippingAddress;
        to.Currency = from.Currency;
        to.PriceMode = from.PriceMode;
        to.TaxCase = from.TaxCase;
        to.ExemptionReason = from.ExemptionReason;

        // the e-invoice follows into a type that can be one (V-08); the buyer reference always
        to.EInvoiceFormat = type.SupportsEInvoice ? from.EInvoiceFormat : Contracts.Documents.EInvoiceFormat.None;
        to.BuyerReference = from.BuyerReference;
        to.PaymentTermDays = from.PaymentTermDays;
        to.CashDiscountPercent = from.CashDiscountPercent;
        to.CashDiscountDays = from.CashDiscountDays;
        to.Subject = from.Subject;
        to.IntroText = from.IntroText;
        to.ClosingText = from.ClosingText;
        to.Language = from.Language;
        to.Fields = from.Fields;
    }

    /// <summary>A line of <paramref name="document"/> made from <paramref name="from"/>, with the fields its type <paramref name="type"/> knows.</summary>
    private static DocumentLine CopyLine(DocumentLine from, Document document, int position, decimal quantity, DocumentTypeDefinition type) => new()
    {
        AppId = Guid.CreateVersion7(),
        Document = document,
        Position = position,
        Kind = from.Kind,
        ItemAppId = from.ItemAppId,
        ItemNumber = from.ItemNumber,
        Name = from.Name,
        Description = from.Description,
        Quantity = quantity,
        Unit = from.Unit,
        UnitPrice = from.UnitPrice,
        DiscountPercent = from.DiscountPercent,
        TaxCase = from.TaxCase,
        TaxCaseOwn = from.TaxCaseOwn,
        RateClass = from.RateClass,
        TaxPercent = from.TaxPercent,
        TaxCategory = from.TaxCategory,
        TaxExemptionCode = from.TaxExemptionCode,
        TaxNoteKey = from.TaxNoteKey,
        TaxSelfAssessed = from.TaxSelfAssessed,
        SourceLineAppId = from.Kind == DocumentLineKind.Item ? from.AppId : null,
        Fields = KeepFields(from.Fields, type.LineFields),
        Extensions = from.Extensions,
    };

    /// <summary>Only the fields <paramref name="definitions"/> declares, from the fields of another type.</summary>
    private static string? KeepFields(string? json, IReadOnlyList<DocumentFieldDefinition> definitions)
    {
        var values = Read<Dictionary<string, System.Text.Json.JsonElement>>(json);
        if (values is null)
        {
            return null;
        }

        var keys = definitions.Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
        var kept = values.Where(v => keys.Contains(v.Key)).ToDictionary(v => v.Key, v => v.Value);
        return kept.Count == 0 ? null : Json(kept);
    }
}
