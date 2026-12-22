using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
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
                if (!items.ContainsKey(wanted.LineId) || wanted.Quantity <= 0m || quantities.ContainsKey(wanted.LineId))
                {
                    throw new BizException("invalid", "doc.Error.CounterLine") { Field = "Lines" };
                }

                var quantity = Domain.Rounding.Commercial(wanted.Quantity, 3);
                if (quantity > open[wanted.LineId])
                {
                    throw new BizException(Codes.QuantityExceedsOpen, "doc.Problem.quantity_exceeds_open", Format(open[wanted.LineId])) { Field = "Lines" };
                }

                quantities[wanted.LineId] = quantity;
            }
        }
        else
        {
            quantities = open.Where(o => o.Value > 0m).ToDictionary(o => o.Key, o => o.Value);
            if (quantities.Count == 0)
            {
                throw new BizException(Codes.QuantityExceedsOpen, "doc.Problem.quantity_exceeds_open", Format(0m)) { Field = "Lines" };
            }
        }

        var untouched = open.All(o => o.Value == items[o.Key].Quantity);
        var counter = New(type, input.Id);
        CopyHead(original, counter, type);
        counter.Kind = partial ? DocumentKind.Correction : DocumentKind.Cancellation;
        counter.CounterOfAppId = original.AppId;
        counter.SupplyDate = original.SupplyDate ?? original.DocumentDate;
        counter.SupplyDateTo = original.SupplyDateTo;
        counter.DiscountPercent = original.DiscountPercent;

        // the amount of a discount belongs to the whole document: a full cancellation takes it back, a correction does not
        counter.DiscountAmount = !partial && untouched && original.DiscountAmount is { } amount ? -amount : null;
        counter.DiscountLabel = original.DiscountLabel;
        counter.Reference = original.Number;
        counter.DueDate = DocumentMath.DueDate(counter.DocumentDate, counter.PaymentTermDays);

        var position = 0;
        foreach (var line in original.Lines.OrderBy(l => l.Position))
        {
            if (line.Kind == DocumentLineKind.Text)
            {
                if (!partial)
                {
                    counter.Lines.Add(CopyLine(line, counter, ++position, 0m));
                }

                continue;
            }

            if (quantities.TryGetValue(line.AppId, out var quantity))
            {
                counter.Lines.Add(CopyLine(line, counter, ++position, -quantity));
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
        if (sources.Any(s => s.ContactAppId != first.ContactAppId || s.PriceMode != first.PriceMode || s.TaxCase != first.TaxCase || s.Currency != first.Currency))
        {
            throw new BizException("sources_differ", "doc.Error.SourcesDiffer") { Field = nameof(SuccessorInput.Sources) };
        }

        var lines = sources.SelectMany(s => s.Lines.OrderBy(l => l.Position)).ToList();
        var open = new Dictionary<Guid, decimal>();
        foreach (var line in lines.Where(l => l.Kind == DocumentLineKind.Item))
        {
            open[line.AppId] = await OpenForAsync(line.AppId, type.Id, null, ct) ?? 0m;
        }

        var wanted = new Dictionary<Guid, decimal>();
        if (input.Lines is { Count: > 0 })
        {
            foreach (var line in input.Lines)
            {
                if (!open.TryGetValue(line.LineId, out var rest) || line.Quantity <= 0m || wanted.ContainsKey(line.LineId))
                {
                    throw new BizException("invalid", "doc.Error.SuccessorLine") { Field = nameof(SuccessorInput.Lines) };
                }

                var quantity = Domain.Rounding.Commercial(line.Quantity, 3);
                if (quantity > rest)
                {
                    throw new BizException(Codes.QuantityExceedsOpen, "doc.Problem.quantity_exceeds_open", Format(rest)) { Field = nameof(SuccessorInput.Lines) };
                }

                wanted[line.LineId] = quantity;
            }
        }
        else
        {
            wanted = open.Where(o => o.Value > 0m).ToDictionary(o => o.Key, o => o.Value);
        }

        if (wanted.Count == 0)
        {
            throw new BizException(Codes.QuantityExceedsOpen, "doc.Problem.quantity_exceeds_open", Format(0m)) { Field = nameof(SuccessorInput.Lines) };
        }

        var successor = New(type, input.Id);
        CopyHead(first, successor, type);

        // sources with different Leitweg-IDs give none (a source without one counts as its contact's): the rule of the e-invoice asks for it (V-08)
        if (sources.Select(s => s.BuyerReference ?? Clean(Read<DocumentPartyDto>(s.Contact)?.BuyerReference)).Distinct(StringComparer.Ordinal).Count() > 1)
        {
            successor.BuyerReference = null;
        }

        successor.DiscountPercent = first.DiscountPercent;
        successor.DiscountLabel = first.DiscountPercent is null ? null : first.DiscountLabel;
        successor.Reference = first.Reference;
        successor.DueDate = DocumentMath.DueDate(successor.DocumentDate, successor.PaymentTermDays);
        successor.Fields = KeepFields(first.Fields, type.Fields);

        var position = 0;
        foreach (var line in lines)
        {
            if (line.Kind == DocumentLineKind.Text)
            {
                successor.Lines.Add(CopyLine(line, successor, ++position, 0m, KeepFields(line.Fields, type.LineFields)));
            }
            else if (wanted.TryGetValue(line.AppId, out var quantity))
            {
                successor.Lines.Add(CopyLine(line, successor, ++position, quantity, KeepFields(line.Fields, type.LineFields)));
            }
        }

        db.Add(successor);
        return await SaveWithLinksAsync(successor, type, [.. sources.Select(s => s.Id)], DocumentLinkKind.Successor, ct);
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
        var items = await db.Set<Document>().AsNoTracking()
            .Where(d => ids.Contains(d.Id))
            .Select(d => new { d.Id, Item = new DocumentChainItem(d.AppId, d.TypeId, d.Kind, d.Number, d.State, d.Phase, d.DocumentDate, d.GrossTotal) })
            .ToDictionaryAsync(x => x.Id, x => x.Item, ct);
        return new DocumentChainDto(Pick(predecessors), Pick(successors), Pick(counters));

        List<DocumentChainItem> Pick(List<long> list) => [.. list.Where(items.ContainsKey).Select(id => items[id])];
    }

    public async Task<IReadOnlyList<DocumentOpenQuantity>> OpenQuantitiesAsync(Guid appId, string targetTypeId, CancellationToken ct = default)
    {
        var document = await LoadAsync(appId, tracking: false, ct) ?? throw NotFound();
        Read(document.TypeId);
        var target = types.Find(targetTypeId)?.Definition ?? throw new BizException("not_found", "doc.Error.TypeUnknown", targetTypeId ?? string.Empty) { Field = "target" };
        var result = new List<DocumentOpenQuantity>();
        foreach (var line in document.Lines.Where(l => l.Kind == DocumentLineKind.Item).OrderBy(l => l.Position))
        {
            var (taken, drafted) = await TakenAsync(line.AppId, target.Id, null, ct);
            var open = await OpenForAsync(line.AppId, target.Id, null, ct) ?? 0m;
            result.Add(new DocumentOpenQuantity(line.AppId, line.Name, line.Quantity, taken, drafted, Math.Max(0m, open)));
        }

        return result;
    }

    /// <summary>
    /// What is open of the line <paramref name="lineId"/> for documents of <paramref name="targetTypeId"/>: its quantity less what is taken and
    /// drafted, and never more than is open at its predecessor lines (the smallest rest along the chain). Null when the line does not exist.
    /// </summary>
    private async Task<decimal?> OpenForAsync(Guid lineId, string targetTypeId, Guid? exclude, CancellationToken ct)
    {
        decimal? open = null;
        Guid? current = lineId;
        for (var depth = 0; current is { } id && depth < 32; depth++)
        {
            var line = await db.Set<DocumentLine>().AsNoTracking()
                .Where(l => l.AppId == id)
                .Select(l => new { l.Quantity, l.SourceLineAppId })
                .FirstOrDefaultAsync(ct);
            if (line is null)
            {
                break;
            }

            var (taken, drafted) = await TakenAsync(id, targetTypeId, exclude, ct);
            var rest = line.Quantity - taken - drafted;
            open = open is { } before ? Math.Min(before, rest) : rest;
            current = line.SourceLineAppId;
        }

        return open;
    }

    /// <summary>
    /// The quantities of <paramref name="lineId"/> on documents of <paramref name="targetTypeId"/> whose lines go back to it, directly or
    /// through documents of other types: issued and not cancelled (less their issued counter documents), and drafts.
    /// </summary>
    private async Task<(decimal Taken, decimal Drafted)> TakenAsync(Guid lineId, string targetTypeId, Guid? exclude, CancellationToken ct)
    {
        decimal taken = 0m, drafted = 0m;
        var frontier = new List<Guid?> { lineId };
        for (var depth = 0; frontier.Count > 0 && depth < 32; depth++)
        {
            var children = await Children(frontier, ct);
            var next = new List<Guid?>();
            foreach (var child in children.Where(c => c.Kind == DocumentKind.Regular && c.DocumentAppId != exclude))
            {
                if (child.TypeId != targetTypeId)
                {
                    next.Add(child.AppId);
                    continue;
                }

                if (child.Phase == DocumentPhase.Issued)
                {
                    var counters = await Children([child.AppId], ct);
                    taken += child.Quantity + counters.Where(c => c.Kind != DocumentKind.Regular && c.Phase == DocumentPhase.Issued).Sum(c => c.Quantity);
                }
                else if (child.Phase == DocumentPhase.Draft)
                {
                    drafted += child.Quantity;
                }
            }

            frontier = next;
        }

        return (taken, drafted);
    }

    /// <summary>What may still be taken back of a line of an original: its quantity less the counter lines of other documents (drafts and issued).</summary>
    private async Task<decimal> CounterOpenAsync(Guid lineId, Guid? exclude, CancellationToken ct)
    {
        var quantity = await db.Set<DocumentLine>().AsNoTracking().Where(l => l.AppId == lineId).Select(l => l.Quantity).FirstOrDefaultAsync(ct);
        var countered = (await Children([lineId], ct)).Where(c => c.Kind != DocumentKind.Regular && c.DocumentAppId != exclude).Sum(c => c.Quantity);
        return quantity + countered;
    }

    private sealed record Node(Guid AppId, decimal Quantity, Guid DocumentAppId, string TypeId, DocumentKind Kind, DocumentPhase Phase);

    private async Task<List<Node>> Children(List<Guid?> parents, CancellationToken ct) =>
        await db.Set<DocumentLine>().AsNoTracking()
            .Where(l => parents.Contains(l.SourceLineAppId) && l.Kind == DocumentLineKind.Item)
            .Join(db.Set<Document>(), l => l.DocumentId, d => d.Id, (l, d) => new Node(l.AppId, l.Quantity, d.AppId, d.TypeId, d.Kind, d.Phase))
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

    private static DocumentLine CopyLine(DocumentLine from, Document document, int position, decimal quantity, string? fields = null) => new()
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
        Fields = fields ?? from.Fields,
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
