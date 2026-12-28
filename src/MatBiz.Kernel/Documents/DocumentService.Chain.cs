using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MatBiz.Kernel.Documents;

/// <summary>Counter documents, successors, open quantities and the chain of a document.</summary>
internal sealed partial class DocumentService
{
    // ------------------------------------------------------------------------------------------------------------- counter documents

    public async Task<DocumentDto> CreateCounterAsync(Guid appId, CounterInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync([appId], ct);
        var original = await LoadAsync(appId, tracking: false, ct) ?? throw NotFound();
        var originalType = Read(original.TypeId);
        Actor.Demand(originalType.IssuePermission);
        if (original.Phase != DocumentPhase.Issued || original.Kind != DocumentKind.Regular)
        {
            throw new BizException("counter_not_allowed", "doc.Error.CounterNotAllowed");
        }

        var type = Write(originalType.CounterTypeId ?? originalType.Id);
        await RequireFreeIdAsync(input.Id, ct);
        var counter = await NewCounterAsync(original, type, input, ct);
        db.Add(counter);
        var saved = await SaveWithLinksAsync(counter, type, [original.Id], DocumentLinkKind.Counter, ct);
        await transaction.CommitAsync(ct);
        return saved;
    }

    /// <summary>
    /// The counter document of <paramref name="original"/>, whose row the caller holds, not saved yet: the lines <paramref name="input"/> names with
    /// their quantities, or everything still open.
    /// </summary>
    private async Task<Document> NewCounterAsync(Document original, DocumentTypeDefinition type, CounterInput input, CancellationToken ct)
    {
        var items = original.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToDictionary(l => l.AppId);
        var open = await CounterOpenAsync(items.Keys, null, drafts: true, ct);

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

        // it says what the original says, also when the company words its notes anew or the module that does is off by then
        counter.TaxNotes = original.TaxNotes;

        // the company takes back a paper of its partner with one of its own: that one has neither the partner's number nor its file (W-04)
        counter.Fields = KeepFields(original.Fields, type.IsReceived ? [.. type.Fields.Where(f => !f.OnlyThisDocument && !f.Fixed)] : type.Fields);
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

        return counter;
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

        // the ledger is read and the successor saved while its chain is locked: the next one that takes from it sees what this one took
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(input.Sources, ct);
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
        if (sources.Any(s => !SameBuyer(s, first) || s.PriceMode != first.PriceMode || s.Currency != first.Currency) || !await SameTaxAsync(sources, type, ct))
        {
            throw new BizException("sources_differ", "doc.Error.SourcesDiffer") { Field = nameof(SuccessorInput.Sources) };
        }

        // a discount as an amount belongs to one document: spread over the lines of several, a correction and a new bill would grant it twice or lose it
        if (sources.Count > 1 && sources.Any(s => s.DiscountAmount is not null || s.DiscountPercent != first.DiscountPercent))
        {
            throw new BizException("sources_differ", "doc.Error.SourcesDifferDiscount") { Field = nameof(SuccessorInput.Sources) };
        }

        // what one line takes is gone for the next one, also when both go back to the same line of an earlier document
        var lines = sources.SelectMany(s => s.Lines.OrderBy(l => l.Position)).ToList();
        var items = lines.Where(l => l.Kind == DocumentLineKind.Item).ToDictionary(l => l.AppId);
        var ledger = await LedgerAsync(items.Keys, type.Id, null, ct);
        var wanted = new Dictionary<Guid, decimal>();
        if (input.Lines is { Count: > 0 })
        {
            foreach (var line in input.Lines)
            {
                if (!items.TryGetValue(line.LineId, out var item) || wanted.ContainsKey(line.LineId) || Signed(line.Quantity, item.Quantity) is not { } quantity)
                {
                    throw new BizException("invalid", "doc.Error.SuccessorLine") { Field = nameof(SuccessorInput.Lines) };
                }

                var open = ledger.Open(line.LineId);
                if (TooMuch(quantity, open, Math.Sign(item.Quantity), type))
                {
                    throw new BizException(Codes.QuantityExceedsOpen, "doc.Problem.quantity_exceeds_open", Format(open)) { Field = nameof(SuccessorInput.Lines) };
                }

                wanted[line.LineId] = quantity;
                ledger.Take(line.LineId, quantity);
            }
        }
        else
        {
            foreach (var id in lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.AppId))
            {
                var open = ledger.Open(id);
                if (open != 0m)
                {
                    wanted[id] = open;
                    ledger.Take(id, open);
                }
            }
        }

        if (wanted.Count == 0)
        {
            throw new BizException(Codes.QuantityExceedsOpen, "doc.Problem.quantity_exceeds_open", Format(0m)) { Field = nameof(SuccessorInput.Lines) };
        }

        // the successor speaks of the sources something is taken from: a bill does not say when a delivery came that has nothing left for it (W-02)
        var used = sources.Where(s => s.Lines.Any(l => wanted.ContainsKey(l.AppId))).ToList();
        first = used[0];
        var successor = await NewAsync(type, input.Id, ct);
        CopyHead(first, successor, type);
        if (type.IsReceived && input.DocumentDate is { } dated)
        {
            successor.DocumentDate = dated;
        }

        if (type.ShowPrices && Unpriced([first.TypeId]).Count > 0 && used.Any(s => s.ShippingAddress != first.ShippingAddress))
        {
            // a bill of deliveries to several places names none of them
            successor.ShippingAddress = null;
        }

        // sources with different Leitweg-IDs give none (a source without one counts as its contact's): the rule of the e-invoice asks for it (V-08)
        if (used.Select(s => s.BuyerReference ?? Clean(Read<DocumentPartyDto>(s.Contact)?.BuyerReference)).Distinct(StringComparer.Ordinal).Count() > 1)
        {
            successor.BuyerReference = null;
        }

        // an order knows no e-invoice: the bill made from it takes the format of its buyer (V-09)
        if (type.EInvoiceByContact && types.Find(first.TypeId)?.Definition.SupportsEInvoice != true)
        {
            successor.EInvoiceFormat = EInvoiceDefault(Read<DocumentPartyDto>(successor.Contact), successor.BuyerReference);
        }

        successor.DiscountPercent = first.DiscountPercent;
        successor.DiscountAmount = await SuccessorDiscountAsync(first, type, wanted, ledger, ct);
        successor.DiscountLabel = successor.DiscountPercent is null && successor.DiscountAmount is null ? null : used.Select(s => s.DiscountLabel).FirstOrDefault(l => l is not null);

        // the rate follows the date of supply; the date of an order or a quote is none, so only a date the caller says or the sources have
        (successor.SupplyDate, successor.SupplyDateTo) = input.SupplyDate is { } day && type.HasSupplyDate
            ? (day, null)
            : SupplyOf(used.Select(s => (s.SupplyDate, s.SupplyDateTo)));
        var supply = SupplyDay.Of(successor.DocumentDate, successor.SupplyDate, successor.SupplyDateTo);
        if (used.Count > 1 && (successor.SupplyDate ?? successor.SupplyDateTo) is not null
            && await RatesDifferAsync(items.Values.Where(l => wanted.ContainsKey(l.AppId)), supply, Read<DocumentPartyDto>(first.Contact)?.Country, ct))
        {
            throw new BizException("sources_differ", "doc.Error.SourcesDiffer") { Field = nameof(SuccessorInput.Sources) };
        }

        successor.Reference = first.Reference;
        successor.DueDate = DocumentMath.DueDate(successor.DocumentDate, successor.PaymentTermDays);
        successor.Fields = SuccessorFields(first.Fields, input.Fields, type);

        // a text of the order that stands on several of its delivery notes comes once, but a heading comes again with the line under it
        var position = 0;
        var orders = await OrdersOfGoodsAsync(used, ct);
        var texts = new Dictionary<(long, string, string?), long>();
        foreach (var source in used)
        {
            var own = source.Lines.OrderBy(l => l.Position).ToList();
            for (var i = 0; i < own.Count; i++)
            {
                var line = own[i];
                if (line.Kind != DocumentLineKind.Text)
                {
                    if (wanted.TryGetValue(line.AppId, out var quantity))
                    {
                        var taken = CopyLine(line, successor, ++position, quantity, type);

                        // goods of one order and services of another on one bill: each line keeps the case it has
                        taken.TaxCaseOwn |= source.TaxCase != successor.TaxCase;
                        successor.Lines.Add(taken);
                    }

                    continue;
                }

                var isNew = !orders.TryGetValue(source.Id, out var order)
                    || texts.TryAdd((order, line.Name, line.Description), source.Id)
                    || texts[(order, line.Name, line.Description)] == source.Id;
                if (isNew || (i + 1 < own.Count && wanted.ContainsKey(own[i + 1].AppId)))
                {
                    successor.Lines.Add(CopyLine(line, successor, ++position, 0m, type));
                }
            }
        }

        db.Add(successor);
        var saved = await SaveWithLinksAsync(successor, type, [.. used.Select(s => s.Id)], DocumentLinkKind.Successor, ct);
        await SavedAsync(successor, type, isNew: true, transaction.GetDbTransaction(), ct);
        await transaction.CommitAsync(ct);
        return saved;
    }

    /// <summary>Whether <paramref name="sources"/> can stand on one document: they have one tax case, or those for goods and for services of the same buyer.</summary>
    private async Task<bool> SameTaxAsync(IReadOnlyList<Document> sources, DocumentTypeDefinition type, CancellationToken ct)
    {
        if (sources.All(s => s.TaxCase == sources[0].TaxCase))
        {
            return true;
        }

        var cases = await Supply.CasesAsync(type, Read<DocumentPartyDto>(sources[0].Contact), ct);
        return sources.All(s => s.TaxCase == cases.Goods || s.TaxCase == cases.Service);
    }

    /// <summary>The fields a successor takes from its source, those the caller gives over them; a value of the wrong type is refused, not left out.</summary>
    private string? SuccessorFields(string? source, IReadOnlyDictionary<string, System.Text.Json.JsonElement>? given, DocumentTypeDefinition type)
    {
        var problems = new List<DocumentProblemDto>();
        var own = FieldsJson(given, type.Fields, problems, null, nameof(SuccessorInput.Fields));
        if (problems is [var wrong, ..])
        {
            throw new BizException(Codes.FieldInvalid, "doc.Problem.field_invalid") { Field = wrong.Field };
        }

        var fields = Read<Dictionary<string, System.Text.Json.JsonElement>>(KeepFields(source, type.Fields)) ?? [];
        foreach (var (key, value) in Read<Dictionary<string, System.Text.Json.JsonElement>>(own) ?? [])
        {
            fields[key] = value;
        }

        return fields.Count == 0 ? null : Json(fields);
    }

    /// <summary>The time of supply of a document made from others: from the first day to the last one; one day has no end.</summary>
    private static (DateOnly? From, DateOnly? To) SupplyOf(IEnumerable<(DateOnly? From, DateOnly? To)> sources)
    {
        var all = sources.ToList();
        var (from, to) = (all.Min(s => s.From), all.Max(s => s.To ?? s.From));
        return (from, to == from ? null : to);
    }

    /// <summary>The order behind each of those of <paramref name="sources"/> that go with goods and show no prices, by its id; the others are not in it.</summary>
    private async Task<Dictionary<long, long>> OrdersOfGoodsAsync(IReadOnlyCollection<Document> sources, CancellationToken ct)
    {
        var goods = sources.Where(s => types.Find(s.TypeId)?.Definition is { MovesGoods: true, ShowPrices: false }).Select(s => s.Id).ToList();
        return goods.Count < 2 ? [] : await db.Set<DocumentLink>().AsNoTracking()
            .Where(l => goods.Contains(l.ToDocumentId) && l.Kind == DocumentLinkKind.Successor)
            .GroupBy(l => l.ToDocumentId)
            .Select(g => new { Document = g.Key, Order = g.Min(l => l.FromDocumentId) })
            .ToDictionaryAsync(g => g.Document, g => g.Order, ct);
    }

    /// <summary>
    /// A bill names only the delivery notes that are on it (W-02): when all lines of one were taken out of the draft (because it was cancelled) or have no
    /// quantity, its link goes, and the time of supply is that of the others, unless somebody typed another one. With own lines in the place of all of them
    /// only cancelled ones go, and the time of supply never goes with the last one: nobody would see that the bill says another day than its draft. What a
    /// document was made from otherwise stays. The lines never come back, so nothing takes from the delivery note through this document any more.
    /// </summary>
    private async Task LeaveUnusedGoodsAsync(Document document, DocumentTypeDefinition type, CancellationToken ct)
    {
        bool MovesGoods(string typeId) => types.Find(typeId)?.Definition.MovesGoods == true;
        if (document.Kind != DocumentKind.Regular || !type.Predecessors.Any(MovesGoods))
        {
            return;
        }

        var links = await db.Set<DocumentLink>().Where(l => l.ToDocumentId == document.Id && l.Kind == DocumentLinkKind.Successor).ToListAsync(ct);
        var ids = links.Select(l => l.FromDocumentId).ToList();
        var sources = await db.Set<Document>().AsNoTracking().Where(d => ids.Contains(d.Id))
            .Select(d => new { d.Id, d.TypeId, d.Phase, d.SupplyDate, d.SupplyDateTo, Lines = d.Lines.Select(l => l.AppId).ToList() })
            .ToListAsync(ct);
        var taken = document.Lines.Where(l => l.Kind == DocumentLineKind.Item && l.Quantity != 0m).Select(l => l.SourceLineAppId).OfType<Guid>().ToHashSet();
        var unused = sources.Where(s => MovesGoods(s.TypeId) && !s.Lines.Any(taken.Contains)).ToList();
        if (unused.Count == sources.Count(s => MovesGoods(s.TypeId)))
        {
            unused.RemoveAll(s => s.Phase != DocumentPhase.Cancelled);
        }

        if (unused.Count == 0)
        {
            return;
        }

        // the links go before the document is touched: its revision rises once
        db.RemoveRange(links.Where(l => unused.Any(u => u.Id == l.FromDocumentId)));
        await db.SaveChangesAsync(ct);
        var supply = SupplyOf(sources.Except(unused).Select(s => (s.SupplyDate, s.SupplyDateTo)));
        if (supply.From is not null && (document.SupplyDate, document.SupplyDateTo) == SupplyOf(sources.Select(s => (s.SupplyDate, s.SupplyDateTo))))
        {
            (document.SupplyDate, document.SupplyDateTo) = supply;
        }
    }

    /// <summary>Whether two documents go to the same buyer: the same contact, or without one the same name and billing address.</summary>
    private static bool SameBuyer(Document a, Document b) =>
        a.ContactAppId == b.ContactAppId
        && (a.ContactAppId is not null || (a.ContactName == b.ContactName && Read<DocumentAddressDto>(a.BillingAddress) == Read<DocumentAddressDto>(b.BillingAddress)));

    /// <summary>
    /// Whether one of <paramref name="lines"/> gets another rate than it has on <paramref name="supply"/>, the day the document made of them is
    /// worked out for (<see cref="SupplyDay"/>): one document has one such day, so a line that had another rate on its own does not fit into it.
    /// </summary>
    private async Task<bool> RatesDifferAsync(IEnumerable<DocumentLine> lines, DateOnly supply, string? country, CancellationToken ct)
    {
        var profile = await taxes.ForCompanyAsync(ct);
        return lines.Any(l => TaxEngine.Decide(profile, l.TaxCase, l.RateClass, supply, country).Value is { } decision && decision.Percent != l.TaxPercent);
    }

    /// <summary>
    /// The amount discount a successor of <paramref name="source"/> takes along: the share of the pieces it takes (<see cref="DiscountShare"/>),
    /// less what is on the documents made from the source before, wrong drafts apart (<see cref="DocumentLedger.ForDiscount"/>), and what bills keep of
    /// it that were made from cancelled ones (<see cref="KeptAsync"/>).
    /// </summary>
    private async Task<decimal?> SuccessorDiscountAsync(Document source, DocumentTypeDefinition type, Dictionary<Guid, decimal> wanted, DocumentLedger ledger, CancellationToken ct)
    {
        if (source.DiscountAmount is not { } discount)
        {
            return null;
        }

        var items = source.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        var counted = ledger.ForDiscount(items.Select(l => l.AppId).ToHashSet());
        var (granted, _) = await GrantedAsync(discount, items, counted, issuedOnly: false, ct);
        granted += await KeptAsync(source, type, ct);
        var countered = await db.Set<Document>().AsNoTracking().Where(c => c.CounterOfAppId == source.AppId && c.Phase == DocumentPhase.Issued).SumAsync(c => c.DiscountAmount ?? 0m, ct);
        return ShareOf(() =>
        {
            var lines = items.Select(l => (Line: l, Now: wanted.GetValueOrDefault(l.AppId))).Select(x => new DiscountLine(
                x.Line.Quantity,
                x.Line.UnitPrice,
                x.Line.DiscountPercent,
                counted.Used(x.Line.AppId) + x.Now,
                x.Now,
                counted.Countered(x.Line.AppId),
                counted.CounterDrafted(x.Line.AppId))).ToList();
            return DiscountShare.OfSuccessor(discount, lines, countered, granted);
        });
    }

    /// <summary>
    /// What issued documents still have of the discount of <paramref name="source"/> that were made from its cancelled documents of <paramref name="type"/>.
    /// A delivery note whose goods were credited can be cancelled although its bill stands (W-02): the credit note left a part of the discount with an own
    /// line of that bill, and the next delivery note must not give it again. While a bill still has pieces, their share belongs to them: a document written
    /// again stands for the same pieces and says the same discount.
    /// </summary>
    private async Task<decimal> KeptAsync(Document source, DocumentTypeDefinition type, CancellationToken ct)
    {
        var cancelled = await db.Set<Document>().AsNoTracking().Include(d => d.Lines)
            .Where(d => d.TypeId == type.Id && d.Phase == DocumentPhase.Cancelled && d.DiscountAmount != null
                && db.Set<DocumentLink>().Any(l => l.FromDocumentId == source.Id && l.ToDocumentId == d.Id && l.Kind == DocumentLinkKind.Successor))
            .ToListAsync(ct);
        var kept = 0m;
        foreach (var document in cancelled)
        {
            var items = document.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
            var own = items.Select(l => l.AppId).ToHashSet();
            var chain = await ChainOfAsync(own, ct);
            foreach (var target in chain.Where(l => l.Kind == DocumentKind.Regular && l.Before is { } before && own.Contains(before)).Select(l => l.TypeId).Distinct(StringComparer.Ordinal))
            {
                var ledger = new DocumentLedger(chain, target);
                if (items.TrueForAll(l => ledger.Taken(l.AppId) == 0m))
                {
                    kept += (await GrantedAsync(document.DiscountAmount ?? 0m, items, ledger, issuedOnly: true, ct)).Granted;
                }
            }
        }

        return kept;
    }

    /// <summary>A share of a discount, null for none; amounts at the limit are refused (<c>invalid</c>) instead of failing.</summary>
    private static decimal? ShareOf(Func<decimal> share)
    {
        try
        {
            return share() is var amount && amount != 0m ? amount : null;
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
            .Where(l => l.FromDocumentId == document.Id && l.Kind == DocumentLinkKind.Counter).Select(l => l.ToDocumentId).OrderBy(id => id).ToListAsync(ct);
        var predecessors = await WalkAsync(document.Id, back: true, ct);
        var successors = await WalkAsync(document.Id, back: false, ct);
        var ids = predecessors.Concat(successors).Concat(counters).Distinct().ToList();

        // number and total of a document only for someone who may open it
        var readable = types.On(Actor.CompanyId).Where(t => Actor.Has(t.Definition.ReadPermission)).Select(t => t.Definition.Id).ToList();
        var unpriced = Unpriced(readable);
        var items = await db.Set<Document>().AsNoTracking()
            .Where(d => ids.Contains(d.Id) && readable.Contains(d.TypeId))
            .Select(d => new
            {
                d.Id,
                Item = new DocumentChainItem(d.AppId, d.TypeId, d.Kind, d.Number, d.State, d.Phase, d.DocumentDate, unpriced.Contains(d.TypeId) ? 0m : d.GrossTotal)
                {
                    HasPrices = !unpriced.Contains(d.TypeId),
                },
            })
            .ToDictionaryAsync(x => x.Id, x => x.Item, ct);
        return new DocumentChainDto(Pick(predecessors), Pick(successors), Pick(counters));

        List<DocumentChainItem> Pick(List<long> list) => [.. list.Where(items.ContainsKey).Select(id => items[id])];
    }

    public async Task<bool> HasSuccessorsAsync(Guid appId, CancellationToken ct = default)
    {
        var document = await db.Set<Document>().AsNoTracking().FirstOrDefaultAsync(d => d.AppId == appId, ct) ?? throw NotFound();
        Read(document.TypeId);

        // a cancelled document leads no further: it could only be cancelled because nothing of it is billed any more (W-02)
        var seen = new HashSet<long> { document.Id };
        var level = new List<long> { document.Id };
        for (var depth = 0; level.Count > 0 && depth < 32; depth++)
        {
            var next = await db.Set<DocumentLink>().AsNoTracking()
                .Where(l => level.Contains(l.FromDocumentId) && l.Kind == DocumentLinkKind.Successor)
                .Join(db.Set<Document>().Where(d => d.Phase != DocumentPhase.Cancelled), l => l.ToDocumentId, d => d.Id, (_, d) => new { d.Id, d.Phase })
                .ToListAsync(ct);
            if (next.Exists(d => d.Phase == DocumentPhase.Issued))
            {
                return true;
            }

            level = [.. next.Select(d => d.Id).Where(seen.Add)];
        }

        return false;
    }

    public async Task<bool> IsTakenAsync(Guid appId, CancellationToken ct = default)
    {
        var document = await LoadAsync(appId, tracking: false, ct) ?? throw NotFound();
        Read(document.TypeId);
        var items = document.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.AppId).ToList();
        var chain = await ChainOfAsync(items, ct);
        return chain.Where(l => l.Kind == DocumentKind.Regular && l.Phase == DocumentPhase.Issued && l.Document != appId)
            .Select(l => l.TypeId)
            .Distinct(StringComparer.Ordinal)
            .Select(target => new DocumentLedger(chain, target))
            .Any(ledger => items.Exists(l => ledger.Taken(l) != 0m));
    }

    public async Task<IReadOnlyList<DocumentOpenQuantity>> OpenQuantitiesAsync(Guid appId, string targetTypeId, CancellationToken ct = default)
    {
        var document = await LoadAsync(appId, tracking: false, ct) ?? throw NotFound();
        Read(document.TypeId);
        var target = types.Find(targetTypeId) is null
            ? throw new BizException("not_found", "doc.Error.TypeUnknown", targetTypeId ?? string.Empty) { Field = "target" }
            : Read(targetTypeId);
        var items = document.Lines.Where(l => l.Kind == DocumentLineKind.Item).OrderBy(l => l.Position).ToList();
        var ledger = await LedgerAsync(items.Select(l => l.AppId), target.Id, null, ct);
        return [.. items.Select(l => new DocumentOpenQuantity(l.AppId, l.Name, l.Quantity, ledger.Taken(l.AppId), ledger.Drafted(l.AppId), ledger.Open(l.AppId)))];
    }

    public async Task<IReadOnlyList<DocumentOpenLine>> OpenLinesAsync(OpenLinesQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (type, target) = (Read(query.TypeId), Read(query.TargetTypeId));
        var states = query.States.ToList();
        var lines = db.Set<DocumentLine>().AsNoTracking()
            .Where(l => l.Kind == DocumentLineKind.Item && l.Document!.TypeId == type.Id && l.Document.Kind == DocumentKind.Regular && states.Contains(l.Document.State));
        if (query.ItemIds is { } wanted)
        {
            var items = wanted.Select(i => (Guid?)i).ToList();
            lines = lines.Where(l => items.Contains(l.ItemAppId));
        }

        if (query.ContactId is { } contact)
        {
            lines = lines.Where(l => l.Document!.ContactAppId == contact);
        }

        if (query.DocumentIds is { } documents)
        {
            lines = lines.Where(l => documents.Contains(l.Document!.AppId));
        }

        if (query.Since is { } since)
        {
            lines = lines.Where(l => l.Document!.DocumentDate >= since);
        }

        var found = await lines
            .OrderBy(l => l.DocumentId).ThenBy(l => l.Position)
            .Select(l => new
            {
                Document = new { l.Document!.AppId, l.Document.Number, l.Document.State, l.Document.Phase, l.Document.DocumentDate, l.Document.ContactAppId, l.Document.ContactName, l.Document.Fields },
                l.AppId,
                l.Position,
                l.ItemAppId,
                l.ItemNumber,
                l.Name,
                l.Unit,
                l.Fields,
                l.Quantity,
            })
            .ToListAsync(ct);
        var ledger = await LedgerAsync(found.Select(l => l.AppId), target.Id, null, ct);
        return
        [
            .. found.Select(l => new DocumentOpenLine
            {
                DocumentId = l.Document.AppId,
                Number = l.Document.Number,
                State = l.Document.State,
                Phase = l.Document.Phase,
                DocumentDate = l.Document.DocumentDate,
                ContactId = l.Document.ContactAppId,
                ContactName = l.Document.ContactName,
                Fields = Read<Dictionary<string, JsonElement>>(l.Document.Fields) ?? [],
                LineId = l.AppId,
                Position = l.Position,
                ItemId = l.ItemAppId,
                ItemNumber = l.ItemNumber,
                Name = l.Name,
                Unit = l.Unit,
                LineFields = Read<Dictionary<string, JsonElement>>(l.Fields) ?? [],
                Quantity = l.Quantity,
                Taken = ledger.Taken(l.AppId),
                Drafted = ledger.Drafted(l.AppId),
                Open = ledger.Open(l.AppId),
            }),
        ];
    }

    public async Task<IReadOnlyList<DocumentTaking>> TakingsAsync(IReadOnlyCollection<Guid> lineIds, string typeId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lineIds);
        var type = Read(typeId);
        var ids = lineIds.Select(id => (Guid?)id).Distinct().ToList();
        return ids.Count == 0
            ? []
            : await db.Set<DocumentLine>().AsNoTracking()
                .Where(l => ids.Contains(l.SourceLineAppId) && l.Document!.TypeId == type.Id && l.Document.Kind == DocumentKind.Regular && l.Document.Phase == DocumentPhase.Issued)
                .OrderBy(l => l.Document!.SupplyDate ?? l.Document.DocumentDate).ThenBy(l => l.DocumentId).ThenBy(l => l.Position)
                .Select(l => new DocumentTaking(l.SourceLineAppId!.Value, l.Document!.AppId, l.Document.Number, l.Document.SupplyDate ?? l.Document.DocumentDate, l.AppId, l.Quantity))
                .ToListAsync(ct);
    }

    /// <summary>The ledger of <paramref name="lineIds"/> for documents of <paramref name="targetTypeId"/>, <paramref name="document"/> being the one at hand.</summary>
    private async Task<DocumentLedger> LedgerAsync(IEnumerable<Guid> lineIds, string targetTypeId, Guid? document, CancellationToken ct) =>
        new(await ChainOfAsync(lineIds, ct), targetTypeId, document);

    /// <summary>The lines with <paramref name="lineIds"/> back to the first document, then everything made from those, one query per level.</summary>
    private async Task<IReadOnlyCollection<ChainLine>> ChainOfAsync(IEnumerable<Guid> lineIds, CancellationToken ct)
    {
        var found = new Dictionary<Guid, ChainLine>();
        var ids = lineIds.Distinct().ToList();
        for (var depth = 0; ids.Count > 0 && depth < 32; depth++)
        {
            var level = await ChainLinesAsync(ids, after: false, ct);
            level.ForEach(l => found[l.Id] = l);
            ids = [.. level.Select(l => l.Before).OfType<Guid>().Where(id => !found.ContainsKey(id)).Distinct()];
        }

        ids = [.. found.Keys];
        for (var depth = 0; ids.Count > 0 && depth < 32; depth++)
        {
            var level = await ChainLinesAsync(ids, after: true, ct);
            ids = [.. level.Where(l => found.TryAdd(l.Id, l)).Select(l => l.Id)];
        }

        return found.Values;
    }

    /// <summary>
    /// What may still be taken back of lines of an original, each with its sign, but for the counter document <paramref name="document"/>; without
    /// <paramref name="drafts"/> only issued counter documents count.
    /// </summary>
    private async Task<Dictionary<Guid, decimal>> CounterOpenAsync(IReadOnlyCollection<Guid> lineIds, Guid? document, bool drafts, CancellationToken ct)
    {
        var after = (await ChainLinesAsync(lineIds, after: true, ct)).Where(l => drafts || l.Phase == DocumentPhase.Issued).ToLookup(l => l.Before);
        return (await ChainLinesAsync(lineIds, after: false, ct)).ToDictionary(l => l.Id, l => DocumentLedger.CounterOpen(l, after[l.Id], document));
    }

    /// <summary>The lines with <paramref name="ids"/>, or the item lines made from them, as the rules of the chain see them.</summary>
    private Task<List<ChainLine>> ChainLinesAsync(IReadOnlyCollection<Guid> ids, bool after, CancellationToken ct)
    {
        var parents = ids.Select(id => (Guid?)id).ToList();
        var lines = db.Set<DocumentLine>().AsNoTracking();
        lines = after ? lines.Where(l => parents.Contains(l.SourceLineAppId) && l.Kind == DocumentLineKind.Item) : lines.Where(l => ids.Contains(l.AppId));
        return lines
            .Join(db.Set<Document>(), l => l.DocumentId, d => d.Id, (l, d) => new ChainLine
            {
                Id = l.AppId,
                Before = l.SourceLineAppId,
                Quantity = l.Quantity,
                Document = d.AppId,
                TypeId = d.TypeId,
                Kind = d.Kind,
                Phase = d.Phase,
                IssuedAt = d.IssuedAt,
                Order = d.Id,
            })
            .ToListAsync(ct);
    }

    /// <summary>Whether <paramref name="quantity"/> is more than <paramref name="open"/> or goes the other way.</summary>
    private static bool Exceeds(decimal quantity, decimal open) => quantity != 0m && (Math.Sign(quantity) != Math.Sign(open) || Math.Abs(quantity) > Math.Abs(open));

    /// <summary>
    /// Whether a line of <paramref name="type"/> may not take <paramref name="quantity"/> while <paramref name="open"/> is left of a line of the direction
    /// <paramref name="sign"/> (<see cref="DocumentLedger.Sign"/>); a type that allows more only refuses the other direction, also when nothing is left.
    /// </summary>
    private static bool TooMuch(decimal quantity, decimal open, int sign, DocumentTypeDefinition type) =>
        type.AllowOver ? quantity != 0m && Math.Sign(quantity) != sign : Exceeds(quantity, open);

    /// <summary>
    /// The quantity a person asks for of a line, with the sign of the line: 1 and -1 both mean one piece of a deduction. Null for nothing and
    /// for a negative quantity of a normal line.
    /// </summary>
    private static decimal? Signed(decimal quantity, decimal line)
    {
        var rounded = Domain.Rounding.Commercial(quantity, 3);
        return rounded == 0m || (rounded < 0m && line >= 0m) ? null : line < 0m ? -Math.Abs(rounded) : rounded;
    }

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

    /// <summary>
    /// Saves a new document made from others with its links (with its number when its type numbers at creation), in the transaction in which its
    /// caller locked those others.
    /// </summary>
    private async Task<DocumentDto> SaveWithLinksAsync(Document document, DocumentTypeDefinition type, IReadOnlyList<long> from, DocumentLinkKind kind, CancellationToken ct)
    {
        var problems = await ComputeAsync(document, type, Contracts.Extensions.LineStage.Draft, [], ct);
        if (type.NumberAt == NumberAt.Created)
        {
            await TakeNumberAsync(document, type.NumberRange, ct);
        }

        await db.SaveChangesAsync(ct);
        foreach (var source in from)
        {
            db.Add(new DocumentLink { FromDocumentId = source, ToDocumentId = document.Id, Kind = kind });
        }

        await db.SaveChangesAsync(ct);
        return ToDto(document, type, problems);
    }

    private void CopyHead(Document from, Document to, DocumentTypeDefinition type)
    {
        var priced = types.Find(from.TypeId)?.Definition.ShowPrices ?? true;
        to.ContactAppId = from.ContactAppId;
        to.Contact = from.Contact;
        to.ContactName = from.ContactName;
        to.BillingAddress = from.BillingAddress;

        // goods always say where they go; the bill made from them names that address only when it is another one
        to.ShippingAddress = priced == type.ShowPrices ? from.ShippingAddress
            : priced ? from.ShippingAddress ?? (type.MovesGoods ? from.BillingAddress : null)
            : from.ShippingAddress == from.BillingAddress ? null : from.ShippingAddress;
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

        // the texts around the lines of an order speak of prices and terms, those of a delivery note of the goods: one starts without those of the other
        to.IntroText = priced == type.ShowPrices ? from.IntroText : null;
        to.ClosingText = priced == type.ShowPrices ? from.ClosingText : null;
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
        StatedAmount = type.IsReceived ? StatedShare(from, quantity) : null,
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
