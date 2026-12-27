using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Domain;
using MatBiz.Domain.Payments;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Payments.Data;
using MatBiz.Payments.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Payments.Business;

/// <summary>
/// Payments and everything else that is booked on the open items (V-10): a payment with its allocations, what is left of it later, refunds, dunning fees, offsets, write-offs,
/// and the reversal of each. A booking is never changed or deleted. The service checks the rights itself: recording, allocating, refunding, offsetting and reversing need
/// <see cref="PaymentsModule.Record"/>, writing off (and taking that back) <see cref="PaymentsModule.Manage"/>.
/// </summary>
/// <remarks>
/// Every booking holds first the bookings it uses (<see cref="ItemLedger.HoldPaymentsAsync"/>), then the items (<see cref="ItemLedger.HoldAsync"/>), always in this
/// order and each in the order of their ids; only then it reads what is open. So of two payments at the same moment the second sees what the first left.
/// </remarks>
public sealed class PaymentService
{
    /// <summary>The most invoices one payment settles.</summary>
    public const int MaxAllocations = 200;

    /// <summary>The days a settled invoice still counts when the rest of a payment may be the fee of its dunning letter.</summary>
    private const int RecentDays = 60;

    private readonly PaymentScope _scope;
    private readonly ItemLedger _ledger;
    private readonly ILookups _lookups;

    internal PaymentService(PaymentScope scope, ItemLedger ledger, ILookups lookups)
    {
        _scope = scope;
        _ledger = ledger;
        _lookups = lookups;
    }

    private PaymentsDbContext Db => _scope.Db;

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What the list of bookings offers.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public ListDefinitionDto ListDefinition((Guid Id, string Name)? contact = null)
    {
        _scope.Actor.Demand(PaymentsModule.Read);
        return PaymentList.Definition(_scope.Actor.Language, contact);
    }

    /// <summary>A page of the bookings: what came in and went out, offsets and write-offs, reversals too.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<PaymentDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Actor.Demand(PaymentsModule.Read);
        if (_scope.Actor.CompanyId is null)
        {
            return new PageResult<PaymentDto>([], 0, 0, 1, PaymentList.PageSize);
        }

        var page = await ListRunner.RunAsync(Db.Payment.AsNoTracking(), request, PaymentList.Spec(_scope.SeesContacts, request.Filters.GetValueOrDefault(PaymentList.ContactFilter)), p => p.Id, ct);
        var rows = await LoadAsync(p => page.Items.Contains(p.Id), ct);
        var dtos = await ToDtosAsync(rows, ct);
        return new PageResult<PaymentDto>([.. page.Items.Select(id => dtos[rows.FindIndex(r => r.Id == id)])], page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>A booking with what it did; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PaymentDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Actor.Demand(PaymentsModule.Read);
        return await FindAsync(id, ct);
    }

    /// <summary>The bookings whose reference has <paramref name="text"/> in it, the newest first (the search).</summary>
    internal async Task<IReadOnlyList<PaymentDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var pattern = SqlLike.Contains(text);
        var found = await LoadAsync(
            p => p.Reference != null && EF.Functions.ILike(p.Reference, pattern, SqlLike.Escape), ct, q => q.OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.Id).Take(max));
        return await ToDtosAsync(found, ct);
    }

    /// <summary>
    /// What a payment would settle: the items of the contact (or the chosen ones), the oldest due first, with the cash discount they allow on that day. Nothing is
    /// booked, and the cash discount counts only when a person passes it on.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>item_not_found</c>, <c>contact_mismatch</c>, <c>currency_mismatch</c>, <c>invalid_amount</c>.</exception>
    public async Task<PaymentProposalDto> ProposeAsync(PaymentProposalQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        _scope.Demand(PaymentsModule.Read, PaymentScope.ReadInvoices);
        if (query.Amount is { } typed && !SettlementRules.IsAmount(typed))
        {
            throw InvalidAmount();
        }

        var day = query.Date ?? await _scope.TodayAsync(ct);
        var said = Currency(query.Currency);
        List<OpenItem> items;
        if (query.Items is { } chosen)
        {
            var ids = chosen.Distinct().ToList();
            items = await Db.OpenItem.AsNoTracking().Where(i => ids.Contains(i.AppId)).ToListAsync(ct);
            if (items.Count != ids.Count)
            {
                throw ItemNotFound();
            }

            CheckTogether(items, query.ContactId);
            if (said is not null && items.Any(i => i.Currency != said))
            {
                throw CurrencyMismatch();
            }
        }
        else
        {
            items = query.ContactId is { } contact ? await Db.OpenItem.AsNoTracking().Where(i => i.ContactAppId == contact && i.Open > 0m).ToListAsync(ct) : [];

            // the invoices of a contact in another currency are paid on their own
            var currency = said ?? items.GroupBy(i => i.Currency).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault()?.Key;
            items = [.. items.Where(i => i.Currency == currency)];
        }

        items = [.. items.Where(i => i.Open > 0m).OrderBy(i => i.DueDate ?? DateOnly.MaxValue).ThenBy(i => i.DocumentDate).ThenBy(i => i.Id)];
        var targets = items.Select(i =>
        {
            var (most, printed) = DiscountOf(i, day);
            return new SettlementTarget(i.Open, most, printed);
        }).ToList();
        var amount = query.Amount ?? targets.Sum(t => t.Open - t.Usual);
        var (shares, rest) = SettlementRules.Spread(amount, targets);
        var dtos = await _scope.ToDtosAsync(items, ct);
        return new PaymentProposalDto(
            query.ContactId ?? items.FirstOrDefault()?.ContactAppId,
            items.FirstOrDefault()?.Currency ?? said ?? await CompanyCurrencyAsync(ct),
            day,
            amount,
            [.. dtos.Select((dto, i) => new ProposedAllocationDto(dto, shares[i].Amount, shares[i].Discount, targets[i].Discount))],
            rest);
    }

    // ------------------------------------------------------------------------------------------------------------- booking

    /// <summary>
    /// Books a payment. What is allocated settles its items at once; the rest stays at the payment ("nicht zugeordnet") and can go to an invoice later
    /// (<see cref="AllocateAsync"/>) or be given back (<see cref="RefundAsync"/>).
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>invalid_amount</c>, <c>date_future</c>, <c>period_locked</c>, <c>unknown_method</c>, <c>too_long</c>, <c>item_not_found</c>,
    /// <c>nothing_open</c>, <c>exceeds_open</c>, <c>exceeds_payment</c>, <c>discount_late</c>, <c>discount_too_high</c>, <c>discount_rest</c>, <c>contact_required</c>,
    /// <c>contact_mismatch</c>, <c>currency_mismatch</c>, <c>id_taken</c>.
    /// </exception>
    public Task<PaymentDto> RecordAsync(PaymentInput input, CancellationToken ct = default) => RecordAsync(input, null, null, ct);

    /// <summary>Books a payment for <paramref name="source"/> under <paramref name="key"/>: once, whatever comes twice.</summary>
    internal async Task<PaymentDto> RecordAsync(PaymentInput input, string? source, string? key, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PaymentsModule.Record);
        if (source is not null && await BySourceAsync(source, key!, ct) is { } known)
        {
            return (await FindAsync(known.AppId, ct))!;
        }

        if (!SettlementRules.IsAmount(input.Amount))
        {
            throw InvalidAmount();
        }

        var allocations = Checked(input.Allocations);
        if (allocations.Sum(a => a.Amount) > input.Amount)
        {
            throw new BizException("exceeds_payment", "payments.Error.ExceedsPayment") { Field = nameof(PaymentInput.Amount) };
        }

        var day = await _scope.BookingDayAsync(input.Date, ct);
        if (input.PaidOn is { } paidOn && (source is null || paidOn > day || paidOn.Year < 2000))
        {
            // the day the money came is what the bank says, not what somebody types: a cash discount hangs on it
            throw new BizException("invalid_paid_day", "payments.Error.PaidOn") { Field = nameof(PaymentInput.PaidOn) };
        }

        var payment = new Payment
        {
            AppId = IdOf(input.Id),
            Kind = PaymentKind.Receipt,
            PaymentDate = day,
            PaidOn = input.PaidOn == day ? null : input.PaidOn,
            Amount = input.Amount,
            Method = await MethodAsync(input.Method, ct),
            Reference = PaymentText.Clean(input.Reference, Payment.TextLength, nameof(PaymentInput.Reference)),
            Source = source,
            SourceKey = key,
        };
        var invoices = await InvoicesOfAsync(allocations.Select(a => a.ItemId), ct);
        var contact = input.ContactId is { } named ? await _scope.Service<IContactReader>().FindAsync(named, ct) : null;

        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            await _scope.HoldDayAsync(payment.PaymentDate, ct);
            if (source is not null)
            {
                // the second of two calls at the same moment waits here and then finds the first one's payment
                await _ledger.HoldNameAsync("source:" + source + ":" + key, ct);
                if (await BySourceAsync(source, key!, ct) is { } first)
                {
                    await transaction.RollbackAsync(ct);
                    return (await FindAsync(first.AppId, ct))!;
                }
            }

            await FreshAsync(payment, input.Id, ct);
            var families = await _ledger.HoldAsync(invoices, ct);
            var items = ItemsOf(families, allocations);
            CheckTogether([.. items.Values], input.ContactId);
            var one = items.Values.FirstOrDefault();

            // what goes to no invoice belongs to a contact: else nobody could allocate it, and no letter would take it off
            if ((one is null ? contact?.AppId : one.ContactAppId) is null && (one is null || input.Amount > allocations.Sum(a => a.Amount)))
            {
                throw new BizException("contact_required", "payments.Error.ContactRequired") { Field = nameof(PaymentInput.ContactId) };
            }

            payment.Currency = one?.Currency ?? Currency(input.Currency) ?? await CompanyCurrencyAsync(ct);
            if (one is not null && Currency(input.Currency) is { } said && said != one.Currency)
            {
                throw CurrencyMismatch();
            }

            payment.ContactAppId = one?.ContactAppId ?? contact?.AppId;
            payment.ContactNumber = one?.ContactNumber ?? contact?.Number;
            payment.ContactName = one?.ContactName ?? contact?.Name;
            Db.Add(payment);
            foreach (var allocation in allocations)
            {
                Settle(payment, families, items[allocation.ItemId], allocation, payment.MoneyDay);
            }

            payment.Unallocated = payment.Amount - allocations.Sum(a => a.Amount);
            await CompleteAsync(payment, families, PaymentsEvents.PaymentRecorded, null, null, ct);
            await transaction.CommitAsync(ct);
        }

        return (await FindAsync(payment.AppId, ct))!;
    }

    /// <summary>What is left of a payment goes to items of its contact. The cash discount holds when the payment came in time, whenever it is allocated.</summary>
    /// <exception cref="BizException">as <see cref="RecordAsync(PaymentInput, CancellationToken)"/>, and <c>not_found</c>, <c>nothing_left</c>, <c>exceeds_payment</c>.</exception>
    public async Task<PaymentDto> AllocateAsync(Guid paymentId, AllocateInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PaymentsModule.Record);
        var allocations = Checked(input.Allocations);
        if (allocations.Count == 0)
        {
            throw new BizException("required", "payments.Error.ChooseItem") { Field = nameof(AllocateInput.Allocations) };
        }

        var origin = await PaymentAsync(paymentId, ct);
        var day = await _scope.BookingDayAsync(input.Date, ct);
        var invoices = await InvoicesOfAsync(allocations.Select(a => a.ItemId), ct);
        var payment = new Payment { AppId = IdOf(input.Id), Kind = PaymentKind.Allocation, PaymentDate = day };
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            await _scope.HoldDayAsync(payment.PaymentDate, ct);
            await FreshAsync(payment, input.Id, ct);
            origin = await HeldAsync(origin.Id, ct);
            var wanted = OfRest(origin, allocations.Sum(a => a.Amount), nameof(AllocationInput.Amount));
            var families = await _ledger.HoldAsync(invoices, ct);
            var items = ItemsOf(families, allocations);
            CheckTogether([.. items.Values], origin.ContactAppId);
            if (items.Values.Any(i => i.Currency != origin.Currency))
            {
                throw CurrencyMismatch();
            }

            From(payment, origin);
            Db.Add(payment);
            foreach (var allocation in allocations)
            {
                Settle(payment, families, items[allocation.ItemId], allocation, origin.MoneyDay);
            }

            origin.Unallocated -= wanted;
            await CompleteAsync(payment, families, PaymentsEvents.PaymentRecorded, null, origin.AppId, ct);
            await transaction.CommitAsync(ct);
        }

        return (await FindAsync(payment.AppId, ct))!;
    }

    /// <summary>
    /// What is left of a payment is the fee or the interest of a dunning letter: it belongs to no invoice and is no credit of the contact any more. Nothing of it enters
    /// an open item, for a fee stands on its letter only.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>nothing_left</c>, <c>exceeds_payment</c>, <c>invalid_amount</c>, <c>notice_not_found</c>, <c>date_future</c>, <c>period_locked</c>, <c>id_taken</c>.
    /// </exception>
    public async Task<PaymentDto> BookFeeAsync(Guid paymentId, FeeInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PaymentsModule.Record);
        if (input.NoticeId is not null)
        {
            _scope.Demand(PaymentScope.ReadInvoices);
        }

        var origin = await PaymentAsync(paymentId, ct);
        var payment = new Payment { AppId = IdOf(input.Id), Kind = PaymentKind.Fee, PaymentDate = await _scope.BookingDayAsync(input.Date, ct) };
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            await _scope.HoldDayAsync(payment.PaymentDate, ct);
            await FreshAsync(payment, input.Id, ct);
            origin = await HeldAsync(origin.Id, ct);
            var amount = OfRest(origin, input.Amount, nameof(FeeInput.Amount));
            if (input.NoticeId is { } letter)
            {
                payment.DunningNotice = await Db.DunningNotice.FirstOrDefaultAsync(n => n.AppId == letter && n.ContactAppId == origin.ContactAppId && n.Currency == origin.Currency, ct)
                    ?? throw new BizException("notice_not_found", "payments.Error.NoticeNotFound") { Field = nameof(FeeInput.NoticeId) };
            }

            From(payment, origin);
            payment.Fee = amount;
            origin.Unallocated -= amount;
            Db.Add(payment);
            await CompleteAsync(payment, [], PaymentsEvents.PaymentRecorded, null, origin.AppId, ct);
            await transaction.CommitAsync(ct);
        }

        return (await FindAsync(payment.AppId, ct))!;
    }

    /// <summary>
    /// The dunning letter of the contact whose fee and interest are exactly what is left of a payment: one with something open or paid in the last weeks, whose fee nobody
    /// booked yet, the newest first. Null for none, and for somebody who may not read invoices.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<FeeProposalDto?> ProposeFeeAsync(Guid paymentId, CancellationToken ct = default)
    {
        _scope.Demand(PaymentsModule.Read);
        if (!_scope.SeesInvoices || await Db.Payment.AsNoTracking().FirstOrDefaultAsync(p => p.AppId == paymentId, ct) is not { Unallocated: > 0m, ContactAppId: { } contact } payment)
        {
            return null;
        }

        // from the day of the money: a line of the bank assigned late is booked today, but it paid the invoice then
        var since = payment.MoneyDay.AddDays(-RecentDays);
        var found = await Db.DunningNotice.AsNoTracking()
            .Where(n => n.ContactAppId == contact && n.Currency == payment.Currency && n.Fee + n.Interest == payment.Unallocated)
            .Where(n => n.Items.Any(i => !i.OpenItem.Cancelled && (i.OpenItem.Open > 0m || i.OpenItem.PaidDate >= since)))
            .Where(n => !Db.Payment.Any(p => p.DunningNoticeId == n.Id && p.ReversesId == null && !Db.Payment.Any(r => r.ReversesId == p.Id)))
            .OrderByDescending(n => n.Id).Select(n => new { n.AppId, n.Number }).FirstOrDefaultAsync(ct);
        return found is null ? null : new FeeProposalDto(payment.Unallocated, found.AppId, found.Number);
    }

    /// <summary>
    /// Takes a booking back with one of its own that has the other signs: its items are open again and the invoices follow. A payment takes along what was
    /// allocated of its rest later and what of it was booked as a fee; one whose rest was given back is only taken back after that refund.
    /// </summary>
    /// <returns>The reversal.</returns>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>reason_required</c>, <c>period_locked</c>, <c>is_reversal</c>, <c>already_reversed</c>, <c>payment_refunded</c>.
    /// </exception>
    public Task<PaymentDto> ReverseAsync(Guid paymentId, ReverseInput input, CancellationToken ct = default) => ReverseAsync(paymentId, input, false, ct);

    /// <param name="paymentId">The booking.</param>
    /// <param name="input">Why and when.</param>
    /// <param name="again">Answers with the reversal that is there already instead of refusing.</param>
    /// <param name="ct">The cancellation.</param>
    internal async Task<PaymentDto> ReverseAsync(Guid paymentId, ReverseInput input, bool again, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.RequireCompany();
        if (!_scope.Actor.Has(PaymentsModule.Manage))
        {
            // without either right nobody learns which bookings there are
            _scope.Demand(PaymentsModule.Record);
        }

        var found = await PaymentAsync(paymentId, ct);
        _scope.Demand(found.Kind == PaymentKind.WriteOff ? PaymentsModule.Manage : PaymentsModule.Record);
        if (again && await ReversalOfAsync(found.Id, ct) is { } before)
        {
            return (await FindAsync(before, ct))!;
        }

        var reason = PaymentText.Required(input.Reason, Payment.TextLength, nameof(ReverseInput.Reason), "payments.Error.ReasonRequired");
        var day = await _scope.BookingDayAsync(input.Date, ct);
        if (found.ReversesId is not null || found.Kind == PaymentKind.Cancellation)
        {
            throw new BizException("is_reversal", "payments.Error.IsReversal");
        }

        var payment = new Payment { AppId = Guid.CreateVersion7(), Kind = found.Kind, PaymentDate = day, Method = found.Method, Reference = found.Reference, Reason = reason };
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            await _scope.HoldDayAsync(payment.PaymentDate, ct);
            // the payment a later booking used is older than it: both are held in the order of their ids. Who takes back one of its later bookings holds it too
            await _ledger.HoldPaymentsAsync([found.Id, .. found.OriginId is { } used ? new[] { used } : []], ct);
            if (await ReversalOfAsync(found.Id, ct) is { } first)
            {
                await transaction.RollbackAsync(ct);
                return again ? (await FindAsync(first, ct))! : throw new BizException("already_reversed", "payments.Error.AlreadyReversed");
            }

            var original = await Db.Payment.Include(p => p.DunningNotice).SingleAsync(p => p.Id == found.Id, ct);
            Task<List<Allocation>> StandingAsync() => _ledger.StandingAsync(
                a => a.PaymentId == original.Id || (a.Payment.OriginId == original.Id && a.Payment.Kind == PaymentKind.Allocation), ct);

            if (await Db.Payment.AnyAsync(p => p.OriginId == original.Id && p.Kind == PaymentKind.Refund && p.ReversesId == null && !Db.Payment.Any(r => r.ReversesId == p.Id), ct))
            {
                throw new BizException("payment_refunded", "payments.Error.PaymentRefunded");
            }

            var itemIds = (await StandingAsync()).Select(a => a.OpenItemId).Distinct().ToList();
            var invoices = await Db.OpenItem.AsNoTracking().Where(i => itemIds.Contains(i.Id)).Select(i => i.CounterOfAppId ?? i.DocumentAppId).Distinct().ToListAsync(ct);
            var families = await _ledger.HoldAsync(invoices, ct);
            var items = families.SelectMany(f => f.Items).ToDictionary(i => i.Id);

            // read once more now that the items are held: a cancellation that was faster took cash discount and write-offs back already
            var standing = await StandingAsync();
            if (original.Amount == 0m && original.Fee == 0m && standing.Count == 0)
            {
                // what an allocation did went with its payment, a write-off with the cancelled invoice
                throw new BizException("already_reversed", "payments.Error.AlreadyReversed");
            }

            From(payment, original);
            payment.OriginId = original.OriginId;
            payment.ReversesId = original.Id;
            payment.Amount = -original.Amount;
            payment.Fee = -original.Fee;
            payment.DunningNoticeId = original.DunningNoticeId;
            payment.DunningNotice = original.DunningNotice;
            Db.Add(payment);
            foreach (var allocation in standing)
            {
                ItemLedger.TakeBack(payment, items[allocation.OpenItemId], allocation);
            }

            await _ledger.PaidDatesAsync(items.Values, standing, ct);
            await ReverseFeesAsync(original, payment, ct);

            Guid? origin = null;
            if (original.OriginId is { } from)
            {
                // what the booking took from the rest of its payment is there again
                var source = await Db.Payment.SingleAsync(p => p.Id == from, ct);
                origin = source.AppId;
                source.Unallocated += original.Kind == PaymentKind.Refund ? -original.Amount : original.Fee + standing.Where(a => a.Kind == AllocationKind.Payment).Sum(a => a.Amount);
            }

            original.Unallocated = 0m;
            await CompleteAsync(payment, families, PaymentsEvents.PaymentReversed, original.AppId, origin, ct);
            await transaction.CommitAsync(ct);
        }

        return (await FindAsync(payment.AppId, ct))!;
    }

    /// <summary>What of <paramref name="original"/> was booked as a fee goes with it: each one gets a reversal of its own beside <paramref name="payment"/>, that of the money.</summary>
    private async Task ReverseFeesAsync(Payment original, Payment payment, CancellationToken ct)
    {
        var fees = await Db.Payment.Include(p => p.DunningNotice)
            .Where(p => p.OriginId == original.Id && p.Kind == PaymentKind.Fee && p.ReversesId == null && !Db.Payment.Any(r => r.ReversesId == p.Id)).OrderBy(p => p.Id).ToListAsync(ct);
        foreach (var fee in fees)
        {
            var back = new Payment
            {
                AppId = Guid.CreateVersion7(),
                Kind = PaymentKind.Fee,
                PaymentDate = payment.PaymentDate,
                Reference = fee.Reference,
                Reason = payment.Reason,
                Fee = -fee.Fee,
                DunningNotice = fee.DunningNotice,
                ReversesId = fee.Id,
            };
            From(back, original);
            Db.Add(back);
            Db.Publish(PaymentsEvents.PaymentReversed, 1, PaymentMap.ToEvent(back, fee.AppId, original.AppId));
        }
    }

    /// <summary>Offsets what the company owes a contact with an open invoice of the same contact; no money moves.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>item_not_found</c>, <c>no_credit</c>, <c>nothing_open</c>, <c>exceeds_open</c>, <c>contact_mismatch</c>, <c>currency_mismatch</c>, <c>invalid_amount</c>, <c>id_taken</c>.
    /// </exception>
    public async Task<PaymentDto> OffsetAsync(OffsetInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PaymentsModule.Record);
        var day = await _scope.BookingDayAsync(input.Date, ct);
        var invoices = await InvoicesOfAsync([input.CreditItemId, input.ItemId], ct);
        var payment = new Payment { AppId = IdOf(input.Id), Kind = PaymentKind.Offset, PaymentDate = day };
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            await _scope.HoldDayAsync(payment.PaymentDate, ct);
            await FreshAsync(payment, input.Id, ct);
            var families = await _ledger.HoldAsync(invoices, ct);
            var (credit, item) = (ItemOf(families, input.CreditItemId), ItemOf(families, input.ItemId));
            if (credit.ContactAppId is null || credit.ContactAppId != item.ContactAppId)
            {
                throw ContactMismatch();
            }

            if (credit.Currency != item.Currency)
            {
                throw CurrencyMismatch();
            }

            var amount = input.Amount ?? Math.Min(-credit.Open, Math.Max(0m, item.Open));
            CheckCredit(credit, amount);
            CheckOpen(item, amount);
            payment.Currency = credit.Currency;
            Of(payment, credit);
            Db.Add(payment);
            ItemLedger.Allocate(payment, credit, AllocationKind.Offset, -amount);
            ItemLedger.Allocate(payment, item, AllocationKind.Offset, amount);
            await CompleteAsync(payment, families, PaymentsEvents.PaymentRecorded, null, null, ct);
            await transaction.CommitAsync(ct);
        }

        return (await FindAsync(payment.AppId, ct))!;
    }

    /// <summary>Money given back: for an item the company owes, or what is left of a payment.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>item_not_found</c>, <c>no_credit</c>, <c>nothing_left</c>, <c>exceeds_open</c>, <c>exceeds_payment</c>, <c>invalid_amount</c>, <c>unknown_method</c>, <c>period_locked</c>.</exception>
    public async Task<PaymentDto> RefundAsync(RefundInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PaymentsModule.Record);
        if (input.ItemId is null == input.PaymentId is null)
        {
            throw new BizException("required", "payments.Error.ChooseCredit") { Field = nameof(RefundInput.ItemId) };
        }

        var payment = new Payment
        {
            AppId = IdOf(input.Id),
            Kind = PaymentKind.Refund,
            PaymentDate = await _scope.BookingDayAsync(input.Date, ct),
            Method = await MethodAsync(input.Method, ct),
            Reference = PaymentText.Clean(input.Reference, Payment.TextLength, nameof(RefundInput.Reference)),
        };
        if (input.ItemId is { } itemId)
        {
            var invoices = await InvoicesOfAsync([itemId], ct);
            await using var transaction = await Db.Database.BeginTransactionAsync(ct);
            await _scope.HoldDayAsync(payment.PaymentDate, ct);
            await FreshAsync(payment, input.Id, ct);
            var families = await _ledger.HoldAsync(invoices, ct);
            var item = ItemOf(families, itemId);
            var amount = input.Amount ?? Math.Max(0m, -item.Open);
            CheckCredit(item, amount);
            payment.Amount = -amount;
            payment.Currency = item.Currency;
            Of(payment, item);
            Db.Add(payment);
            ItemLedger.Allocate(payment, item, AllocationKind.Payment, -amount);
            await CompleteAsync(payment, families, PaymentsEvents.PaymentRecorded, null, null, ct);
            await transaction.CommitAsync(ct);
        }
        else
        {
            var origin = await PaymentAsync(input.PaymentId!.Value, ct);
            await using var transaction = await Db.Database.BeginTransactionAsync(ct);
            await _scope.HoldDayAsync(payment.PaymentDate, ct);
            await FreshAsync(payment, input.Id, ct);
            origin = await HeldAsync(origin.Id, ct);
            var amount = OfRest(origin, input.Amount, nameof(RefundInput.Amount));
            From(payment, origin);
            payment.Amount = -amount;
            origin.Unallocated -= amount;
            Db.Add(payment);
            await CompleteAsync(payment, [], PaymentsEvents.PaymentRecorded, null, origin.AppId, ct);
            await transaction.CommitAsync(ct);
        }

        return (await FindAsync(payment.AppId, ct))!;
    }

    /// <summary>Writes off a rest nobody will pay, or a small credit nobody asks for. Needs <see cref="PaymentsModule.Manage"/> and a reason; it stands in the audit log.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>item_not_found</c>, <c>nothing_open</c>, <c>exceeds_open</c>, <c>reason_required</c>, <c>invalid_amount</c>, <c>period_locked</c>.</exception>
    public async Task<PaymentDto> WriteOffAsync(Guid itemId, WriteOffInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PaymentsModule.Manage);
        var payment = new Payment
        {
            AppId = IdOf(input.Id),
            Kind = PaymentKind.WriteOff,
            Reason = PaymentText.Required(input.Reason, Payment.TextLength, nameof(WriteOffInput.Reason), "payments.Error.ReasonRequired"),
            PaymentDate = await _scope.BookingDayAsync(input.Date, ct),
        };
        var invoices = await InvoicesOfAsync([itemId], ct);
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            await _scope.HoldDayAsync(payment.PaymentDate, ct);
            await FreshAsync(payment, input.Id, ct);
            var families = await _ledger.HoldAsync(invoices, ct);
            var item = ItemOf(families, itemId);
            var amount = input.Amount ?? Math.Abs(item.Open);
            if (item.Open == 0m)
            {
                throw NothingOpen(item);
            }

            if (!SettlementRules.IsAmount(amount))
            {
                throw InvalidAmount();
            }

            if (!SettlementRules.Fits(item.Open, amount))
            {
                throw ExceedsOpen(item);
            }

            payment.Currency = item.Currency;
            Of(payment, item);
            Db.Add(payment);
            ItemLedger.Lower(payment, families, item, AllocationKind.WriteOff, item.Open < 0m ? -amount : amount);
            await CompleteAsync(payment, families, PaymentsEvents.PaymentRecorded, null, null, ct);
            await transaction.CommitAsync(ct);
        }

        return (await FindAsync(payment.AppId, ct))!;
    }

    /// <summary>The payment a source booked under <paramref name="key"/>; null for none.</summary>
    internal async Task<(long Id, Guid AppId)?> BySourceAsync(string source, string key, CancellationToken ct) =>
        await Db.Payment.AsNoTracking().Where(p => p.Source == source && p.SourceKey == key).Select(p => new { p.Id, p.AppId }).FirstOrDefaultAsync(ct) is { } found
            ? (found.Id, found.AppId)
            : null;

    /// <summary>A booking whatever the one who acts may read: the answer of a booking they just made.</summary>
    internal async Task<PaymentDto?> FindAsync(Guid id, CancellationToken ct)
    {
        var rows = await LoadAsync(p => p.AppId == id, ct);
        return rows.Count == 0 ? null : (await ToDtosAsync(rows, ct))[0];
    }

    /// <summary>
    /// The most cash discount <paramref name="item"/> allows for a payment of <paramref name="day"/>, and what its paper says: in francs the amount to pay is rounded, so the
    /// customer who pays what stands there takes a centime more or less than the percent.
    /// </summary>
    private (decimal Most, decimal Printed) DiscountOf(OpenItem item, DateOnly day)
    {
        if (item.Cancelled || !CashDiscountRules.IsWithin(day, item.DiscountUntil, _scope.GraceDays))
        {
            return (0m, 0m);
        }

        var printed = CashDiscountRules.Printed(item.Open, item.DiscountPercent, TaxProfiles.CashRoundingOf(item.Currency));
        return (Math.Max(CashDiscountRules.On(item.Open, item.DiscountPercent), printed), printed);
    }

    /// <summary>The part of what is left of <paramref name="origin"/> a booking takes: <paramref name="wanted"/>, or everything.</summary>
    private decimal OfRest(Payment origin, decimal? wanted, string field)
    {
        if (origin.Unallocated == 0m)
        {
            throw new BizException("nothing_left", "payments.Error.NothingLeft");
        }

        var amount = wanted ?? origin.Unallocated;
        if (!SettlementRules.IsAmount(amount))
        {
            throw InvalidAmount();
        }

        return amount <= origin.Unallocated
            ? amount
            : throw new BizException("exceeds_payment", "payments.Error.ExceedsRest", Money(origin.Unallocated, origin.Currency)) { Field = field };
    }

    // ------------------------------------------------------------------------------------------------------------- the steps of a booking

    /// <summary>Settles <paramref name="item"/> with what <paramref name="input"/> gives it, checked against what is open now that it is held.</summary>
    private void Settle(Payment payment, List<ItemFamily> families, OpenItem item, AllocationInput input, DateOnly paid)
    {
        CheckOpen(item, input.Amount);
        if (input.Discount != 0m)
        {
            if (!CashDiscountRules.IsWithin(paid, item.DiscountUntil, _scope.GraceDays) || item.DiscountPercent <= 0m)
            {
                throw At(item, "discount_late", "payments.Error.DiscountLate", nameof(AllocationInput.Discount));
            }

            if (input.Amount + input.Discount != item.Open)
            {
                throw At(item, "discount_rest", "payments.Error.DiscountRest", nameof(AllocationInput.Discount));
            }

            var (most, _) = DiscountOf(item, paid);
            if (input.Discount > most)
            {
                throw At(item, "discount_too_high", "payments.Error.DiscountTooHigh", nameof(AllocationInput.Discount), most);
            }
        }

        ItemLedger.Allocate(payment, item, AllocationKind.Payment, input.Amount);
        if (input.Discount != 0m)
        {
            ItemLedger.Lower(payment, families, item, AllocationKind.CashDiscount, input.Discount);
        }
    }

    /// <summary>Closes the items, publishes the booking and saves all of it.</summary>
    private async Task CompleteAsync(Payment payment, List<ItemFamily> families, string type, Guid? reverses, Guid? origin, CancellationToken ct)
    {
        _ledger.Close(families);
        Db.Publish(type, 1, PaymentMap.ToEvent(payment, reverses, origin));
        await Db.SaveChangesAsync(ct);
    }

    private static Guid IdOf(Guid? chosen) => chosen is { } id && id != Guid.Empty ? id : Guid.CreateVersion7();

    /// <summary>
    /// Starts a booking: what an earlier one of the same call read is forgotten (what is held next is read anew), and one whose id is there already is stopped: a form
    /// sent twice, also at the same moment (the second waits here for the first).
    /// </summary>
    private async Task FreshAsync(Payment payment, Guid? chosen, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        if (chosen is null || chosen == Guid.Empty)
        {
            return;
        }

        await _ledger.HoldNameAsync("payment:" + payment.AppId.ToString("N"), ct);
        if (await Db.Payment.AsNoTracking().AnyAsync(p => p.AppId == payment.AppId, ct))
        {
            throw new BizException("id_taken", "payments.Error.AlreadyBooked");
        }
    }

    private static List<AllocationInput> Checked(IReadOnlyList<AllocationInput>? allocations)
    {
        var all = (allocations ?? []).ToList();
        if (all.Count > MaxAllocations || all.Select(a => a.ItemId).Distinct().Count() != all.Count)
        {
            throw new BizException("invalid", "payments.Error.ItemTwice", MaxAllocations) { Field = nameof(PaymentInput.Allocations) };
        }

        return all.All(a => SettlementRules.IsAmount(a.Amount) && (a.Discount == 0m || SettlementRules.IsAmount(a.Discount))) ? all : throw InvalidAmount();
    }

    /// <summary>The invoices to hold for a booking on <paramref name="itemIds"/>; an unknown item or one of another company is not found.</summary>
    private async Task<List<Guid>> InvoicesOfAsync(IEnumerable<Guid> itemIds, CancellationToken ct)
    {
        var ids = itemIds.Distinct().ToList();
        var found = await Db.OpenItem.AsNoTracking().Where(i => ids.Contains(i.AppId)).Select(i => i.CounterOfAppId ?? i.DocumentAppId).ToListAsync(ct);
        Db.ChangeTracker.Clear();
        return found.Count == ids.Count ? found : throw ItemNotFound();
    }

    private static OpenItem ItemOf(List<ItemFamily> families, Guid id) => families.SelectMany(f => f.Items).FirstOrDefault(i => i.AppId == id) ?? throw ItemNotFound();

    private static Dictionary<Guid, OpenItem> ItemsOf(List<ItemFamily> families, List<AllocationInput> allocations) => allocations.ToDictionary(a => a.ItemId, a => ItemOf(families, a.ItemId));

    /// <summary>The payment a booking uses, held and read anew.</summary>
    private async Task<Payment> HeldAsync(long id, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        await _ledger.HoldPaymentsAsync([id], ct);
        return await Db.Payment.SingleAsync(p => p.Id == id, ct);
    }

    private async Task<Payment> PaymentAsync(Guid id, CancellationToken ct) =>
        await Db.Payment.AsNoTracking().FirstOrDefaultAsync(p => p.AppId == id, ct) ?? throw new BizException("not_found", "payments.Error.NotFound");

    /// <summary>The booking that took <paramref name="payment"/> back; null while it stands.</summary>
    private async Task<Guid?> ReversalOfAsync(long payment, CancellationToken ct) =>
        await Db.Payment.AsNoTracking().Where(p => p.ReversesId == payment).Select(p => (Guid?)p.AppId).FirstOrDefaultAsync(ct);

    private static void From(Payment payment, Payment origin)
    {
        payment.Currency = origin.Currency;
        payment.ContactAppId = origin.ContactAppId;
        payment.ContactNumber = origin.ContactNumber;
        payment.ContactName = origin.ContactName;
        payment.OriginId = origin.Id;
        payment.Reference ??= origin.Reference;
    }

    private static void Of(Payment payment, OpenItem item)
    {
        payment.ContactAppId = item.ContactAppId;
        payment.ContactNumber = item.ContactNumber;
        payment.ContactName = item.ContactName;
    }

    /// <summary>The items of one booking belong to one contact (the one said, if any) and have one currency.</summary>
    private static void CheckTogether(IReadOnlyList<OpenItem> items, Guid? contact)
    {
        if (items.Count > 0 && (items.Any(i => i.ContactAppId != items[0].ContactAppId) || (contact is not null && items[0].ContactAppId != contact)))
        {
            throw ContactMismatch();
        }

        if (items.Any(i => i.Currency != items[0].Currency))
        {
            throw CurrencyMismatch();
        }
    }

    private void CheckOpen(OpenItem item, decimal amount)
    {
        if (item.Open <= 0m)
        {
            throw NothingOpen(item);
        }

        if (!SettlementRules.IsAmount(amount))
        {
            throw InvalidAmount();
        }

        if (!SettlementRules.Fits(item.Open, amount))
        {
            throw ExceedsOpen(item);
        }
    }

    private void CheckCredit(OpenItem item, decimal amount)
    {
        if (item.Open >= 0m)
        {
            throw At(item, "no_credit", "payments.Error.NoCredit");
        }

        if (!SettlementRules.IsAmount(amount))
        {
            throw InvalidAmount();
        }

        if (!SettlementRules.Fits(item.Open, amount))
        {
            throw ExceedsOpen(item);
        }
    }

    /// <summary>The key of a method the company offers; null for none.</summary>
    private async Task<string?> MethodAsync(string? method, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(method))
        {
            return null;
        }

        return (await _lookups.ValuesAsync(PaymentsNames.MethodLookup, ct: ct)).Any(v => v.Key == method)
            ? method
            : throw new BizException("unknown_method", "payments.Error.UnknownMethod") { Field = nameof(PaymentInput.Method) };
    }

    private async Task<string> CompanyCurrencyAsync(CancellationToken ct) => (await _scope.Service<ICompanyReader>().CurrentAsync(ct)).Currency;

    private static string? Currency(string? code) => string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();

    private string Money(decimal amount, string currency) => PaymentText.Money(amount, currency, _scope.Actor.Language);

    private BizException ExceedsOpen(OpenItem item) => At(item, "exceeds_open", "payments.Error.ExceedsOpen", nameof(AllocationInput.Amount), Math.Abs(item.Open));

    private BizException NothingOpen(OpenItem item) => At(item, "nothing_open", "payments.Error.NothingOpen");

    /// <summary>
    /// What is refused at <paramref name="item"/>: with its number and <paramref name="amount"/> for whoever may read invoices, else with the same code and a text that says
    /// neither (<c>….Plain</c>).
    /// </summary>
    private BizException At(OpenItem item, string code, string text, string? field = null, decimal? amount = null)
    {
        object[] args = !_scope.SeesInvoices ? [] : amount is { } value ? [item.DocumentNumber ?? string.Empty, Money(value, item.Currency)] : [item.DocumentNumber ?? string.Empty];
        return new BizException(code, _scope.SeesInvoices ? text : text + ".Plain", args) { Field = field };
    }

    private static BizException InvalidAmount() => new("invalid_amount", "payments.Error.InvalidAmount") { Field = nameof(PaymentInput.Amount) };

    private static BizException ItemNotFound() => new("item_not_found", "payments.Error.ItemNotFound");

    private static BizException ContactMismatch() => new("contact_mismatch", "payments.Error.ContactMismatch");

    private static BizException CurrencyMismatch() => new("currency_mismatch", "payments.Error.CurrencyMismatch");

    // ------------------------------------------------------------------------------------------------------------- bookings as the pages see them

    private async Task<List<Payment>> LoadAsync(
        System.Linq.Expressions.Expression<Func<Payment, bool>> which, CancellationToken ct, Func<IQueryable<Payment>, IQueryable<Payment>>? cut = null)
    {
        var query = Db.Payment.AsNoTracking().Where(which);
        return await (cut?.Invoke(query) ?? query).Include(p => p.Reverses).Include(p => p.Origin).Include(p => p.DunningNotice).Include(p => p.Allocations.OrderBy(a => a.Id)).ThenInclude(a => a.OpenItem).AsSplitQuery().ToListAsync(ct);
    }

    /// <summary>The bookings of <paramref name="which"/> with everything the read contract says of them.</summary>
    internal Task<IReadOnlyList<ReceivedPaymentDto>> ReceivedAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        ReceivedAsync(p => p.PaymentDate >= from && p.PaymentDate <= to && p.Kind != PaymentKind.Opening, ct);

    /// <summary>The bookings that name one of <paramref name="documents"/>.</summary>
    internal Task<IReadOnlyList<ReceivedPaymentDto>> ReceivedAsync(IReadOnlyCollection<Guid> documents, CancellationToken ct) =>
        ReceivedAsync(p => p.Kind != PaymentKind.Opening && p.Allocations.Any(a => documents.Contains(a.OpenItem.DocumentAppId)), ct);

    private async Task<IReadOnlyList<ReceivedPaymentDto>> ReceivedAsync(System.Linq.Expressions.Expression<Func<Payment, bool>> which, CancellationToken ct) =>
        [.. (await LoadAsync(which, ct)).OrderBy(p => p.Id).Select(p => PaymentMap.ToEvent(p, p.Reverses?.AppId, p.Origin?.AppId))];

    private async Task<List<PaymentDto>> ToDtosAsync(List<Payment> payments, CancellationToken ct)
    {
        var ids = payments.Select(p => p.Id).ToList();
        var allocations = payments.SelectMany(p => p.Allocations).Select(a => a.Id).ToList();

        // taken back as a whole, or everything it did went with its payment or with the cancelled invoice
        var reversals = await Db.Payment.AsNoTracking().Where(p => p.ReversesId != null && ids.Contains(p.ReversesId.Value)).ToDictionaryAsync(p => p.ReversesId!.Value, p => p.AppId, ct);
        var gone = await Db.Allocation.AsNoTracking().Where(a => a.ReversesId != null && allocations.Contains(a.ReversesId.Value))
            .Select(a => new { Id = a.ReversesId!.Value, By = a.Payment.AppId }).ToDictionaryAsync(a => a.Id, a => a.By, ct);
        var methods = (await _lookups.ValuesAsync(PaymentsNames.MethodLookup, true, ct)).ToDictionary(v => v.Key, v => v.Label, StringComparer.Ordinal);
        return [.. payments.Select(p =>
        {
            Guid? reversedBy = reversals.TryGetValue(p.Id, out var reversal) ? reversal
                : p.Amount == 0m && p.Allocations.Count > 0 && p.Allocations.All(a => gone.ContainsKey(a.Id)) ? gone[p.Allocations[0].Id]
                : null;
            return new PaymentDto
            {
                Id = p.AppId,
                Revision = p.Revision,
                Kind = p.Kind,
                Date = p.PaymentDate,
                PaidOn = p.PaidOn,
                Amount = p.Amount,
                Fee = p.Fee,
                NoticeId = _scope.SeesInvoices ? p.DunningNotice?.AppId : null,
                NoticeNumber = _scope.SeesInvoices ? p.DunningNotice?.Number : null,
                Currency = p.Currency,
                Method = p.Method,
                MethodName = p.Method is null ? null : methods.GetValueOrDefault(p.Method, p.Method),
                Reference = p.Reference,
                Reason = p.Reason,
                ContactAppId = p.ContactAppId,
                ContactName = _scope.SeesContacts ? p.ContactName : null,
                Unallocated = p.Unallocated,
                ReversesId = p.Reverses?.AppId,
                ReversedById = reversedBy,
                OriginId = p.Origin?.AppId,
                Source = p.Source,
                CanReverse = p.ReversesId is null && reversedBy is null && p.Kind != PaymentKind.Cancellation
                    && _scope.Actor.Has(p.Kind == PaymentKind.WriteOff ? PaymentsModule.Manage : PaymentsModule.Record),
                Allocations = _scope.SeesInvoices ? PaymentMap.Allocations(p) : [],
            };
        })];
    }
}
