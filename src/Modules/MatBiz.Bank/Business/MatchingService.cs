using MatBiz.Bank.Data;
using MatBiz.Bank.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Banking;
using MatBiz.Domain.Payments;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatBiz.Bank.Business;

/// <summary>
/// The movements and what they pay (E-06): suggestions, assigning, taking back, setting aside, and booking what is clear without asking. The bookings themselves are made
/// by the modules that own the invoices (<see cref="IPaymentBooking"/>, <see cref="IPayablesBooking"/>) with their rules and rights.
/// </summary>
/// <remarks>
/// A movement and its bookings live in two databases of two modules, so no transaction holds both. The order makes it safe: whoever changes a movement holds it
/// (<see cref="BankScope.HoldAsync"/>); first the allocation is saved without a payment, then the payment is booked under the name of the allocation, then both are tied.
/// After a crash in between the next one who holds the movement books again under the same name, gets the same payment, and ties it (<see cref="HealAsync"/>).
/// </remarks>
public sealed class MatchingService
{
    /// <summary>The most invoices one call assigns.</summary>
    public const int MaxAllocations = 200;

    /// <summary>The suggestions whose cash discount is looked up, the best ones.</summary>
    private const int Detailed = 10;

    /// <summary>The way money comes and goes at a bank (value lists <c>payments.method</c>, <c>purchasing.paymentMethod</c>).</summary>
    private const string Method = "transfer";

    private const int ReferenceLength = 300;

    private readonly BankScope _scope;
    private readonly BankItems _items;
    private readonly ILogger<MatchingService> _logger;

    internal MatchingService(BankScope scope, BankItems items, ILogger<MatchingService> logger)
    {
        _scope = scope;
        _items = items;
        _logger = logger;
    }

    private BankDbContext Db => _scope.Db;

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What the list of movements offers.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default)
    {
        _scope.Actor.Demand(BankRights.Read);
        var accounts = await Db.BankAccount.AsNoTracking().OrderByDescending(a => a.IsActive).ThenBy(a => a.Id).Select(a => new { a.AppId, a.Name }).ToListAsync(ct);
        return TransactionList.Definition(_scope.Actor.Language, [.. accounts.Select(a => (a.AppId, a.Name))]);
    }

    /// <summary>A page of the movements, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<BankTransactionDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Actor.Demand(BankRights.Read);
        if (_scope.Actor.CompanyId is null)
        {
            return new PageResult<BankTransactionDto>([], 0, 0, 1, TransactionList.PageSize);
        }

        var page = await ListRunner.RunAsync(Db.BankTransaction.AsNoTracking(), request, TransactionList.Spec(request.Filters.GetValueOrDefault(TransactionList.AccountFilter)), t => t.Id, ct);
        var ids = page.Items;
        var rows = (await Loaded().Where(t => ids.Contains(t.Id)).ToListAsync(ct)).ToDictionary(t => t.Id);
        return new PageResult<BankTransactionDto>([.. ids.Where(rows.ContainsKey).Select(id => ToDto(rows[id]))], page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>Every movement of a request, page after page (the export).</summary>
    internal async IAsyncEnumerable<BankTransactionDto> AllAsync(ListRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        _scope.Actor.Demand(BankRights.Read);
        if (_scope.Actor.CompanyId is null)
        {
            yield break;
        }

        var spec = TransactionList.Spec(request.Filters.GetValueOrDefault(TransactionList.AccountFilter));
        foreach (var ids in (await ListRunner.AllAsync(Db.BankTransaction.AsNoTracking(), request, spec, t => t.Id).ToListAsync(ct)).Chunk(500))
        {
            var rows = (await Loaded().Where(t => ids.Contains(t.Id)).ToListAsync(ct)).ToDictionary(t => t.Id);
            foreach (var id in ids.Where(rows.ContainsKey))
            {
                yield return ToDto(rows[id]);
            }
        }
    }

    /// <summary>How many movements stand where, of one account or of all.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyDictionary<BankTransactionState, int>> CountsAsync(Guid? accountId = null, CancellationToken ct = default)
    {
        _scope.Actor.Demand(BankRights.Read);
        return await Db.BankTransaction.AsNoTracking().Where(t => accountId == null || t.BankAccount.AppId == accountId)
            .GroupBy(t => t.State).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
    }

    /// <summary>A movement with what it paid; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<BankTransactionDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Actor.Demand(BankRights.Read);
        return await Loaded().FirstOrDefaultAsync(t => t.AppId == id, ct) is { } row ? ToDto(row) : null;
    }

    /// <summary>The movements that paid a document, the newest first; none without the right to see such documents.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<BankTransactionDto>> OfDocumentAsync(BankItemKind kind, Guid documentId, CancellationToken ct = default)
    {
        _scope.Actor.Demand(BankRights.Read);
        return !_scope.Sees(kind)
            ? []
            : [.. (await Loaded().Where(t => t.Allocations.Any(a => a.DocumentId == documentId && a.ItemKind == kind && !a.TakenBack && a.PaymentId != null))
                .OrderByDescending(t => t.BookingDate).ThenByDescending(t => t.Id).ToListAsync(ct)).Select(ToDto)];
    }

    /// <summary>The movements whose counterparty or purpose has <paramref name="text"/> in it, the newest first (the search).</summary>
    internal async Task<IReadOnlyList<BankTransactionDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var found = await ListRunner.RunAsync(Db.BankTransaction.AsNoTracking(), new ListRequest { Search = text, PageSize = Math.Clamp(max, 1, 50) }, TransactionList.Spec(null), t => t.Id, ct);
        var ids = found.Items;
        return [.. (await Loaded().Where(t => ids.Contains(t.Id)).ToListAsync(ct)).OrderByDescending(t => t.BookingDate).ThenByDescending(t => t.Id).Select(ToDto)];
    }

    // ------------------------------------------------------------------------------------------------------------- suggestions

    /// <summary>
    /// What a movement could pay, the best first, each with its reasons. With <paramref name="all"/> every other open item follows without points, so that a person can
    /// choose any; <paramref name="search"/> narrows them by number and name. Only what the one who acts may see is there.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<BankMatchDto>> CandidatesAsync(Guid id, bool all = false, string? search = null, CancellationToken ct = default)
    {
        _scope.Demand(BankRights.Read);
        var row = await Db.BankTransaction.AsNoTracking().FirstOrDefaultAsync(t => t.AppId == id, ct) ?? throw NotFound();
        var rest = Math.Abs(row.Amount) - row.Assigned;
        if (row.State != BankTransactionState.Open || rest <= 0m)
        {
            return [];
        }

        var items = await _items.OpenAsync(row.Amount > 0m, ct);
        var partners = await _items.PartnersAsync(items, [row.CounterpartyIban], learned: true, ct);
        var payment = new PaymentInfo(rest, row.BookingDate, row.CounterpartyName, row.CounterpartyIban, Said(row));
        var matches = PaymentMatcher.Candidates(payment, BankItems.Matchable(items.Where(i => i.Currency == row.Currency), partners))

            // an item in another currency is only named: its amount says nothing about this one
            .Concat(PaymentMatcher.Candidates(payment with { Amount = 0m }, BankItems.Matchable(items.Where(i => i.Currency != row.Currency), partners)))
            .ToDictionary(m => m.Item.Id);
        var chosen = items.Where(i => matches.ContainsKey(i.ItemId)).OrderByDescending(i => matches[i.ItemId].Score).ThenBy(i => Math.Abs(i.Date.DayNumber - row.BookingDate.DayNumber)).ToList();
        var result = new List<BankMatchDto>();
        foreach (var item in chosen)
        {
            SettlementTarget? target = null;
            SettlementShare? share = null;
            if (item.Currency == row.Currency)
            {
                target = result.Count < Detailed ? await _items.TargetAsync(item, row.BookingDate, ct) : new SettlementTarget(item.Open);
                share = SettlementRules.Spread(rest, [target]).Shares[0];
            }

            result.Add(_items.ToDto(item, row.Currency, matches[item.ItemId], target, share));
        }

        if (all)
        {
            result.AddRange(items.Where(i => !matches.ContainsKey(i.ItemId)).OrderBy(i => i.Due ?? i.Date).ThenBy(i => i.Number, StringComparer.Ordinal).Select(i => _items.ToDto(i, row.Currency, null)));
        }

        return string.IsNullOrWhiteSpace(search)
            ? result
            : [.. result.Where(m => new[] { m.DocumentNumber, m.ExternalNumber, m.PartnerName }.Any(t => t?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) == true))];
    }

    /// <summary>
    /// What the rest of a movement would settle of the chosen items, the oldest due first, with the cash discount they allow on the day of the movement. Nothing is booked, and
    /// a cash discount counts only when a person passes it on.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>item_not_found</c>, <c>currency_mismatch</c>, <c>already_matched</c>, <c>ignored</c>, <c>required</c>.</exception>
    public async Task<BankProposalDto> ProposeAsync(Guid id, IReadOnlyCollection<Guid> itemIds, bool discount = true, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        _scope.Demand(BankRights.Read);
        var row = await Db.BankTransaction.AsNoTracking().FirstOrDefaultAsync(t => t.AppId == id, ct) ?? throw NotFound();
        CheckOpen(row);
        if (itemIds.Count == 0)
        {
            throw new BizException("required", "bank.Error.ChooseItem") { Field = "Items" };
        }

        var wanted = itemIds.ToHashSet();
        var items = (await _items.OpenAsync(row.Amount > 0m, ct)).Where(i => wanted.Contains(i.ItemId)).OrderBy(i => i.Due ?? i.Date).ThenBy(i => i.Date).ThenBy(i => i.Number, StringComparer.Ordinal).ToList();
        if (items.Count != wanted.Count || wanted.Count > MaxAllocations)
        {
            throw ItemNotFound();
        }

        if (items.Exists(i => i.Currency != row.Currency))
        {
            throw CurrencyMismatch();
        }

        var targets = new List<SettlementTarget>();
        foreach (var item in items)
        {
            targets.Add(await _items.TargetAsync(item, row.BookingDate, ct));
        }

        var (shares, rest) = SettlementRules.Spread(Math.Abs(row.Amount) - row.Assigned, discount ? targets : [.. targets.Select(t => t with { Discount = 0m, Printed = null })]);
        return new BankProposalDto(
            [.. items.Select((item, i) => _items.ToDto(item, row.Currency, null, targets[i], shares[i]))],
            rest,
            rest > 0m && items.TrueForAll(i => i.Kind == BankItemKind.Invoice && i.ContactId is not null) && items.Select(i => i.ContactId).Distinct().Count() == 1) { BookedOn = (await DaysAsync(row, ct)).PaidOn is null ? null : await _scope.TodayAsync(ct) };
    }

    /// <summary>
    /// The days of a payment for a movement (S-03): the day of the movement, or today when its month is closed. Then the day of the movement stays the day it was paid: cash discount goes by it, the books by
    /// the other one.
    /// </summary>
    private async Task<(DateOnly Date, DateOnly? PaidOn)> DaysAsync(BankTransaction row, CancellationToken ct) =>
        await _scope.Service<IPeriodLocks>().IsLockedAsync(row.BookingDate, ct) ? (await _scope.TodayAsync(ct), row.BookingDate) : (row.BookingDate, null);

    // ------------------------------------------------------------------------------------------------------------- assigning

    /// <summary>
    /// Assigns a movement: each part becomes a payment at its invoice, dated on the day of the movement, or on today when its month is closed (it keeps that day as the one it was paid). The parts may be less than the movement, then the rest stays open;
    /// never more. A call that comes twice with the same ids assigns once. When the module of an invoice refuses a part, that part and the ones after it are not assigned, the ones
    /// before it stay.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>required</c>, <c>invalid_amount</c>, <c>already_matched</c>, <c>ignored</c>, <c>exceeds_movement</c>, <c>item_not_found</c>, <c>exceeds_open</c>,
    /// <c>currency_mismatch</c>, <c>id_taken</c>, <c>busy</c>, and what the modules <c>payments</c> and <c>purchasing</c> refuse (<c>period_locked</c>, <c>discount_late</c> …).
    /// </exception>
    public async Task<BankTransactionDto> AssignAsync(Guid id, IReadOnlyList<BankAllocationInput> allocations, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(allocations);
        _scope.Demand(BankRights.Match);
        Check(allocations);
        await using (await _scope.HoldAsync(id, ct))
        {
            var row = await HeldAsync(id, ct);
            await AssignAsync(row, allocations, automatic: false, ct);
        }

        return (await FindSavedAsync(id, ct))!;
    }

    /// <summary>
    /// Takes assignments of a movement back, one or all: the payments are reversed, the invoices are open again, and so is the movement. What was taken back already stays so.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>nothing_assigned</c>, <c>too_long</c>, <c>busy</c>, and what the modules refuse.</exception>
    public async Task<BankTransactionDto> UnassignAsync(Guid id, Guid? allocationId = null, string? reason = null, CancellationToken ct = default)
    {
        _scope.Demand(BankRights.Match);
        var why = BankText.Clean(reason, BankAllocation.ReasonLength, "Reason") ?? Text.In(_scope.Actor.Language, "bank.Unassign.Default");
        await using (await _scope.HoldAsync(id, ct))
        {
            var row = await HeldAsync(id, ct);
            var chosen = row.Allocations.Where(a => allocationId is null ? !a.TakenBack : a.AppId == allocationId).OrderByDescending(a => a.Id).ToList();
            if (chosen.Count == 0 && (allocationId is not null || row.Allocations.Count == 0))
            {
                throw new BizException("nothing_assigned", "bank.Error.NothingAssigned");
            }

            foreach (var kind in chosen.Where(a => !a.TakenBack).Select(a => a.ItemKind).Distinct())
            {
                _scope.DemandBooking(kind);
            }

            foreach (var allocation in chosen.Where(a => !a.TakenBack))
            {
                // from here on the caller may go away: a reversal that is booked is told to the movement
                if (allocation.ItemKind == BankItemKind.Invoice)
                {
                    await _scope.Service<IPaymentBooking>().ReverseAsync(BankNames.PaymentSource, KeyOf(allocation), allocation.PaymentId!.Value, why, CancellationToken.None);
                }
                else
                {
                    await _scope.Service<IPayablesBooking>().ReverseAsync(allocation.PaymentId!.Value, why, CancellationToken.None);
                }

                await TakeBackAsync(row, allocation, why, CancellationToken.None);
            }
        }

        return (await FindSavedAsync(id, ct))!;
    }

    /// <summary>Sets a movement aside that belongs to no invoice; the note says why.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>required</c>, <c>too_long</c>, <c>already_matched</c>, <c>busy</c>.</exception>
    public async Task<BankTransactionDto> IgnoreAsync(Guid id, string? note, CancellationToken ct = default)
    {
        _scope.Demand(BankRights.Match);
        var why = BankText.Clean(note, BankTransaction.NoteLength, nameof(BankIgnoreInput.Note)) ?? throw new BizException("required", "bank.Error.NoteRequired") { Field = nameof(BankIgnoreInput.Note) };
        await using (await _scope.HoldAsync(id, ct))
        {
            var row = await HeldAsync(id, ct);
            if (row.State == BankTransactionState.Matched || row.Assigned != 0m)
            {
                throw AlreadyMatched();
            }

            (row.State, row.Note) = (BankTransactionState.Ignored, why);
            await Db.SaveChangesAsync(ct);
        }

        return (await FindSavedAsync(id, ct))!;
    }

    /// <summary>Brings a movement back that was set aside; an open one stays as it is.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>already_matched</c>, <c>busy</c>.</exception>
    public async Task<BankTransactionDto> ReopenAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(BankRights.Match);
        await using (await _scope.HoldAsync(id, ct))
        {
            var row = await HeldAsync(id, ct);
            if (row.State == BankTransactionState.Matched)
            {
                throw AlreadyMatched();
            }

            (row.State, row.Note) = (BankTransactionState.Open, null);
            await Db.SaveChangesAsync(ct);
        }

        return (await FindSavedAsync(id, ct))!;
    }

    /// <summary>
    /// Assigns what is clear: a movement goes to an invoice without asking only when the matcher is sure (<see cref="PaymentMatcher.Auto"/>), when it pays exactly what is open, in its
    /// currency. A cash discount, a credit note of a supplier, a movement somebody took back before and one that may be there twice (<see cref="BankTransactionDto.MaybeDuplicate"/>) wait
    /// for a person.
    /// </summary>
    /// <param name="ids">Only these movements; null for every open one.</param>
    /// <param name="accountId">Only this account; null for all.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<AutoMatchDto> AutoMatchAsync(IReadOnlyCollection<Guid>? ids = null, Guid? accountId = null, CancellationToken ct = default)
    {
        _scope.Demand(BankRights.Match);
        await HealAllAsync(ct);
        var open = Db.BankTransaction.AsNoTracking().Where(t => t.State == BankTransactionState.Open && t.Assigned == 0m && !t.MaybeTwice && !t.Allocations.Any());
        open = accountId is null ? open : open.Where(t => t.BankAccount.AppId == accountId);
        var rows = await (ids is null ? open : open.Where(t => ids.Contains(t.AppId)))
            .OrderBy(t => t.BookingDate).ThenBy(t => t.Id).ToListAsync(ct);
        var matched = 0;
        foreach (var incoming in new[] { true, false })
        {
            var kind = incoming ? BankItemKind.Invoice : BankItemKind.Incoming;
            var side = rows.Where(t => t.Amount > 0m == incoming).ToList();
            if (side.Count == 0 || !_scope.Books(kind))
            {
                continue;
            }

            var all = await _items.OpenAsync(incoming, ct);
            var partners = await _items.PartnersAsync(all, side.Select(t => t.CounterpartyIban), learned: false, ct);
            var byId = all.ToDictionary(i => i.ItemId);
            foreach (var currency in side.GroupBy(t => t.Currency))
            {
                var items = BankItems.Matchable(all.Where(i => i.Currency == currency.Key), partners);
                foreach (var row in currency)
                {
                    ct.ThrowIfCancellationRequested();
                    var match = PaymentMatcher.Auto(PaymentMatcher.Candidates(new PaymentInfo(row.Amount, row.BookingDate, row.CounterpartyName, row.CounterpartyIban, Said(row)), items));
                    if (match is null || !match.Reasons.Contains(MatchReason.ExactAmount) || byId[match.Item.Id].Kind != kind)
                    {
                        continue;
                    }

                    if (await AutoAssignAsync(row.AppId, new BankAllocationInput { Kind = kind, ItemId = match.Item.Id, Amount = Math.Abs(row.Amount) }, match.Score, ct))
                    {
                        matched++;
                    }

                    // paid now, or not as it looked: either way it is no candidate for the next one
                    items.Remove(match.Item.Id);
                }
            }
        }

        return new AutoMatchDto(rows.Count, matched);
    }

    /// <summary>A payment was taken back where it was booked and not here: the movement is open again.</summary>
    internal async Task FollowReversalAsync(BankItemKind kind, Guid paymentId, CancellationToken ct)
    {
        if (await Db.BankAllocation.AsNoTracking().Where(a => a.PaymentId == paymentId && !a.TakenBack && a.ItemKind == kind)
            .Select(a => new { a.AppId, Transaction = a.BankTransaction.AppId }).FirstOrDefaultAsync(ct) is not { } found)
        {
            return;
        }

        await using (await _scope.HoldAsync(found.Transaction, ct))
        {
            var row = await LoadHeldAsync(found.Transaction, ct);
            if (row?.Allocations.Find(a => a.AppId == found.AppId) is { TakenBack: false } allocation)
            {
                await TakeBackAsync(row, allocation, Text.In(_scope.Actor.Language, "bank.Unassign.Elsewhere"), ct);
            }
        }
    }

    /// <summary>
    /// Follows what was taken back while the module was off: then nobody told it. A movement that is held or refused stays as it is and is only written to the log, because
    /// an exception here would keep the module off.
    /// </summary>
    internal async Task CatchUpAsync(CancellationToken ct)
    {
        foreach (var kind in Enum.GetValues<BankItemKind>())
        {
            var standing = (await Db.BankAllocation.AsNoTracking().Where(a => a.ItemKind == kind && a.PaymentId != null && !a.TakenBack).Select(a => a.PaymentId!.Value).ToListAsync(ct)).ToHashSet();
            if (standing.Count == 0)
            {
                continue;
            }

            // a reversal has a day of its own, before or after the movement: the whole time is asked for
            var reversed = kind == BankItemKind.Invoice
                ? (await _scope.Service<IReceivablesReader>().PaymentsAsync(DateOnly.MinValue, DateOnly.MaxValue, ct)).Select(p => p.ReversesId)
                : (await _scope.Service<IPayablesReader>().PaymentsAsync(DateOnly.MinValue, DateOnly.MaxValue, ct)).Select(p => p.ReversesId);
            foreach (var payment in reversed.OfType<Guid>().Where(standing.Contains).ToList())
            {
                try
                {
                    await FollowReversalAsync(kind, payment, ct);
                }
                catch (BizException ex)
                {
                    _logger.LogWarning("The movement of the payment {Payment}, which was taken back, stays assigned: {Code}", payment, ex.Code);
                    Db.ChangeTracker.Clear();
                }
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------- the steps

    private async Task<bool> AutoAssignAsync(Guid id, BankAllocationInput input, int score, CancellationToken ct)
    {
        try
        {
            await using (await _scope.HoldAsync(id, ct))
            {
                var row = await HeldAsync(id, ct);
                if (row.State != BankTransactionState.Open || row.Allocations.Count > 0)
                {
                    return false;
                }

                await AssignAsync(row, [input], automatic: true, ct, score);
                return true;
            }
        }
        catch (BizException ex)
        {
            // a locked period, an invoice paid in the meantime: a person decides
            _logger.LogInformation("The movement {Movement} is not assigned by itself: {Code}", id, ex.Code);
            Db.ChangeTracker.Clear();
            return false;
        }
    }

    private async Task AssignAsync(BankTransaction row, IReadOnlyList<BankAllocationInput> wanted, bool automatic, CancellationToken ct, int? score = null)
    {
        // the same call again: what stands is there already
        var known = row.Allocations.ToDictionary(a => a.AppId);
        foreach (var input in wanted.Where(i => i.Id is { } key && known.ContainsKey(key)))
        {
            var before = known[input.Id!.Value];
            if (before.TakenBack || before.ItemId != input.ItemId || before.Amount != input.Amount || before.Discount != input.Discount || before.Credit != input.Credit)
            {
                throw IdTaken();
            }
        }

        var fresh = wanted.Where(i => i.Id is not { } key || !known.ContainsKey(key)).ToList();
        if (fresh.Count == 0)
        {
            return;
        }

        CheckOpen(row);
        foreach (var kind in fresh.Select(i => i.Kind).Distinct())
        {
            _scope.DemandBooking(kind);
        }

        if (row.Assigned + fresh.Sum(i => i.Amount + i.Credit) > Math.Abs(row.Amount))
        {
            throw new BizException("exceeds_movement", "bank.Error.ExceedsMovement", Money(Math.Abs(row.Amount) - row.Assigned, row.Currency)) { Field = nameof(BankAllocationInput.Amount) };
        }

        var items = (await _items.OpenAsync(row.Amount > 0m, ct)).ToDictionary(i => (i.Kind, i.ItemId));
        var added = new List<BankAllocation>();
        foreach (var input in fresh)
        {
            if (!items.TryGetValue((input.Kind, input.ItemId), out var item))
            {
                throw ItemNotFound();
            }

            if (item.Currency != row.Currency)
            {
                throw CurrencyMismatch();
            }

            if (input.Amount + input.Discount > item.Open)
            {
                throw new BizException("exceeds_open", "bank.Error.ExceedsOpen", item.ExternalNumber ?? item.Number ?? string.Empty, Money(item.Open, item.Currency)) { Field = nameof(BankAllocationInput.Amount) };
            }

            added.Add(new BankAllocation
            {
                AppId = input.Id ?? Guid.CreateVersion7(),
                BankTransaction = row,
                ItemKind = item.Kind,
                ItemId = item.ItemId,
                DocumentId = item.DocumentId,
                DocumentNumber = Cut(item.Number ?? item.ExternalNumber, BankAllocation.NumberLength),
                ContactId = item.ContactId,
                Amount = input.Amount,
                Discount = input.Discount,
                Credit = input.Credit,
            });
        }

        // first the allocations alone: their names are what the payments are booked under
        Db.AddRange(added);
        try
        {
            await Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            Db.ChangeTracker.Clear();
            throw IdTaken();
        }

        // from here on the caller may go away: a payment that is booked is told to the movement
        for (var i = 0; i < added.Count; i++)
        {
            try
            {
                await BookAsync(row, added[i], automatic, score, CancellationToken.None);
            }
            catch (BizException)
            {
                await DropAsync(added.Skip(i), CancellationToken.None);
                throw;
            }
        }
    }

    /// <summary>
    /// Books an allocation under its name and ties the payment to it. The first call books, every other one with the same allocation gets the same payment.
    /// </summary>
    private async Task BookAsync(BankTransaction row, BankAllocation allocation, bool automatic, int? score, CancellationToken ct)
    {
        var reference = Cut(string.IsNullOrWhiteSpace(row.Purpose) ? row.CounterpartyName : row.Purpose, ReferenceLength);
        var (date, paidOn) = await DaysAsync(row, ct);
        var (payment, takenBack) = await WithMethodAsync(async method =>
        {
            if (allocation.ItemKind == BankItemKind.Invoice)
            {
                var booked = await _scope.Service<IPaymentBooking>().RecordAsync(BankNames.PaymentSource, KeyOf(allocation), new PaymentInput
                {
                    Date = date, PaidOn = paidOn, Amount = allocation.Amount + allocation.Credit, Currency = row.Currency, Method = method, Reference = reference,
                    Allocations = [new AllocationInput(allocation.ItemId, allocation.Amount, allocation.Discount)],
                }, ct);
                return (booked.Id, booked.ReversedById is not null);
            }

            var payables = _scope.Service<IPayablesBooking>();
            var paid = await payables.PayAsync(BankNames.PaymentSource, allocation.DocumentId, new SupplierPaymentInput
            {
                Id = allocation.AppId, Date = date, PaidOn = paidOn, Amount = allocation.Amount, CashDiscount = allocation.Discount, Method = method, Reference = reference,
            }, ct);
            if (paid.ReversedById is null && paid.Amount > 0m == row.Amount > 0m)
            {
                // the invoice turned into a credit in the meantime: money that went out never counts as money that came back
                await payables.ReverseAsync(paid.Id, Text.In(_scope.Actor.Language, "bank.Unassign.Default"), ct);
                throw ItemNotFound();
            }

            return (paid.Id, paid.ReversedById is not null);
        });

        allocation.PaymentId = payment;
        allocation.TakenBack = takenBack;
        Settle(row);
        if (!takenBack)
        {
            (row.MatchedAutomatically, row.MatchScore) = (automatic, score);
            Db.Publish(BankEvents.TransactionMatched, 1, ToEvent(row));
        }

        await Db.SaveChangesAsync(ct);
    }

    /// <summary>A company may have thrown the method "transfer" out of its list: then the payment has none.</summary>
    private static async Task<(Guid Payment, bool TakenBack)> WithMethodAsync(Func<string?, Task<(Guid, bool)>> book)
    {
        try
        {
            return await book(Method);
        }
        catch (BizException ex) when (ex.Code == "unknown_method")
        {
            return await book(null);
        }
    }

    private async Task TakeBackAsync(BankTransaction row, BankAllocation allocation, string? reason, CancellationToken ct)
    {
        (allocation.TakenBack, allocation.Reason) = (true, Cut(reason, BankAllocation.ReasonLength));
        Settle(row);
        if (row.Assigned == 0m)
        {
            (row.MatchedAutomatically, row.MatchScore) = (false, null);
        }

        Db.Publish(BankEvents.TransactionUnmatched, 1, ToEvent(row));
        await Db.SaveChangesAsync(ct);
    }

    /// <summary>Works out what is assigned and where the movement stands: only what is booked and not taken back counts.</summary>
    private static void Settle(BankTransaction row)
    {
        row.Assigned = row.Allocations.Where(Stands).Sum(a => a.Amount + a.Credit);
        if (row.State != BankTransactionState.Ignored)
        {
            row.State = row.Assigned == Math.Abs(row.Amount) ? BankTransactionState.Matched : BankTransactionState.Open;
        }
    }

    private static bool Stands(BankAllocation allocation) => allocation is { PaymentId: not null, TakenBack: false };

    /// <summary>
    /// Finishes what a crash left behind: an allocation without a payment is booked again under its name. When the module refuses it now, there is no payment under that name, and
    /// the allocation goes; when it does not answer because of a right, it stays for somebody who has it.
    /// </summary>
    private async Task<BankTransaction> HealAsync(BankTransaction row, CancellationToken ct)
    {
        while (row.Allocations.Find(a => a.PaymentId is null && !a.TakenBack) is { } pending)
        {
            _scope.DemandBooking(pending.ItemKind);
            try
            {
                await BookAsync(row, pending, automatic: false, score: null, ct);
            }
            catch (BizException ex) when (ex.Code is not ("module_off" or "forbidden" or "no_company"))
            {
                _logger.LogInformation("The unfinished assignment {Allocation} is dropped: {Code}", pending.AppId, ex.Code);
                await DropAsync([pending], ct);
                row = await LoadHeldAsync(row.AppId, ct) ?? throw NotFound();
            }
        }

        return row;
    }

    private async Task HealAllAsync(CancellationToken ct)
    {
        foreach (var id in await Db.BankAllocation.AsNoTracking().Where(a => a.PaymentId == null && !a.TakenBack).Select(a => a.BankTransaction.AppId).Distinct().Take(100).ToListAsync(ct))
        {
            try
            {
                await using (await _scope.HoldAsync(id, ct))
                {
                    await HeldAsync(id, ct);
                }
            }
            catch (BizException ex)
            {
                _logger.LogInformation("The movement {Movement} stays unfinished: {Code}", id, ex.Code);
            }
        }
    }

    /// <summary>Removes allocations nothing was booked for: they never counted and their names are free again. What was loaded before is out of date then.</summary>
    private async Task DropAsync(IEnumerable<BankAllocation> allocations, CancellationToken ct)
    {
        foreach (var allocation in allocations.ToList())
        {
            await Db.BankAllocation.Where(a => a.Id == allocation.Id && a.PaymentId == null).ExecuteDeleteAsync(ct);
        }

        Db.ChangeTracker.Clear();
    }

    /// <summary>The movement as it stands now that it is held, with nothing unfinished.</summary>
    private async Task<BankTransaction> HeldAsync(Guid id, CancellationToken ct)
    {
        var row = await LoadHeldAsync(id, ct) ?? throw NotFound();
        return await HealAsync(row, ct);
    }

    private async Task<BankTransaction?> LoadHeldAsync(Guid id, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        return await Db.BankTransaction.Include(t => t.BankAccount).Include(t => t.Allocations).FirstOrDefaultAsync(t => t.AppId == id, ct);
    }

    // ------------------------------------------------------------------------------------------------------------- small things

    private static void Check(IReadOnlyList<BankAllocationInput> allocations)
    {
        if (allocations.Count == 0)
        {
            throw new BizException("required", "bank.Error.ChooseItem") { Field = "Items" };
        }

        if (allocations.Count > MaxAllocations || allocations.Any(a => a is null))
        {
            throw new BizException("too_many", "bank.Error.TooMany", MaxAllocations);
        }

        if (allocations.Any(a => !SettlementRules.IsAmount(a.Amount) || (a.Discount != 0m && !SettlementRules.IsAmount(a.Discount)) || (a.Credit != 0m && !SettlementRules.IsAmount(a.Credit))
            || !Enum.IsDefined(a.Kind) || (a.Credit != 0m && a.Kind != BankItemKind.Invoice)))
        {
            throw new BizException("invalid_amount", "bank.Error.InvalidAmount") { Field = nameof(BankAllocationInput.Amount) };
        }

        if (allocations.GroupBy(a => (a.Kind, a.ItemId)).Any(g => g.Count() > 1) || allocations.Where(a => a.Id is not null).GroupBy(a => a.Id).Any(g => g.Count() > 1))
        {
            throw new BizException("item_twice", "bank.Error.ItemTwice");
        }

        if (allocations.Any(a => a.Id == Guid.Empty))
        {
            throw IdTaken();
        }
    }

    private static void CheckOpen(BankTransaction row)
    {
        if (row.State == BankTransactionState.Matched)
        {
            throw AlreadyMatched();
        }

        if (row.State == BankTransactionState.Ignored)
        {
            throw new BizException("ignored", "bank.Error.Ignored");
        }
    }

    /// <summary>What the payer wrote: the purpose, and the end-to-end reference, where many programs put the number of the invoice.</summary>
    private static string? Said(BankTransaction row) => row.EndToEndId is null ? row.Purpose : row.Purpose + " " + row.EndToEndId;

    private static string KeyOf(BankAllocation allocation) => allocation.AppId.ToString("D");

    private static string? Cut(string? text, int length)
    {
        if (text is null || text.Length <= length)
        {
            return text;
        }

        return text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
    }

    private string Money(decimal amount, string currency) => BankText.Money(amount, currency, _scope.Actor.Language);

    private IQueryable<BankTransaction> Loaded() => Db.BankTransaction.AsNoTracking().Include(t => t.BankAccount).Include(t => t.Allocations);

    private async Task<BankTransactionDto?> FindSavedAsync(Guid id, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        return await Loaded().FirstOrDefaultAsync(t => t.AppId == id, ct) is { } row ? ToDto(row) : null;
    }

    private BankTransactionDto ToDto(BankTransaction t) => new()
    {
        Id = t.AppId,
        Revision = t.Revision,
        AccountId = t.BankAccount.AppId,
        AccountName = t.BankAccount.Name,
        BookingDate = t.BookingDate,
        ValueDate = t.ValueDate,
        Amount = t.Amount,
        Currency = t.Currency,
        CounterpartyName = t.CounterpartyName,
        CounterpartyIban = t.CounterpartyIban,
        Purpose = t.Purpose,
        EndToEndId = t.EndToEndId,
        State = t.State,
        Assigned = t.Assigned,
        Rest = Math.Abs(t.Amount) - t.Assigned,
        MaybeDuplicate = t is { MaybeTwice: true, State: BankTransactionState.Open, Assigned: 0m },
        MatchedAutomatically = t.MatchedAutomatically,
        MatchScore = t.MatchScore,
        Note = t.Note,
        Allocations = [.. t.Allocations.OrderBy(a => a.TakenBack).ThenByDescending(a => a.Id).Select(a => new BankAllocationDto
        {
            Id = a.AppId, Kind = a.ItemKind, DocumentId = _scope.Sees(a.ItemKind) ? a.DocumentId : null, DocumentNumber = _scope.Sees(a.ItemKind) ? a.DocumentNumber : null,
            Amount = a.Amount, Discount = a.Discount, Credit = a.Credit, PaymentId = a.PaymentId, TakenBack = a.TakenBack,
        })],
    };

    private static BankTransactionEvent ToEvent(BankTransaction t) => new()
    {
        TransactionId = t.AppId, AccountId = t.BankAccount.AppId, BookingDate = t.BookingDate, Amount = t.Amount, Currency = t.Currency, State = t.State, Assigned = t.Assigned,
        Automatic = t.MatchedAutomatically,
        Allocations = [.. t.Allocations.Where(Stands).Select(a => new BankTransactionEventAllocation(a.ItemKind, a.DocumentId, a.DocumentNumber, a.Amount + a.Credit, a.PaymentId))],
    };

    private static BizException NotFound() => new("not_found", "bank.Error.NotFound");

    private static BizException ItemNotFound() => new("item_not_found", "bank.Error.ItemNotFound");

    private static BizException CurrencyMismatch() => new("currency_mismatch", "bank.Error.CurrencyMismatch");

    private static BizException AlreadyMatched() => new("already_matched", "bank.Error.AlreadyMatched");

    private static BizException IdTaken() => new("id_taken", "bank.Error.IdTaken");
}
