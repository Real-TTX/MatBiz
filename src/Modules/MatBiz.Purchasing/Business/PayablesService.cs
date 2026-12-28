using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Payments;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Purchasing.Data;
using MatBiz.Purchasing.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// What the company owes its suppliers and what it paid (W-04). The rules are those of incoming payments (V-10): an amount has two places and is above zero, never
/// more than is open is booked, cash discount only within its period and only when it settles the rest. A booking is never changed; it is taken back by one with
/// the other signs. The document is held while something is booked, so two bookings at the same moment come one after the other.
/// </summary>
public sealed class PayablesService
{
    private readonly PurchasingContext _context;
    private readonly SupplierInvoiceHandler _handler;

    internal PayablesService(PurchasingContext context, SupplierInvoiceHandler handler)
    {
        _context = context;
        _handler = handler;
    }

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What the list offers.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public ListDefinitionDto ListDefinition((Guid Id, string Name)? contact = null)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        return PayablesList.Definition(_context.Actor.Language, contact);
    }

    /// <summary>A page of what is open (or, with the filter, settled), the oldest due first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<PayableDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _context.Demand(PurchasingRights.InvoicesRead);
        var today = await _context.TodayAsync(ct);
        var page = await ListRunner.RunAsync(Base(request), request, SpecOf(request, today), i => i, ct);
        return new PageResult<PayableDto>([.. page.Items.Select(i => ToDto(i, today))], page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>Every row of the list <paramref name="request"/> selects (the CSV).</summary>
    internal async Task<IReadOnlyList<PayableDto>> AllAsync(ListRequest request, CancellationToken ct)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        var today = await _context.TodayAsync(ct);
        return [.. (await ListRunner.AllAsync(Base(request), request, SpecOf(request, today), i => i).ToListAsync(ct)).Select(i => ToDto(i, today))];
    }

    /// <summary>How many invoices are overdue.</summary>
    internal async Task<int> OverdueCountAsync(CancellationToken ct)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        var today = await _context.TodayAsync(ct);
        return await _context.Db.SupplierInvoice.AsNoTracking().CountAsync(i => i.Open > 0m && i.DueDate < today, ct);
    }

    /// <summary>
    /// What is open now of the documents dated until <paramref name="asOf"/> (null for all), the oldest due first; of one supplier when it is named.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<PayableDto>> OpenAsync(DateOnly? asOf = null, Guid? supplier = null, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        return await OpenOfAsync(asOf, supplier, ct);
    }

    /// <summary>What is open of a document and what was booked on it; null for a draft and for no such document.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<SupplierPaymentsDto?> GetAsync(Guid documentId, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        if (await _context.Db.SupplierInvoice.AsNoTracking().FirstOrDefaultAsync(i => i.DocumentAppId == documentId, ct) is not { } row)
        {
            return null;
        }

        var payments = await ToDtosAsync(await Payments().Where(p => p.SupplierInvoiceId == row.Id).OrderByDescending(p => p.Id).ToListAsync(ct), ct);
        return new SupplierPaymentsDto(ToDto(row, await _context.TodayAsync(ct)), payments, row.Open != 0m && _context.Actor.Has(PurchasingRights.InvoicesPay));
    }

    /// <summary>A booking; null for none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<SupplierPaymentDto?> PaymentAsync(Guid paymentId, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        return await FindAsync(paymentId, ct);
    }

    /// <summary>The bookings of a period, both days included, in the order they were made.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<SupplierPaymentDto>> PaymentsAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        return await PaymentsOfAsync(from, to, ct);
    }

    /// <summary>The invoices a credit of <paramref name="documentId"/> can go against: those of the same supplier in the same currency with something open.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<PayableDto>> OffsetTargetsAsync(Guid documentId, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        if (await _context.Db.SupplierInvoice.AsNoTracking().FirstOrDefaultAsync(i => i.DocumentAppId == documentId, ct) is not { Open: < 0m } credit)
        {
            return [];
        }

        return [.. (await OpenOfAsync(null, credit.SupplierId, ct)).Where(i => i.Open > 0m && i.Currency == credit.Currency)];
    }

    // ------------------------------------------------------------------------------------------------------------- booking

    /// <summary>
    /// Books money that went to the supplier, or, at a document the supplier owes, money that came back. A part leaves the rest open; with cash discount nothing
    /// stays open, and the input tax falls with it.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>not_approved</c>, <c>invalid_amount</c>, <c>date_future</c>, <c>invalid</c>, <c>period_locked</c>, <c>unknown_method</c>,
    /// <c>too_long</c>, <c>nothing_open</c>, <c>exceeds_open</c>, <c>discount_late</c>, <c>discount_rest</c>, <c>discount_too_high</c>, <c>id_taken</c>: booked already.
    /// </exception>
    public Task<SupplierPaymentDto> PayAsync(Guid invoiceId, SupplierPaymentInput input, CancellationToken ct = default) => PayAsync(null, invoiceId, input, ct);

    /// <summary>Books for <paramref name="source"/> (<see cref="IPayablesBooking"/>): a call that comes twice is answered with the first booking.</summary>
    internal async Task<SupplierPaymentDto> PayAsync(string? source, Guid invoiceId, SupplierPaymentInput input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(PurchasingRights.InvoicesPay);
        var id = IdOf(input.Id);
        if (await BookedAsync(source, id, invoiceId, ct) is { } before)
        {
            return before;
        }

        if (!SettlementRules.IsAmount(input.Amount) || (input.CashDiscount != 0m && !SettlementRules.IsAmount(input.CashDiscount)))
        {
            throw PurchasingError.Of("invalid_amount", "purchasing.Error.InvalidAmount", SettlementRules.IsAmount(input.Amount) ? nameof(input.CashDiscount) : nameof(input.Amount));
        }

        var day = await BookingDayAsync(input.Date, ct);
        if (input.PaidOn is { } paidOn && (source is null || paidOn > day || paidOn.Year < 2000))
        {
            // the day the money went is what the bank says, not what somebody types: a cash discount hangs on it
            throw PurchasingError.Of("invalid_paid_day", "purchasing.Error.PaidOn", nameof(input.PaidOn));
        }

        var method = await MethodAsync(input.Method, ct);
        var reference = PurchasingError.Clean(input.Reference, InvoicePayment.ReferenceLength, nameof(input.Reference));
        await RowAsync(invoiceId, ct);
        try
        {
            await BookAsync([invoiceId], day, books =>
            {
                var book = books.Single(b => b.Row.DocumentAppId == invoiceId);
                CheckFresh(books, id);
                var row = book.Row;
                CheckOpen(row, input.Amount);
                CheckDiscount(row, input, input.PaidOn ?? day);
                var sign = Math.Sign(row.Open);

                // an invoice lowers what was taken back of it no more, a part that comes back gives back what was taken of it
                var parts = row.CounterOfAppId is null ? PurchaseParts.Read(row.Taxes) : PurchaseParts.DiscountLeft(row);
                var payment = new InvoicePayment
                {
                    AppId = id,
                    Kind = sign > 0 ? SupplierPaymentKind.Payment : SupplierPaymentKind.Refund,
                    PaymentDate = day,
                    PaidOn = input.PaidOn == day ? null : input.PaidOn,
                    Amount = sign * input.Amount,
                    CashDiscount = sign * input.CashDiscount,
                    DiscountTaxes = PurchaseParts.Write(CashDiscountRules.Split(parts, sign * input.CashDiscount)),
                    Method = method,
                    Reference = reference,
                    Source = source,
                };
                book.Apply(payment);
            }, ct);
        }
        catch (Exception e) when (IsTaken(e))
        {
            // the same call at the same moment was faster
            return await BookedAsync(source, id, invoiceId, ct) ?? throw Taken();
        }

        return (await FindAsync(id, ct))!;
    }

    /// <summary>
    /// A credit of a supplier goes against one of its invoices; no money moves. What comes back of an invoice paid with cash discount counts less that discount,
    /// as with <see cref="PayAsync(Guid, SupplierPaymentInput, CancellationToken)"/>: the offset that settles the credit takes it back too.
    /// </summary>
    /// <returns>The booking at the credit.</returns>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>not_approved</c>, <c>no_credit</c>, <c>nothing_open</c>, <c>exceeds_open</c>, <c>supplier_mismatch</c>, <c>currency_mismatch</c>,
    /// <c>invalid_amount</c>, <c>period_locked</c>, <c>id_taken</c>.
    /// </exception>
    public async Task<SupplierPaymentDto> OffsetAsync(Guid creditId, SupplierOffsetInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(PurchasingRights.InvoicesPay);
        var id = IdOf(input.Id);
        var day = await BookingDayAsync(input.Date, ct);
        await RowAsync(creditId, ct);
        await RowAsync(input.InvoiceId, ct);
        if (creditId == input.InvoiceId)
        {
            throw PurchasingError.Of("no_credit", "purchasing.Error.NoCredit", nameof(input.InvoiceId));
        }

        try
        {
            await BookAsync([creditId, input.InvoiceId], day, books =>
            {
                CheckFresh(books, id);
                var (credit, invoice) = (books.Single(b => b.Row.DocumentAppId == creditId), books.Single(b => b.Row.DocumentAppId == input.InvoiceId));
                if (credit.Row.SupplierId != invoice.Row.SupplierId)
                {
                    throw PurchasingError.Of("supplier_mismatch", "purchasing.Error.SupplierMismatch", nameof(input.InvoiceId));
                }

                if (credit.Row.Currency != invoice.Row.Currency)
                {
                    throw PurchasingError.Of("currency_mismatch", "purchasing.Error.CurrencyMismatch", nameof(input.InvoiceId));
                }

                if (credit.Row.Open >= 0m)
                {
                    throw PurchasingError.Of("no_credit", "purchasing.Error.NoCredit", null);
                }

                if (invoice.Row.Open <= 0m)
                {
                    throw NothingOpen(invoice.Row);
                }

                var less = credit.Row.CounterOfAppId is null ? 0m : MostDiscount(credit.Row, day);
                var owed = -credit.Row.Open - less;
                var amount = input.Amount ?? Math.Min(owed, invoice.Row.Open);
                CheckOpen(credit.Row, amount);
                CheckOpen(invoice.Row, amount);
                var pair = Guid.CreateVersion7();
                var discount = amount == owed ? -less : 0m;
                credit.Apply(new InvoicePayment
                {
                    AppId = id,
                    Kind = SupplierPaymentKind.Offset,
                    PaymentDate = day,
                    Offset = -amount,
                    CashDiscount = discount,
                    DiscountTaxes = PurchaseParts.Write(CashDiscountRules.Split(PurchaseParts.DiscountLeft(credit.Row), discount)),
                    PairKey = pair,
                    OffsetWith = input.InvoiceId,
                });
                invoice.Apply(new InvoicePayment { Kind = SupplierPaymentKind.Offset, PaymentDate = day, Offset = amount, PairKey = pair, OffsetWith = creditId });
            }, ct);
        }
        catch (Exception e) when (IsTaken(e))
        {
            throw Taken();
        }

        return (await FindAsync(id, ct))!;
    }

    /// <summary>
    /// Takes a booking back with one of its own that has the other signs: what it settled is open again. An offset is taken back on both sides.
    /// </summary>
    /// <returns>The reversal.</returns>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>required</c>: no reason, <c>too_long</c>, <c>is_reversal</c>, <c>already_reversed</c>, <c>date_future</c>, <c>period_locked</c>, <c>conflict</c>.
    /// </exception>
    public Task<SupplierPaymentDto> ReverseAsync(Guid paymentId, ReverseInput input, CancellationToken ct = default) => ReverseAsync(paymentId, input, false, ct);

    /// <param name="paymentId">The booking.</param>
    /// <param name="input">Why and when.</param>
    /// <param name="again">Answers with the reversal that is there already instead of refusing.</param>
    /// <param name="ct">The cancellation.</param>
    internal async Task<SupplierPaymentDto> ReverseAsync(Guid paymentId, ReverseInput input, bool again, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(PurchasingRights.InvoicesPay);
        if (await FindAsync(paymentId, ct) is not { } found)
        {
            throw PurchasingError.Of("not_found", "purchasing.Error.PaymentNotFound", null);
        }

        if (found.ReversesId is not null || found.Kind == SupplierPaymentKind.Cancellation)
        {
            throw PurchasingError.Of("is_reversal", "purchasing.Error.IsReversal", null);
        }

        if (found.ReversedById is { } done)
        {
            return again ? (await FindAsync(done, ct))! : throw AlreadyReversed();
        }

        var reason = PurchasingError.Clean(input.Reason, InvoicePayment.ReferenceLength, nameof(input.Reason))
            ?? throw PurchasingError.Of("required", "purchasing.Error.ReverseReason", nameof(input.Reason));
        var day = await BookingDayAsync(input.Date, ct);
        var id = Guid.CreateVersion7();
        Guid? first = null;
        await BookAsync([found.InvoiceId, .. found.OffsetWithId is { } other ? new[] { other } : []], day, books =>
        {
            var one = books.Single(b => b.Row.DocumentAppId == found.InvoiceId);
            var original = one.Payments.Single(p => p.AppId == paymentId);
            if (one.Payments.FirstOrDefault(p => p.ReversesId == original.Id) is { } before)
            {
                first = before.AppId;
                return;
            }

            var pair = Guid.CreateVersion7();
            foreach (var book in books)
            {
                foreach (var payment in book.Payments.Where(p => p == original || (original.PairKey is not null && p.PairKey == original.PairKey)).ToList())
                {
                    // the cash discount of an invoice that was taken back ended with it: it is not taken back twice
                    var discount = book.Payments.Any(p => p.Kind == SupplierPaymentKind.Cancellation) ? 0m : payment.CashDiscount;
                    var reversal = new InvoicePayment
                    {
                        AppId = payment == original ? id : Guid.CreateVersion7(),
                        Kind = payment.Kind,
                        PaymentDate = day,
                        Amount = -payment.Amount,
                        CashDiscount = -discount,
                        DiscountTaxes = discount == 0m ? "[]" : PurchaseParts.Write(PurchaseParts.Turned(PurchaseParts.Read(payment.DiscountTaxes))),
                        Offset = -payment.Offset,
                        OffsetWith = payment.OffsetWith,
                        PairKey = original.PairKey is null ? null : pair,
                        Method = payment.Method,
                        Reference = payment.Reference,
                        Reason = reason,
                        Reverses = payment,
                    };
                    book.Apply(reversal);
                    book.Follow.Publish(PurchasingEvents.PaymentReversed, ToEvent(reversal, payment.AppId));
                }
            }

            // what is open again of an invoice goes against what was taken back of it, as when it was taken back
            foreach (var family in books.GroupBy(b => b.Row.CounterOfAppId ?? b.Row.DocumentAppId))
            {
                if (family.FirstOrDefault(b => b.Row.DocumentAppId == family.Key) is { } root)
                {
                    var ended = root.Added.Any(p => p.CashDiscount != 0m);
                    foreach (var counter in family.Where(b => b != root).OrderBy(b => b.Row.Id))
                    {
                        // the discount a part came back less by was one of the payment that is no more
                        if (ended && SupplierInvoiceHandler.DiscountEnd(counter.Row, counter.Payments.Where(p => p.CashDiscount != 0m), day, root.Row.DocumentAppId) is { } end)
                        {
                            end.Reason = reason;
                            counter.Apply(end);
                        }

                        SupplierInvoice.SettleEachOther(root.Row, counter.Row);
                    }
                }
            }
        }, ct);
        if (first is { } earlier)
        {
            return again ? (await FindAsync(earlier, ct))! : throw AlreadyReversed();
        }

        return (await FindAsync(id, ct))!;
    }

    // ------------------------------------------------------------------------------------------------------------- the steps of a booking

    /// <summary>A document that is held, with its row and its bookings.</summary>
    private sealed class Book(DocumentFollowContext follow, SupplierInvoice row, List<InvoicePayment> payments)
    {
        public DocumentFollowContext Follow { get; } = follow;

        public SupplierInvoice Row { get; } = row;

        /// <summary>The bookings there are, those of now included.</summary>
        public List<InvoicePayment> Payments { get; } = payments;

        /// <summary>Those of now.</summary>
        public List<InvoicePayment> Added { get; } = [];

        /// <summary>Adds a booking to what is paid, taken as cash discount and offset.</summary>
        public void Apply(InvoicePayment payment)
        {
            payment.SupplierInvoice = Row;
            payment.Currency = Row.Currency;
            Added.Add(payment);
            Payments.Add(payment);
            Row.Paid += payment.Amount;
            Row.Discount += payment.CashDiscount;
            Row.Offset += payment.Offset;
            Row.Settle();
            var gone = Payments.Select(p => p.Reverses?.AppId).OfType<Guid>().Concat(Payments.Where(p => p.ReversesId is not null).Select(p => Payments.First(o => o.Id == p.ReversesId).AppId)).ToHashSet();
            Row.PaidDate = Payments.Where(p => p.Reverses is null && p.ReversesId is null && p.Kind != SupplierPaymentKind.Cancellation && !gone.Contains(p.AppId))
                .Select(p => (DateOnly?)(p.PaidOn ?? p.PaymentDate)).Max();
        }
    }

    /// <summary>
    /// Holds <paramref name="documents"/> with what was taken back of them, lets <paramref name="book"/> book, and saves rows, states and events together. The
    /// right to pay is checked before; that the core asks for the right to write its documents is no concern of the person who pays.
    /// </summary>
    private async Task BookAsync(IReadOnlyList<Guid> documents, DateOnly day, Action<IReadOnlyList<Book>> book, CancellationToken ct)
    {
        var held = await FamilyAsync(_context.Db, documents, ct);
        using var rights = _context.With(PurchasingRights.InvoicesRead, PurchasingRights.InvoicesWrite);
        await _context.Documents.FollowAsync(
            held,
            async (follows, token) =>
            {
                await using var db = await _context.JoinAsync(follows[0].Connection, follows[0].Transaction, token);
                if (!await _context.Periods.HoldAsync(db, day, token))
                {
                    // somebody closed the month since the day was checked (S-03)
                    throw PeriodLocked(day);
                }

                if ((await FamilyAsync(db, documents, token)).Except(held).Any())
                {
                    // something was taken back between the look and the lock
                    throw PurchasingError.Of("conflict", "purchasing.Error.Changed", null);
                }

                var rows = await db.SupplierInvoice.Where(i => held.Contains(i.DocumentAppId)).ToListAsync(token);
                var ids = rows.Select(r => r.Id).ToList();
                var payments = await db.InvoicePayment.Where(p => ids.Contains(p.SupplierInvoiceId)).OrderBy(p => p.Id).ToListAsync(token);
                var books = follows.Select(f =>
                {
                    var row = rows.Single(r => r.DocumentAppId == f.Document.Id);
                    return new Book(f, row, [.. payments.Where(p => p.SupplierInvoiceId == row.Id)]);
                }).ToList();
                book(books);
                db.AddRange(books.SelectMany(b => b.Added));
                await db.SaveChangesAsync(token);
                foreach (var one in books)
                {
                    foreach (var payment in one.Added.Where(p => p.Reverses is null && p.Kind != SupplierPaymentKind.Cancellation))
                    {
                        one.Follow.Publish(PurchasingEvents.PaymentRecorded, ToEvent(payment));
                    }
                }

                foreach (var one in books)
                {
                    await MoveAsync(one, db, token);
                }
            },
            ct);
    }

    /// <summary>The state of the document follows what is open; one that was cancelled stays so.</summary>
    private async Task MoveAsync(Book book, PurchasingDbContext db, CancellationToken ct)
    {
        var document = book.Follow.Document;
        book.Follow.Touch();
        if (document.Phase != DocumentPhase.Issued || SupplierInvoiceHandler.StateOf(book.Row) is var state && state == document.State)
        {
            return;
        }

        book.Follow.MoveTo(state);
        if (state == PurchaseInvoiceStates.Paid)
        {
            book.Follow.Publish(PurchasingEvents.InvoicePaid, await _handler.PaidEventAsync(document, db, ct));
        }
    }

    /// <summary>The documents with the ones they take back and the ones that take them back.</summary>
    private static async Task<List<Guid>> FamilyAsync(PurchasingDbContext db, IReadOnlyList<Guid> documents, CancellationToken ct)
    {
        var roots = await db.SupplierInvoice.AsNoTracking().Where(i => documents.Contains(i.DocumentAppId)).Select(i => i.CounterOfAppId ?? i.DocumentAppId).Distinct().ToListAsync(ct);
        return await db.SupplierInvoice.AsNoTracking().Where(i => roots.Contains(i.DocumentAppId) || (i.CounterOfAppId != null && roots.Contains(i.CounterOfAppId.Value)))
            .OrderBy(i => i.Id).Select(i => i.DocumentAppId).ToListAsync(ct);
    }

    /// <summary>The row of an approved document.</summary>
    private async Task<SupplierInvoice> RowAsync(Guid document, CancellationToken ct)
    {
        if (await _context.Db.SupplierInvoice.AsNoTracking().FirstOrDefaultAsync(i => i.DocumentAppId == document, ct) is { } row)
        {
            return row;
        }

        using var rights = _context.With(PurchasingRights.InvoicesRead);
        throw await _context.Documents.GetAsync(document, ct) is { } found && SupplierInvoiceTypes.Is(found.TypeId)
            ? PurchasingError.Of("not_approved", "purchasing.Error.NotApproved", null)
            : IncomingInvoiceService.NotFound();
    }

    /// <summary>What was booked under the id a client chose: the answer to a call of another module that comes twice, a refusal to a person's; null for nothing.</summary>
    private async Task<SupplierPaymentDto?> BookedAsync(string? source, Guid id, Guid invoice, CancellationToken ct) =>
        await FindAsync(id, ct) is not { } found ? null : source is not null && found.InvoiceId == invoice ? found : throw Taken();

    /// <summary>The id is free, now that the documents are held.</summary>
    private static void CheckFresh(IReadOnlyList<Book> books, Guid id)
    {
        if (books.SelectMany(b => b.Payments).Any(p => p.AppId == id))
        {
            throw Taken();
        }
    }

    private static bool IsTaken(Exception e) =>
        e is BizException { Code: "id_taken" } or DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } };

    private static Guid IdOf(Guid? chosen) => chosen is { } id && id != Guid.Empty ? id : Guid.CreateVersion7();

    private async Task<DateOnly> BookingDayAsync(DateOnly? date, CancellationToken ct)
    {
        var today = await _context.TodayAsync(ct);
        var day = date ?? today;
        if (day > today)
        {
            throw PurchasingError.Of("date_future", "purchasing.Error.PaymentFuture", nameof(SupplierPaymentInput.Date));
        }

        if (day.Year < 2000)
        {
            throw PurchasingError.Of("invalid", "purchasing.Error.PaymentDate", nameof(SupplierPaymentInput.Date));
        }

        return await _context.Periods.IsLockedAsync(day, ct)
            ? throw PeriodLocked(day)
            : day;
    }

    private BizException PeriodLocked(DateOnly day) =>
        PurchasingError.Of(PeriodGuard.Locked, "purchasing.Error.PeriodLocked", nameof(SupplierPaymentInput.Date), day.ToString("d", HomeClock.CultureOf(_context.Actor.Language)));

    private async Task<string?> MethodAsync(string? method, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(method))
        {
            return null;
        }

        return (await _context.Lookups.ValuesAsync(SupplierInvoiceTypes.PaymentMethods, ct: ct)).Any(v => v.Key == method)
            ? method
            : throw PurchasingError.Of("unknown_method", "purchasing.Error.UnknownMethod", nameof(SupplierPaymentInput.Method));
    }

    private void CheckOpen(SupplierInvoice row, decimal amount)
    {
        if (row.Open == 0m)
        {
            throw NothingOpen(row);
        }

        if (!SettlementRules.IsAmount(amount))
        {
            throw PurchasingError.Of("invalid_amount", "purchasing.Error.InvalidAmount", nameof(SupplierPaymentInput.Amount));
        }

        if (!SettlementRules.Fits(row.Open, amount))
        {
            throw PurchasingError.Of("exceeds_open", "purchasing.Error.ExceedsOpen", nameof(SupplierPaymentInput.Amount), Money(Math.Abs(row.Open), row.Currency));
        }
    }

    /// <summary>Cash discount only in its period, only with the payment that settles the rest, and not more than the terms give.</summary>
    private void CheckDiscount(SupplierInvoice row, SupplierPaymentInput input, DateOnly day)
    {
        if (input.CashDiscount == 0m)
        {
            return;
        }

        var most = MostDiscount(row, day);
        if (most == 0m)
        {
            throw PurchasingError.Of("discount_late", "purchasing.Error.DiscountLate", nameof(input.CashDiscount));
        }

        if (input.Amount + input.CashDiscount != Math.Abs(row.Open))
        {
            throw PurchasingError.Of("discount_rest", "purchasing.Error.DiscountRest", nameof(input.CashDiscount));
        }

        if (input.CashDiscount > most)
        {
            throw PurchasingError.Of("discount_too_high", "purchasing.Error.DiscountTooHigh", nameof(input.CashDiscount), Money(most, row.Currency));
        }
    }

    /// <summary>
    /// The most cash discount a payment of <paramref name="day"/> may take of what is open, without a sign. What comes back for a part of an invoice that was
    /// paid with cash discount is less by its share of that discount, whenever it comes.
    /// </summary>
    private static decimal MostDiscount(SupplierInvoice row, DateOnly day)
    {
        var open = Math.Abs(row.Open);
        if (row.CounterOfAppId is not null)
        {
            return Math.Min(open, Math.Abs(PurchaseParts.DiscountLeft(row).Sum(t => t.Gross)));
        }

        // money that came back of a part before the payment was reversed is owed again, but no discount is taken of it
        open = Math.Min(open, Math.Abs(row.Payable + row.TakenBack));
        return !row.Cancelled && CashDiscountRules.IsWithin(day, row.DiscountUntil)
            ? Math.Max(CashDiscountRules.On(open, row.DiscountPercent), CashDiscountRules.Printed(open, row.DiscountPercent, TaxProfiles.CashRoundingOf(row.Currency)))
            : 0m;
    }

    private string Money(decimal amount, string currency) => HomeClock.Money(amount, currency, HomeClock.CultureOf(_context.Actor.Language));

    private static BizException NothingOpen(SupplierInvoice row) => PurchasingError.Of("nothing_open", "purchasing.Error.NothingToPay", null, row.ExternalNumber ?? row.Number ?? string.Empty);

    private static BizException Taken() => PurchasingError.Of("id_taken", "purchasing.Error.AlreadyBooked", null);

    private static BizException AlreadyReversed() => PurchasingError.Of("already_reversed", "purchasing.Error.AlreadyReversed", null);

    // ------------------------------------------------------------------------------------------------------------- what others see

    /// <summary>What is open, whatever the one who acts may read (the read contract: its caller checks its own rights).</summary>
    internal async Task<IReadOnlyList<PayableDto>> OpenOfAsync(DateOnly? asOf, Guid? supplier, CancellationToken ct)
    {
        var today = await _context.TodayAsync(ct);
        return
        [
            .. (await _context.Db.SupplierInvoice.AsNoTracking()
                .Where(i => i.Open != 0m && (asOf == null || i.InvoiceDate <= asOf) && (supplier == null || i.SupplierId == supplier))
                .OrderBy(i => i.DueDate ?? i.InvoiceDate).ThenBy(i => i.Id).ToListAsync(ct)).Select(i => ToDto(i, today)),
        ];
    }

    /// <summary>The bookings of a period, whatever the one who acts may read.</summary>
    internal async Task<IReadOnlyList<SupplierPaymentDto>> PaymentsOfAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        await ToDtosAsync(await Payments().Where(p => p.PaymentDate >= from && p.PaymentDate <= to).OrderBy(p => p.Id).ToListAsync(ct), ct);

    private static SupplierPaymentBookedEvent ToEvent(InvoicePayment payment) => new()
    {
        Id = payment.AppId,
        Kind = payment.Kind,
        InvoiceId = payment.SupplierInvoice.DocumentAppId,
        TypeId = payment.SupplierInvoice.TypeId,
        InvoiceNumber = payment.SupplierInvoice.Number,
        ExternalNumber = payment.SupplierInvoice.ExternalNumber,
        SupplierId = payment.SupplierInvoice.SupplierId,
        SupplierName = payment.SupplierInvoice.SupplierName,
        Date = payment.PaymentDate,
        Amount = payment.Amount,
        CashDiscount = payment.CashDiscount,
        Offset = payment.Offset,
        Currency = payment.Currency,
    };

    private static SupplierPaymentEvent ToEvent(InvoicePayment reversal, Guid reverses) => new()
    {
        Id = reversal.AppId,
        ReversesId = reverses,
        Kind = reversal.Kind,
        InvoiceId = reversal.SupplierInvoice.DocumentAppId,
        TypeId = reversal.SupplierInvoice.TypeId,
        InvoiceNumber = reversal.SupplierInvoice.Number,
        ExternalNumber = reversal.SupplierInvoice.ExternalNumber,
        SupplierId = reversal.SupplierInvoice.SupplierId,
        SupplierName = reversal.SupplierInvoice.SupplierName,
        Date = reversal.PaymentDate,
        Amount = reversal.Amount,
        CashDiscount = reversal.CashDiscount,
        Offset = reversal.Offset,
        Currency = reversal.Currency,
        Reason = reversal.Reason,
    };

    private IQueryable<InvoicePayment> Payments() => _context.Db.InvoicePayment.AsNoTracking().Include(p => p.SupplierInvoice).Include(p => p.Reverses);

    private async Task<SupplierPaymentDto?> FindAsync(Guid id, CancellationToken ct) =>
        await Payments().FirstOrDefaultAsync(p => p.AppId == id, ct) is { } found ? (await ToDtosAsync([found], ct))[0] : null;

    private async Task<IReadOnlyList<SupplierPaymentDto>> ToDtosAsync(IReadOnlyList<InvoicePayment> payments, CancellationToken ct)
    {
        if (payments.Count == 0)
        {
            return [];
        }

        var ids = payments.Select(p => (long?)p.Id).ToList();
        var reversed = await _context.Db.InvoicePayment.AsNoTracking().Where(p => ids.Contains(p.ReversesId)).ToDictionaryAsync(p => p.ReversesId!.Value, p => p.AppId, ct);
        var methods = await _context.Lookups.LabelsAsync(SupplierInvoiceTypes.PaymentMethods, ct);
        var may = _context.Actor.Has(PurchasingRights.InvoicesPay);
        return
        [
            .. payments.Select(p => new SupplierPaymentDto
            {
                Id = p.AppId,
                Kind = p.Kind,
                InvoiceId = p.SupplierInvoice.DocumentAppId,
                TypeId = p.SupplierInvoice.TypeId,
                InvoiceNumber = p.SupplierInvoice.Number,
                ExternalNumber = p.SupplierInvoice.ExternalNumber,
                SupplierId = p.SupplierInvoice.SupplierId,
                SupplierName = p.SupplierInvoice.SupplierName,
                Date = p.PaymentDate,
                PaidOn = p.PaidOn,
                Amount = p.Amount,
                CashDiscount = p.CashDiscount,
                Offset = p.Offset,
                Currency = p.Currency,
                Method = p.Method,
                MethodName = p.Method is null ? null : methods.GetValueOrDefault(p.Method) ?? p.Method,
                Reference = p.Reference,
                Reason = p.Reason,
                OffsetWithId = p.OffsetWith,
                ReversesId = p.Reverses?.AppId,
                ReversedById = reversed.TryGetValue(p.Id, out var by) ? by : null,
                Source = p.Source,
                DiscountTaxes = PurchaseParts.Read(p.DiscountTaxes),
                CanReverse = may && p.ReversesId is null && p.Kind != SupplierPaymentKind.Cancellation && !reversed.ContainsKey(p.Id),
            }),
        ];
    }

    private IQueryable<SupplierInvoice> Base(ListRequest request) =>
        request.Filters.GetValueOrDefault(PayablesList.StatusFilter) == PayablesList.Settled
            ? _context.Db.SupplierInvoice.AsNoTracking().Where(i => i.Open == 0m)
            : _context.Db.SupplierInvoice.AsNoTracking().Where(i => i.Open != 0m);

    private static ListSpec<SupplierInvoice> SpecOf(ListRequest request, DateOnly today) => PayablesList.Spec(request.Filters.GetValueOrDefault(Kernel.Documents.Editing.DocumentLists.ContactFilter), today);

    private static PayableDto ToDto(SupplierInvoice row, DateOnly today) => new()
    {
        InvoiceId = row.DocumentAppId,
        TypeId = row.TypeId,
        Number = row.Number,
        ExternalNumber = row.ExternalNumber,
        SupplierId = row.SupplierId,
        SupplierName = row.SupplierName,
        Iban = row.Iban,
        InvoiceDate = row.InvoiceDate,
        DueDate = row.DueDate,
        Currency = row.Currency,
        Payable = row.Payable,
        Credited = -row.Credited,
        Paid = row.Paid,
        Discount = row.Discount,
        Offset = row.Offset,
        Open = row.Open,
        State = SettlementRules.StateOf(row.Payable, row.Open),
        PaidDate = row.PaidDate,
        Overdue = row.Open > 0m && row.DueDate < today,
        CashDiscountPercent = row.DiscountPercent,
        CashDiscountUntil = row.DiscountUntil,
        CashDiscount = Math.Sign(row.Open) * MostDiscount(row, today),
    };
}
