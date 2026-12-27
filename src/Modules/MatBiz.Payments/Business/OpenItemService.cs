using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Payments.Data;
using MatBiz.Payments.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Payments.Business;

/// <summary>
/// What the contacts still owe and what the company owes them (V-10). The amounts are those of invoices, so every call needs <see cref="PaymentsModule.Read"/> and
/// the right to read invoices; the names of contacts are there only with the right to read contacts. Blocks need <see cref="PaymentsModule.Manage"/>.
/// </summary>
public sealed class OpenItemService
{
    /// <summary>The right of the module invoicing every call needs beside <see cref="PaymentsModule.Read"/>.</summary>
    public const string ReadInvoices = PaymentScope.ReadInvoices;

    private readonly PaymentScope _scope;
    private readonly ItemLedger _ledger;

    internal OpenItemService(PaymentScope scope, ItemLedger ledger)
    {
        _scope = scope;
        _ledger = ledger;
    }

    private PaymentsDbContext Db => _scope.Db;

    /// <summary>Whether the one who acts may see open items.</summary>
    public bool MayRead => _scope.Actor.CompanyId is not null && _scope.Actor.Has(PaymentsModule.Read) && _scope.SeesInvoices;

    /// <summary>What the list offers.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public ListDefinitionDto ListDefinition((Guid Id, string Name)? contact = null)
    {
        Demand();
        return OpenItemList.Definition(_scope.Actor.Language, contact);
    }

    /// <summary>A page of the open items, the oldest due first; with the status "settled" those nothing is open of.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<OpenItemDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Demand();
        if (_scope.Actor.CompanyId is null)
        {
            return new PageResult<OpenItemDto>([], 0, 0, 1, OpenItemList.PageSize);
        }

        var today = await _scope.TodayAsync(ct);
        var page = await ListRunner.RunAsync(Base(request), request, Spec(request, today), i => i, ct);
        return new PageResult<OpenItemDto>(await _scope.ToDtosAsync(page.Items, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>Every item the request selects (the export).</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async IAsyncEnumerable<OpenItemDto> AllAsync(ListRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Demand();
        if (_scope.Actor.CompanyId is null)
        {
            yield break;
        }

        var today = await _scope.TodayAsync(ct);
        var items = await ListRunner.AllAsync(Base(request), request, Spec(request, today), i => i).ToListAsync(ct);
        foreach (var chunk in items.Chunk(500))
        {
            foreach (var item in await _scope.ToDtosAsync(chunk, ct))
            {
                yield return item;
            }
        }
    }

    /// <summary>What is open, per currency, and the counts of the fixed views; of one contact when named.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<OpenItemSummaryDto> SummaryAsync(Guid? contact = null, CancellationToken ct = default)
    {
        Demand();
        if (_scope.Actor.CompanyId is null)
        {
            return new OpenItemSummaryDto(0, 0, 0, []);
        }

        var today = await _scope.TodayAsync(ct);
        var items = await Db.OpenItem.AsNoTracking().Where(i => i.Open != 0m && (contact == null || i.ContactAppId == contact)).GroupBy(i => i.Currency).Select(g => new
        {
            Currency = g.Key,
            Count = g.Count(),
            Receivable = g.Sum(i => i.Open > 0m ? i.Open : 0m),
            Credit = g.Sum(i => i.Open < 0m ? -i.Open : 0m),
            Credits = g.Count(i => i.Open < 0m),
            Overdue = g.Sum(i => i.Open > 0m && i.DueDate < today ? i.Open : 0m),
            OverdueCount = g.Count(i => i.Open > 0m && i.DueDate < today),
        }).ToListAsync(ct);
        var rests = await Db.Payment.AsNoTracking().Where(p => p.Unallocated != 0m && (contact == null || p.ContactAppId == contact)).GroupBy(p => p.Currency)
            .Select(g => new { Currency = g.Key, Rest = g.Sum(p => p.Unallocated) }).ToDictionaryAsync(g => g.Currency, g => g.Rest, ct);
        var sums = items.OrderByDescending(s => s.Count).ThenBy(s => s.Currency, StringComparer.Ordinal)
            .Select(s => new OpenItemSumDto(s.Currency, s.Receivable, s.Overdue, s.Credit, rests.GetValueOrDefault(s.Currency), s.OverdueCount))
            .Concat(rests.Where(r => items.All(i => i.Currency != r.Key)).OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => new OpenItemSumDto(r.Key, 0m, 0m, 0m, r.Value, 0)));
        return new OpenItemSummaryDto(items.Sum(s => s.Count), items.Sum(s => s.OverdueCount), items.Sum(s => s.Credits), [.. sums]);
    }

    /// <summary>An item with everything booked on it and its family; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<OpenItemDetailDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        Demand();
        return await Db.OpenItem.AsNoTracking().FirstOrDefaultAsync(i => i.AppId == id, ct) is { } item ? await DetailAsync(item, ct) : null;
    }

    /// <summary>
    /// The item of an invoice or a credit note; opened now when it was issued a moment ago and its event did not arrive yet. Null for a draft and for what does not
    /// exist.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<OpenItemDetailDto?> ForDocumentAsync(Guid documentAppId, CancellationToken ct = default)
    {
        Demand();
        return _scope.Actor.CompanyId is not null && await _ledger.OfDocumentAsync(documentAppId, ct) is { } item ? await DetailAsync(item, ct) : null;
    }

    /// <summary>
    /// What one payment could settle: the invoices something is open of of a contact, or of the contact of <paramref name="itemId"/>, the oldest due first, all in one
    /// currency (that of the item, else <paramref name="currency"/>, else the one most of them have).
    /// </summary>
    /// <param name="contactId">The contact.</param>
    /// <param name="itemId">An item of the contact.</param>
    /// <param name="currency">The currency of the money there is: a rest, a credit.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<OpenItemDto>> PayableAsync(Guid? contactId, Guid? itemId = null, string? currency = null, CancellationToken ct = default)
    {
        Demand();
        var item = itemId is null ? null : await Db.OpenItem.AsNoTracking().FirstOrDefaultAsync(i => i.AppId == itemId, ct) ?? throw new BizException("not_found", "payments.Error.ItemNotFound");
        if (item is not null && item.ContactAppId is null)
        {
            return item.Open > 0m ? await _scope.ToDtosAsync([item], ct) : [];
        }

        var contact = item?.ContactAppId ?? contactId;
        var items = contact is null
            ? []
            : await Db.OpenItem.AsNoTracking().Where(i => i.ContactAppId == contact && i.Open > 0m)
                .OrderBy(i => i.DueDate ?? i.DocumentDate).ThenBy(i => i.DocumentDate).ThenBy(i => i.Id).ToListAsync(ct);
        currency = item?.Currency ?? currency ?? items.GroupBy(i => i.Currency).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault()?.Key;
        return await _scope.ToDtosAsync([.. items.Where(i => i.Currency == currency)], ct);
    }

    /// <summary>Blocks dunning for an item, or lifts the block.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>reason_required</c>, <c>too_long</c>, <c>until_past</c>.</exception>
    public async Task<OpenItemDetailDto> SetBlockAsync(Guid id, DunningBlockInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PaymentsModule.Manage, PaymentsModule.Read, PaymentScope.ReadInvoices);
        var item = await Db.OpenItem.AsNoTracking().FirstOrDefaultAsync(i => i.AppId == id, ct) ?? throw new BizException("not_found", "payments.Error.ItemNotFound");
        await StoreBlockAsync("item:" + item.Id, b => b.OpenItemId == item.Id, () => new DunningBlock { AppId = Guid.CreateVersion7(), OpenItemId = item.Id }, input, ct);
        return (await GetAsync(id, ct))!;
    }

    /// <summary>The block of a contact that holds today; null for none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<DunningBlockDto?> ContactBlockAsync(Guid contactId, CancellationToken ct = default)
    {
        _scope.Demand(PaymentsModule.Read);
        var today = await _scope.TodayAsync(ct);
        return await Db.DunningBlock.AsNoTracking().Where(b => b.ContactAppId == contactId && (b.Until == null || b.Until >= today))
            .Select(b => new DunningBlockDto(b.Until, b.Reason, true)).FirstOrDefaultAsync(ct);
    }

    /// <summary>Blocks dunning for a contact, or lifts the block.</summary>
    /// <returns>The block that holds now; null for none.</returns>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>reason_required</c>, <c>too_long</c>, <c>until_past</c>.</exception>
    public async Task<DunningBlockDto?> SetContactBlockAsync(Guid contactId, DunningBlockInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PaymentsModule.Manage, PaymentsModule.Read, PaymentScope.ReadContacts);
        if (await _scope.Service<IContactReader>().FindAsync(contactId, ct) is null)
        {
            throw new BizException("not_found", "payments.Error.ContactNotFound");
        }

        await StoreBlockAsync("contact:" + contactId.ToString("N"), b => b.ContactAppId == contactId, () => new DunningBlock { AppId = Guid.CreateVersion7(), ContactAppId = contactId }, input, ct);
        return await ContactBlockAsync(contactId, ct);
    }

    private void Demand()
    {
        _scope.Actor.Demand(PaymentsModule.Read);
        _scope.Actor.Demand(PaymentScope.ReadInvoices);
    }

    private IQueryable<OpenItem> Base(ListRequest request) => request.Filters.GetValueOrDefault(OpenItemList.StatusFilter) == OpenItemList.Settled
        ? Db.OpenItem.AsNoTracking().Where(i => i.Open == 0m)
        : Db.OpenItem.AsNoTracking().Where(i => i.Open != 0m);

    private ListSpec<OpenItem> Spec(ListRequest request, DateOnly today) =>
        OpenItemList.Spec(_scope.SeesContacts, request.Filters.GetValueOrDefault(ContactFilter.Name), today, Db.DunningBlock.Where(b => b.Until == null || b.Until >= today));

    private async Task StoreBlockAsync(
        string name, System.Linq.Expressions.Expression<Func<DunningBlock, bool>> which, Func<DunningBlock> create, DunningBlockInput input, CancellationToken ct)
    {
        var today = await _scope.TodayAsync(ct);
        var reason = input.Blocked ? PaymentText.Required(input.Reason, DunningBlock.ReasonLength, nameof(DunningBlockInput.Reason), "payments.Error.ReasonRequired") : string.Empty;
        if (input.Blocked && input.Until < today)
        {
            throw new BizException("until_past", "payments.Error.UntilPast") { Field = nameof(DunningBlockInput.Until) };
        }

        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);

        // a run that is being confirmed holds the same name, so a block counts before it or after it, never in the middle
        await _ledger.HoldNameAsync("block:" + name, ct);
        var block = await Db.DunningBlock.FirstOrDefaultAsync(which, ct);
        if (!input.Blocked)
        {
            if (block is not null)
            {
                Db.Remove(block);
            }
        }
        else
        {
            if (block is null)
            {
                block = create();
                Db.Add(block);
            }

            block.Until = input.Until;
            block.Reason = reason;
        }

        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<OpenItemDetailDto> DetailAsync(OpenItem item, CancellationToken ct)
    {
        var invoice = item.InvoiceAppId;
        var family = await Db.OpenItem.AsNoTracking().Where(i => i.DocumentAppId == invoice || i.CounterOfAppId == invoice).OrderBy(i => i.CounterOfAppId != null).ThenBy(i => i.Id).ToListAsync(ct);
        var ids = family.Select(i => i.Id).ToList();
        var bookings = await Db.Allocation.AsNoTracking().Where(a => ids.Contains(a.OpenItemId)).OrderByDescending(a => a.Id).Select(a => new ItemBookingDto(
            a.Payment.AppId,
            a.OpenItem.AppId,
            a.Payment.Kind,
            a.Kind,
            a.Payment.PaymentDate,
            a.Amount,
            a.Payment.Reason ?? a.Payment.Reference,
            a.Payment.Method,
            a.ReversesId != null,
            Db.Allocation.Any(r => r.ReversesId == a.Id)) { PaidOn = a.Payment.PaidOn }).ToListAsync(ct);
        var notices = await Db.DunningNoticeItem.AsNoTracking().Where(n => ids.Contains(n.OpenItemId)).OrderByDescending(n => n.Id)
            .Select(n => new DunningNoticeRefDto(n.DunningNotice.AppId, n.DunningNotice.Number, n.DunningNotice.NoticeDate, n.LevelName, n.DunningNotice.MailState)).ToListAsync(ct);
        var dtos = await _scope.ToDtosAsync(family, ct);
        return new OpenItemDetailDto(dtos[family.FindIndex(i => i.Id == item.Id)], dtos, family.Sum(i => i.Open), bookings, notices);
    }
}
