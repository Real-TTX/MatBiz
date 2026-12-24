using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Payments;
using MatBiz.Domain.Purchasing;
using MatBiz.Kernel.Documents;
using MatBiz.Purchasing.Data;
using MatBiz.Purchasing.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// What follows from the drafts and transitions of supplier invoices and credit notes, in the transaction of the core (W-04): which lines of orders they bill,
/// what was found at the approval, what is open of them, their state and the events.
/// </summary>
internal sealed class SupplierInvoiceHandler(PurchasingContext context, InvoiceMatching matching, InvoiceChecks checks) : IDocumentTypeHandler
{
    /// <summary>The same file came in at the same moment: caught by the import, which answers with the draft of the other one.</summary>
    internal const string AlreadyImported = "already_imported";

    /// <summary>A draft was made or changed: its lines are held against the orders again, and one that is new says so.</summary>
    public async Task OnSavedAsync(DocumentDraftContext draft, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.Document.Kind != DocumentKind.Regular)
        {
            return;
        }

        await using var db = await context.JoinAsync(draft.Connection, draft.Transaction, ct);
        if (draft.IsNew && context.Importing is { } import && import.DocumentAppId == draft.Document.Id)
        {
            // two uploads of one file at once: the second waits here and finds the first
            await db.LockAllAsync<InvoiceImport>(ct);
            if (await db.InvoiceImport.AnyAsync(i => i.Hash == import.Hash && !i.Released, ct))
            {
                throw new BizException(AlreadyImported, "purchasing.Error.AlreadyImported") { Field = "file" };
            }

            db.Add(import);
        }

        var matches = await MatchAsync(draft, db, ct);
        if (draft.IsNew)
        {
            var origins = await context.Documents.OriginsAsync([draft.Document.Id], ct);
            draft.Publish(PurchasingEvents.InvoiceReceived, await EventAsync(draft.Document, origins, matches, ct: ct));
        }
    }

    /// <summary>
    /// Proposes the lines of orders for a draft, keeps what a person chose while it is still one of the supplier's, and names the orders and goods receipts it
    /// is for: with them it is held from then on.
    /// </summary>
    internal async Task<Dictionary<Guid, OrderLineRef>> MatchAsync(DocumentDraftContext draft, PurchasingDbContext db, CancellationToken ct)
    {
        var document = draft.Document;
        var items = InvoiceMatching.Items(document).Select(l => l.Id).ToHashSet();
        var rows = await db.InvoiceLineMatch.Where(m => m.InvoiceAppId == document.Id).ToListAsync(ct);
        var orders = (await matching.OrderLinesAsync([.. rows.Where(r => r.Chosen).Select(r => r.OrderId).OfType<Guid>().Distinct()], ct))
            .Where(l => l.ContactId == document.ContactId).Select(l => l.LineId).ToHashSet();
        foreach (var gone in rows.Where(r => !items.Contains(r.InvoiceLineId) || (r.Chosen && r.OrderLineId is { } line && !orders.Contains(line))).ToList())
        {
            db.Remove(gone);
            rows.Remove(gone);
        }

        // before a line gets another row below: one line has one
        await db.SaveChangesAsync(ct);

        var chosen = rows.Where(r => r.Chosen).ToDictionary(r => r.InvoiceLineId, r => r is { OrderId: { } order, OrderLineId: { } line } ? new OrderLineRef(order, line) : null);
        var proposed = await matching.ProposeAsync(document, db, chosen, ct);
        var byLine = rows.ToDictionary(r => r.InvoiceLineId);
        foreach (var line in items.Where(l => !chosen.ContainsKey(l)))
        {
            var row = byLine.GetValueOrDefault(line);
            if (proposed.GetValueOrDefault(line) is not { } match)
            {
                if (row is not null)
                {
                    db.Remove(row);
                }

                continue;
            }

            if (row is null)
            {
                row = new InvoiceLineMatch { InvoiceAppId = document.Id, InvoiceLineId = line };
                db.Add(row);
            }

            (row.OrderId, row.OrderLineId) = (match.OrderId, match.OrderLineId);
        }

        await db.SaveChangesAsync(ct);
        var matches = chosen.Where(c => c.Value is not null).Select(c => (c.Key, Value: c.Value!)).Concat(proposed.Select(p => (p.Key, p.Value))).ToDictionary(m => m.Key, m => m.Value);
        await draft.NameSourcesAsync(await matching.SourcesOfAsync(document, db, matches, ct), ct);
        return matches;
    }

    public async Task OnTransitionAsync(DocumentTransitionContext transition, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(transition);
        await using var db = await context.JoinAsync(transition.Connection, transition.Transaction, ct);
        if (transition.Transition.Effect == DocumentEffect.Issue)
        {
            await (transition.Document.Kind == DocumentKind.Regular ? ApproveAsync(transition, db, ct) : TakeBackAsync(transition, db, ct));
            return;
        }

        var document = transition.Document;
        await ReleaseAsync(db, document.Id, ct);
        if (document.State == PurchaseInvoiceStates.Rejected)
        {
            await db.SaveChangesAsync(ct);
            var matches = await RowsAsync(db, document.Id, ct);
            transition.Publish(PurchasingEvents.InvoiceRejected, await EventAsync(document, await context.Documents.OriginsAsync([document.Id], ct), matches, reason: transition.Reason, ct: ct));
            return;
        }

        // everything was taken back; what was paid of it is open at the document that took it back (TakeBackAsync wrote both)
        var row = await db.SupplierInvoice.SingleAsync(i => i.DocumentAppId == document.Id, ct);
        row.Cancelled = true;
        await db.SaveChangesAsync(ct);
        transition.Publish(
            PurchasingEvents.InvoiceCancelled,
            await EventAsync(document, await context.Documents.OriginsAsync([document.Id], ct), await RowsAsync(db, document.Id, ct), reason: transition.Reason, counter: transition.Counter, ct: ct));
    }

    /// <summary>A part was taken back: the invoice owes that much less (<see cref="TakeBackAsync"/> wrote it), and may be settled by that.</summary>
    public async Task OnPartCounteredAsync(DocumentTransitionContext transition, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(transition);
        var document = transition.Document;
        await using var db = await context.JoinAsync(transition.Connection, transition.Transaction, ct);
        var row = await db.SupplierInvoice.AsNoTracking().SingleAsync(i => i.DocumentAppId == document.Id, ct);
        transition.Touch();
        var state = StateOf(row);
        if (state == document.State)
        {
            return;
        }

        transition.MoveTo(state);
        if (state == PurchaseInvoiceStates.Paid)
        {
            transition.Publish(PurchasingEvents.InvoicePaid, await PaidEventAsync(document, db, ct));
        }
    }

    /// <summary>
    /// The state of an approved document: paid when nothing is open, partly paid when something was paid, offset or taken as cash discount, else approved. What
    /// was taken back alone changes nothing as long as something is open.
    /// </summary>
    internal static string StateOf(SupplierInvoice row) =>
        row.Open == 0m ? PurchaseInvoiceStates.Paid
        : row.Paid != 0m || row.Discount != 0m || row.Offset != 0m ? PurchaseInvoiceStates.PartiallyPaid
        : PurchaseInvoiceStates.Approved;

    /// <summary><see cref="PurchasingEvents.InvoicePaid"/> of <paramref name="document"/>.</summary>
    internal async Task<PurchaseInvoiceEvent> PaidEventAsync(DocumentDto document, PurchasingDbContext db, CancellationToken ct) =>
        await EventAsync(document, await context.Documents.OriginsAsync([document.Id], ct), await RowsAsync(db, document.Id, ct), PurchaseInvoiceStates.Paid, ct: ct);

    /// <summary>
    /// The approval of a paper of a supplier: whoever captured it may be kept from it, a deviation needs a reason, and what was found, matched and is owed is
    /// written down. The number of the supplier counts once, whatever two approvals at the same moment do.
    /// </summary>
    private async Task ApproveAsync(DocumentTransitionContext transition, PurchasingDbContext db, CancellationToken ct)
    {
        var document = transition.Document;
        if (context.Settings.GetBool(PurchasingModule.FourEyesKey) && document.CreatedBy == context.Actor.PersonId)
        {
            throw new BizException(IncomingInvoiceService.FourEyes, "purchasing.Error.FourEyes");
        }

        var matches = await RowsAsync(db, document.Id, ct);
        var compared = await matching.CompareAsync(document, db, matches, ct);
        var found = await checks.OfAsync(document, transition.Problems, compared, db, ct);
        if (transition.Reason is null && found.Any(c => c.Severity == InvoiceCheckSeverity.Deviation))
        {
            throw new BizException(IncomingInvoiceService.ReasonRequired, "purchasing.Error.ReasonRequired") { Field = "reason" };
        }

        var rows = await db.InvoiceLineMatch.Where(m => m.InvoiceAppId == document.Id).ToDictionaryAsync(m => m.InvoiceLineId, ct);
        foreach (var line in compared)
        {
            if (!rows.TryGetValue(line.Line.Id, out var row))
            {
                row = new InvoiceLineMatch { InvoiceAppId = document.Id, InvoiceLineId = line.Line.Id };
                db.Add(row);
            }

            (row.OrderId, row.OrderLineId) = (line.Order?.DocumentId, line.Order?.LineId);
            (row.Quantity, row.Result, row.Approved) = (line.Line.Quantity, line.Result, true);
            row.OverrideReason = line.IsDeviation ? transition.Reason : null;
        }

        db.AddRange(found.Select((c, i) => new InvoiceCheck
        {
            InvoiceAppId = document.Id,
            Position = i + 1,
            Code = c.Code,
            Severity = c.Severity,
            Detail = c.Text.Length > InvoiceCheck.DetailLength ? c.Text[..InvoiceCheck.DetailLength] : c.Text,
            LineId = c.LineId,
            OtherAppId = c.InvoiceId,
        }));

        var number = PurchaseReader.TextOf(document.Fields, PurchasingDocuments.ExternalNumber);
        var register = RowOf(document);
        register.ExternalNumber = number is { Length: > SupplierInvoice.NumberLength } ? number[..SupplierInvoice.NumberLength] : number;
        register.NumberKey = SupplierNumber.Key(number);
        register.DiscountPercent = document.Totals.CashDiscount?.Percent ?? 0m;
        register.DiscountUntil = document.Totals.CashDiscount?.Until;
        register.Iban = PurchaseReader.TextOf(document.Fields, PurchasingDocuments.Iban) is { } iban ? iban.Length > 50 ? iban[..50] : iban : null;
        register.ApprovalReason = transition.Reason;
        register.Settle();
        db.Add(register);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation, ConstraintName: PurchasingDbContext.NumberIndex })
        {
            // the same number was approved at the same moment
            throw new BizException(InvoiceCheckCodes.Duplicate, "purchasing.Error.Duplicate") { Field = "Fields." + PurchasingDocuments.ExternalNumber };
        }

        await transition.NameSourcesAsync(await matching.SourcesOfAsync(document, db, matches, ct), ct);
        var origins = await context.Documents.OriginsAsync([document.Id], ct);
        var approved = await EventAsync(document, origins, matches, reason: transition.Reason, ct: ct);
        if (document.TypeId == PurchasingDocuments.CreditNote && SupplierNumber.Key(PurchaseReader.TextOf(document.Fields, PurchasingDocuments.InvoiceReference)) is { } corrected)
        {
            var of = await db.SupplierInvoice.AsNoTracking()
                .Where(i => i.SupplierId == register.SupplierId && i.TypeId == PurchasingDocuments.Invoice && i.NumberKey == corrected && !i.Cancelled)
                .Select(i => new { i.DocumentAppId, i.Number })
                .FirstOrDefaultAsync(ct);
            approved = approved with { CounterOfId = of?.DocumentAppId, CounterOfNumber = of?.Number };
        }

        transition.Publish(PurchasingEvents.InvoiceApproved, approved);
        MoveOn(transition, register, approved);
    }

    /// <summary>
    /// A document that takes one back was issued: what the original billed of orders is billed no longer, and both settle each other as far as something is open.
    /// A cash discount falls with the invoice it was taken of. Afterwards the core tells the original (<see cref="OnTransitionAsync"/>,
    /// <see cref="OnPartCounteredAsync"/>).
    /// </summary>
    private async Task TakeBackAsync(DocumentTransitionContext transition, PurchasingDbContext db, CancellationToken ct)
    {
        var document = transition.Document;
        var original = await db.SupplierInvoice.SingleAsync(i => i.DocumentAppId == document.CounterOfId, ct);
        var matched = (await db.InvoiceLineMatch.AsNoTracking().Where(m => m.InvoiceAppId == original.DocumentAppId && m.Approved).ToListAsync(ct)).ToDictionary(m => m.InvoiceLineId);
        var matches = new Dictionary<Guid, OrderLineRef>();
        foreach (var line in InvoiceMatching.Items(document).Where(l => l.SourceLineId is { } source && matched.ContainsKey(source)))
        {
            var from = matched[line.SourceLineId!.Value];
            db.Add(new InvoiceLineMatch
            {
                InvoiceAppId = document.Id, InvoiceLineId = line.Id, OrderId = from.OrderId, OrderLineId = from.OrderLineId, Quantity = line.Quantity, Result = InvoiceMatchResult.Ok, Approved = true,
            });
            if (from is { OrderId: { } order, OrderLineId: { } orderLine })
            {
                matches[line.Id] = new OrderLineRef(order, orderLine);
            }
        }

        var row = RowOf(document);
        (row.CounterOfAppId, row.SupplierId, row.SupplierName) = (original.DocumentAppId, original.SupplierId, original.SupplierName);
        var others = await db.SupplierInvoice.Where(i => i.CounterOfAppId == original.DocumentAppId).OrderBy(i => i.Id).ToListAsync(ct);
        List<SupplierInvoice> family = [original, .. others];
        var ids = family.Select(f => f.Id).ToList();
        var bookings = await db.InvoicePayment.AsNoTracking().Where(p => ids.Contains(p.SupplierInvoiceId) && p.CashDiscount != 0m).ToListAsync(ct);
        var before = PurchaseParts.Read(original.Taxes);
        original.Taxes = PurchaseParts.Write(CashDiscountRules.Sum(before.Concat(PurchaseParts.Read(row.Taxes))));
        original.TakenBack += row.Payable;
        if (original.Payable + original.TakenBack == 0m)
        {
            EndDiscounts(family, bookings, document, db);

            // what earlier parts came back less by first, then this one; an earlier part that is still open takes only what is left
            foreach (var other in others.Where(o => bookings.Any(b => b.SupplierInvoiceId == o.Id)))
            {
                SupplierInvoice.SettleEachOther(original, other);
            }

            foreach (var other in others.Prepend(row))
            {
                SupplierInvoice.SettleEachOther(original, other);
            }
        }
        else
        {
            SupplierInvoice.SettleEachOther(original, row);
            var taken = CashDiscountRules.Sum(bookings.SelectMany(b => PurchaseParts.Read(b.DiscountTaxes)).Concat(others.SelectMany(PurchaseParts.DiscountLeft)));
            if (row.Open != 0m && CashDiscountRules.Back(taken, before, PurchaseParts.Read(row.Taxes), row.Open / row.Payable) is { Count: > 0 } back)
            {
                // the supplier pays back what it got: a part of an invoice paid with cash discount comes back less that discount
                (row.DiscountPercent, row.DiscountBack) = (original.DiscountPercent, PurchaseParts.Write(back));
            }
        }

        db.Add(row);
        var changed = others.Where(o => db.Entry(o).State == EntityState.Modified).ToList();
        await db.SaveChangesAsync(ct);
        foreach (var other in changed)
        {
            await MoveOtherAsync(transition, other, db, ct);
        }

        var approved = await EventAsync(document, await context.Documents.OriginsAsync([document.Id], ct), matches, reason: transition.Reason, ct: ct);
        transition.Publish(PurchasingEvents.InvoiceApproved, approved);
        MoveOn(transition, row, approved);
    }

    /// <summary>
    /// The invoice is taken back completely: the cash discount that was taken of it is one of nothing, and so is what earlier parts came back less by. Each
    /// document ends its own, with the day of the one that takes back the rest; together the tax is as if there never was a discount.
    /// </summary>
    private static void EndDiscounts(IReadOnlyList<SupplierInvoice> family, IReadOnlyList<InvoicePayment> bookings, DocumentDto counter, PurchasingDbContext db)
    {
        foreach (var row in family)
        {
            if (DiscountEnd(row, bookings.Where(b => b.SupplierInvoiceId == row.Id), counter.DocumentDate, counter.Id) is { } end)
            {
                end.SupplierInvoice = row;
                end.Currency = row.Currency;
                row.Discount = 0m;
                db.Add(end);
            }
        }
    }

    /// <summary>
    /// The booking that ends the cash discount of <paramref name="row"/>; null when none is taken. A document that takes back has none to give back either from
    /// then on.
    /// </summary>
    internal static InvoicePayment? DiscountEnd(SupplierInvoice row, IEnumerable<InvoicePayment> bookings, DateOnly day, Guid with)
    {
        if (row.CounterOfAppId is not null)
        {
            (row.DiscountPercent, row.DiscountBack) = (0m, "[]");
        }

        return row.Discount == 0m ? null : new InvoicePayment
        {
            Kind = SupplierPaymentKind.Cancellation,
            PaymentDate = day,
            CashDiscount = -row.Discount,
            DiscountTaxes = PurchaseParts.Write(PurchaseParts.Turned(CashDiscountRules.Sum(bookings.SelectMany(b => PurchaseParts.Read(b.DiscountTaxes))))),
            OffsetWith = with,
        };
    }

    /// <summary>An earlier document that takes back the same invoice settled more with the last one: its state follows.</summary>
    private async Task MoveOtherAsync(DocumentTransitionContext transition, SupplierInvoice row, PurchasingDbContext db, CancellationToken ct)
    {
        using var rights = context.With(PurchasingRights.InvoicesRead);
        var document = await context.Documents.GetAsync(row.DocumentAppId, ct);
        var state = StateOf(row);
        await transition.MoveCounterAsync(row.DocumentAppId, state, ct);
        if (state == PurchaseInvoiceStates.Paid && document is not null && document.State != state)
        {
            transition.Publish(PurchasingEvents.InvoicePaid, await PaidEventAsync(document, db, ct));
        }
    }

    /// <summary>What is settled the moment it is approved (an invoice of nothing, one paid in advance) is paid at once.</summary>
    private static void MoveOn(DocumentTransitionContext transition, SupplierInvoice row, PurchaseInvoiceEvent approved)
    {
        if (StateOf(row) is PurchaseInvoiceStates.Paid)
        {
            transition.MoveTo(PurchaseInvoiceStates.Paid);
            transition.Publish(PurchasingEvents.InvoicePaid, approved with { State = PurchaseInvoiceStates.Paid, Reason = null });
        }
    }

    private static SupplierInvoice RowOf(DocumentDto document) => new()
    {
        DocumentAppId = document.Id,
        TypeId = document.TypeId,
        Kind = document.Kind,
        Number = document.Number,
        SupplierId = document.ContactId ?? Guid.Empty,
        SupplierName = document.Contact?.Name is { Length: > SupplierInvoice.NameLength } name ? name[..SupplierInvoice.NameLength] : document.Contact?.Name,
        InvoiceDate = document.DocumentDate,
        ReceivedDate = PurchaseReader.Day(document.Fields, PurchasingDocuments.ReceivedDate),
        SupplyDay = document.SupplyDateTo ?? document.SupplyDate ?? document.DocumentDate,
        DueDate = document.DueDate,
        Currency = document.Currency,
        Payable = document.Totals.Payable,
        Taxes = PurchaseParts.Write(SupplierInvoiceFigures.Parts(document)),
    };

    /// <summary>The file of the document may come in again.</summary>
    internal static async Task ReleaseAsync(PurchasingDbContext db, Guid document, CancellationToken ct)
    {
        if (await db.InvoiceImport.FirstOrDefaultAsync(i => i.DocumentAppId == document && !i.Released, ct) is { } import)
        {
            import.Released = true;
        }
    }

    internal static async Task<Dictionary<Guid, OrderLineRef>> RowsAsync(PurchasingDbContext db, Guid document, CancellationToken ct) =>
        await db.InvoiceLineMatch.AsNoTracking()
            .Where(m => m.InvoiceAppId == document && m.OrderId != null && m.OrderLineId != null)
            .ToDictionaryAsync(m => m.InvoiceLineId, m => new OrderLineRef(m.OrderId!.Value, m.OrderLineId!.Value), ct);

    private async Task<PurchaseInvoiceEvent> EventAsync(
        DocumentDto document,
        IReadOnlyList<DocumentOrigin> origins,
        IReadOnlyDictionary<Guid, OrderLineRef> matches,
        string? state = null,
        string? reason = null,
        DocumentDto? counter = null,
        CancellationToken ct = default)
    {
        var categories = await context.CostCategoriesAsync(ct);
        var lines = await WithItemsAsync(SupplierInvoiceFigures.Lines(document, matches.ToDictionary(m => m.Key, m => m.Value.OrderLineId), categories), matches, ct);
        var first = InvoiceMatching.Items(document).Select(l => matches.GetValueOrDefault(l.Id)).FirstOrDefault(m => m is not null);
        return SupplierInvoiceFigures.EventOf(document, origins, lines, state, reason, first, counter);
    }

    /// <summary>A line without an item of its own is about the one that was ordered, once somebody or MatBiz said which line of an order it is for.</summary>
    private async Task<IReadOnlyList<PurchaseInvoiceEventLine>> WithItemsAsync(
        IReadOnlyList<PurchaseInvoiceEventLine> lines, IReadOnlyDictionary<Guid, OrderLineRef> matches, CancellationToken ct)
    {
        var orders = lines.Where(l => l.ItemId is null).Select(l => matches.GetValueOrDefault(l.LineId)?.OrderId).OfType<Guid>().Distinct().ToList();
        if (orders.Count == 0)
        {
            return lines;
        }

        var ordered = (await matching.OrderLinesAsync(orders, ct)).Where(l => l.ItemId is not null).ToDictionary(l => l.LineId);
        return
        [
            .. lines.Select(l => l.ItemId is null && l.OrderLineId is { } id && ordered.TryGetValue(id, out var order) ? l with { ItemId = order.ItemId, ItemNumber = order.ItemNumber } : l),
        ];
    }
}

/// <summary>The amounts per tax case and rate in their <c>jsonb</c> columns.</summary>
internal static class PurchaseParts
{
    public static string Write(IReadOnlyList<TaxPart> parts) => JsonSerializer.Serialize(parts, BizJson.Options);

    public static IReadOnlyList<TaxPart> Read(string json) => JsonSerializer.Deserialize<List<TaxPart>>(json, BizJson.Options) ?? [];

    /// <summary>The same amounts with the other sign.</summary>
    public static IReadOnlyList<TaxPart> Turned(IReadOnlyList<TaxPart> parts) => [.. parts.Select(t => new TaxPart(t.TaxCase, t.Percent, -t.Net, -t.Tax, -t.Gross))];

    /// <summary>The cash discount that still goes back with <paramref name="counter"/> (<see cref="SupplierInvoice.DiscountBack"/>), with its sign; nothing once it is settled.</summary>
    public static IReadOnlyList<TaxPart> DiscountLeft(SupplierInvoice counter)
    {
        var back = Read(counter.DiscountBack);
        return counter.Open == 0m || back.Count == 0 ? [] : CashDiscountRules.Split(back, back.Sum(t => t.Gross) - counter.Discount);
    }
}

/// <summary>A draft of a supplier invoice was deleted: its file may come in again, and nothing of it is matched any more.</summary>
internal sealed class InvoiceDraftGoneHandler(PurchasingContext context) : Kernel.Events.IEventHandler
{
    public async Task HandleAsync(Contracts.Events.EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data.ValueKind == JsonValueKind.Object && envelope.Data.Deserialize<DocumentDeletedEvent>(BizJson.Options) is { } gone && SupplierInvoiceTypes.Is(gone.TypeId))
        {
            var db = context.Db;
            await SupplierInvoiceHandler.ReleaseAsync(db, gone.AppId, ct);
            db.RemoveRange(await db.InvoiceLineMatch.Where(m => m.InvoiceAppId == gone.AppId && !m.Approved).ToListAsync(ct));
            await db.SaveChangesAsync(ct);
        }
    }
}
