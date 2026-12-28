using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pricelists;
using MatBiz.Domain;
using MatBiz.Domain.Pricing;
using MatBiz.Pricelists.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Pricelists.Business;

/// <summary>The credit limits and delivery blocks of the customers, with what is open against them now (E-15). Needs <see cref="PricelistRights.Credit"/>, also to read.</summary>
public sealed class CreditService
{
    /// <summary>The largest limit.</summary>
    public const int MaxLimit = 1_000_000_000;

    private readonly PricelistsScope _scope;

    private readonly CreditExposure _exposure;

    internal CreditService(PricelistsScope scope, CreditExposure exposure)
    {
        _scope = scope;
        _exposure = exposure;
    }

    /// <summary>The limit of the settings, for a customer without one of its own; null for none.</summary>
    public decimal? DefaultLimit => _scope.DefaultLimit;

    /// <summary>What the list of the credits offers (K-12).</summary>
    public Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default) => Task.FromResult(CreditList.Spec.Describe(_scope.Actor.Language));

    /// <summary>A page of the customers with a limit or a block of their own, and with a limit in the settings of everybody with something open.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<CreditStateDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(PricelistRights.Credit);
        return CreditList.Page(await StatesAsync(null, ct), request);
    }

    /// <summary>How many customers are over their limit.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<int> OverCountAsync(CancellationToken ct = default)
    {
        _scope.Demand(PricelistRights.Credit);
        return (await StatesAsync(null, ct)).Count(c => c.IsOver);
    }

    /// <summary>The credit of a customer, also of one without a limit; null when there is no such contact.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<CreditStateDto?> FindAsync(Guid contactId, CancellationToken ct = default)
    {
        _scope.Demand(PricelistRights.Credit);
        if (await _scope.Contacts.FindAsync(contactId, ct) is not { } contact)
        {
            return null;
        }

        var account = await _scope.Db.CreditAccount.AsNoTracking().FirstOrDefaultAsync(a => a.ContactId == contactId, ct);
        var open = (await _exposure.ReadAsync(contactId, null, ct)).GetValueOrDefault(contactId, _exposure.Nothing);
        return Of(contact, account, open, _scope.DefaultLimit, await _scope.CurrencyAsync(ct));
    }

    /// <summary>The credits with <paramref name="ids"/>, the contacts (K-16).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<CreditStateDto>> ManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        _scope.Demand(PricelistRights.Credit);
        return await StatesAsync(ids, ct);
    }

    /// <summary>Saves limit and block of a customer.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>invalid_limit</c>, <c>required</c>: a block without a reason; <c>too_long</c>,
    /// <c>conflict</c>.</exception>
    public async Task<CreditStateDto> SaveAsync(Guid contactId, CreditInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PricelistRights.Credit);
        var limit = input.CreditLimit is { } given ? Rounding.Commercial(given, 2) : (decimal?)null;
        if (limit is < 0m or > MaxLimit || (limit is not null && input.IsUnlimited))
        {
            throw PricelistError.Of("invalid_limit", "pricelists.Error.Limit", nameof(CreditInput.CreditLimit));
        }

        var reason = PricelistError.Clean(input.BlockReason, CreditAccount.ReasonLength, nameof(CreditInput.BlockReason));
        if (input.IsBlocked && reason is null)
        {
            throw PricelistError.Of("required", "pricelists.Error.BlockReason", nameof(CreditInput.BlockReason));
        }

        var notes = PricelistError.Clean(input.Notes, CreditAccount.NotesLength, nameof(CreditInput.Notes));
        if (await _scope.Contacts.FindAsync(contactId, ct) is null)
        {
            throw PricelistError.ContactNotFound();
        }

        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await db.LockAllAsync<CreditAccount>(ct);
            var account = await db.CreditAccount.FirstOrDefaultAsync(a => a.ContactId == contactId, ct);
            if ((account?.Revision ?? 0) is var stored && input.Revision is { } seen && seen != stored)
            {
                throw new BizConflictException(stored);
            }

            if (account is null && (limit is not null || input.IsUnlimited || input.IsBlocked || notes is not null))
            {
                account = new CreditAccount { AppId = contactId, ContactId = contactId };
                db.CreditAccount.Add(account);
            }

            if (account is not null)
            {
                (account.CreditLimit, account.IsUnlimited, account.IsBlocked, account.BlockReason, account.Notes) = (limit, input.IsUnlimited, input.IsBlocked, input.IsBlocked ? reason : null, notes);
                if (db.ChangeTracker.HasChanges())
                {
                    db.Publish(PricelistEvents.CreditChanged, 1, new CreditChangedEvent { ContactId = contactId, CreditLimit = limit, IsUnlimited = input.IsUnlimited, IsBlocked = input.IsBlocked });
                    await db.SaveChangesAsync(ct);
                }
            }

            await tx.CommitAsync(ct);
        }

        return (await FindAsync(contactId, ct))!;
    }

    /// <summary>Forgets the credit of a contact that is gone. As the system of the company.</summary>
    internal async Task ForgetAsync(Guid contactId, CancellationToken ct)
    {
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<CreditAccount>(ct);
        db.CreditAccount.RemoveRange(await db.CreditAccount.Where(a => a.ContactId == contactId).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<IReadOnlyList<CreditStateDto>> StatesAsync(IReadOnlyCollection<Guid>? ids, CancellationToken ct)
    {
        var accounts = await _scope.Db.CreditAccount.AsNoTracking()
            .Where(a => ids == null ? a.CreditLimit != null || a.IsUnlimited || a.IsBlocked : ids.Contains(a.ContactId)).ToDictionaryAsync(a => a.ContactId, ct);
        var standard = _scope.DefaultLimit;
        if (accounts.Count == 0 && (ids is not null || standard is null))
        {
            return [];
        }

        var open = await _exposure.ReadAsync(null, null, ct);
        var wanted = ids is null && standard is not null ? accounts.Keys.Union(open.Keys) : accounts.Keys;
        var currency = await _scope.CurrencyAsync(ct);
        return [.. (await _scope.Contacts.FindManyAsync([.. wanted], ct)).Select(c => Of(c, accounts.GetValueOrDefault(c.AppId), open.GetValueOrDefault(c.AppId, _exposure.Nothing), standard, currency))];
    }

    private static CreditStateDto Of(ContactRef contact, CreditAccount? account, Exposure open, decimal? standard, string currency)
    {
        var limit = CreditCheck.LimitOf(account, standard);
        return new CreditStateDto
        {
            ContactId = contact.AppId,
            ContactNumber = contact.Number,
            ContactName = contact.Name,
            Currency = currency,
            Limit = limit,
            CreditLimit = account?.CreditLimit,
            IsUnlimited = account?.IsUnlimited ?? false,
            IsBlocked = account?.IsBlocked ?? false,
            BlockReason = account?.BlockReason,
            Notes = account?.Notes,
            OpenItems = open.OpenItems,
            OpenOrders = open.OpenOrders,
            Used = open.Used,
            Free = limit - open.Used,
            IsOver = CreditRules.IsOver(limit, open.Used),
            IsComplete = open.IsComplete,
            OtherCurrencies = open.Others,
            Revision = account?.Revision ?? 0,
        };
    }
}
