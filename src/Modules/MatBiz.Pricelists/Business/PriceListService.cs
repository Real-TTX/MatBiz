using System.Runtime.CompilerServices;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pricelists;
using MatBiz.Domain;
using MatBiz.Domain.Pricing;
using MatBiz.Pricelists.Data;
using MatBiz.Pricelists.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Pricelists.Business;

/// <summary>
/// The price lists of the actor's company, their prices and whom they are for (E-15). Everything that changes one holds the lists of the company first
/// (<c>LockAllAsync</c>), so two people never make the same price or the same short name.
/// </summary>
public sealed class PriceListService
{
    /// <summary>The largest price.</summary>
    public const decimal MaxPrice = 10_000_000m;

    /// <summary>The largest quantity a price begins at.</summary>
    public const decimal MaxQuantity = 1_000_000m;

    /// <summary>The largest rank.</summary>
    public const int MaxRank = 999;

    private readonly PricelistsScope _scope;

    internal PriceListService(PricelistsScope scope)
    {
        _scope = scope;
    }

    /// <summary>Whether the actor may change price lists.</summary>
    public bool CanWrite => _scope.Actor.Has(PricelistRights.Write);

    // ------------------------------------------------------------------------------------------------------------- lists

    /// <summary>What the list of the price lists offers (K-12).</summary>
    public Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default) => Task.FromResult(PriceLists.Spec.Describe(_scope.Actor.Language));

    /// <summary>A page of the price lists, by name.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<PriceListDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(PricelistRights.Read);
        return PriceLists.Page(await DtosAsync(_scope.Db.PriceList, ct), request);
    }

    /// <summary>A price list; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PriceListDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(PricelistRights.Read);
        return await ReadAsync(id, ct);
    }

    /// <summary>The price lists with <paramref name="ids"/> (K-16).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<PriceListDto>> ManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        _scope.Demand(PricelistRights.Read);
        return await DtosAsync(_scope.Db.PriceList.Where(l => ids.Contains(l.AppId)), ct);
    }

    /// <summary>
    /// Creates (<see cref="PriceListInput.Id"/> null, or with <paramref name="create"/> the id the client chose) or changes a price list. A list with prices keeps its
    /// currency and its price mode: its prices were typed for them.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>required</c>, <c>too_long</c>, <c>code_exists</c>, <c>invalid_currency</c>, <c>invalid_period</c>,
    /// <c>invalid_percent</c>, <c>discount_currency</c>, <c>list_has_prices</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task<PriceListDto> SaveAsync(PriceListInput input, bool create = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PricelistRights.Write);
        var code = PricelistError.Need(input.Code, PriceList.CodeLength, nameof(PriceListInput.Code), "pricelists.Error.CodeRequired");
        var name = PricelistError.Need(input.Name, PriceList.NameLength, nameof(PriceListInput.Name), "pricelists.Error.NameRequired");
        var notes = PricelistError.Clean(input.Notes, PriceList.NotesLength, nameof(PriceListInput.Notes));
        CheckPeriod(input.ValidFrom, input.ValidTo);
        var home = await _scope.CurrencyAsync(ct);
        var currency = string.IsNullOrWhiteSpace(input.Currency) ? home : input.Currency.Trim().ToUpperInvariant();
        if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper))
        {
            throw PricelistError.Of("invalid_currency", "pricelists.Error.Currency", nameof(PriceListInput.Currency));
        }

        var percent = input.DiscountPercent is { } given and not 0m ? Rounding.Commercial(given, 2) : (decimal?)null;
        if (percent is < 0m or > PriceListRules.MaxPercent)
        {
            throw PricelistError.Of("invalid_percent", "pricelists.Error.Discount", nameof(PriceListInput.DiscountPercent));
        }

        if (percent is not null && currency != home)
        {
            // the price of an item is in the currency of the company: nobody turns it into another one
            throw PricelistError.Of("discount_currency", "pricelists.Error.DiscountCurrency", nameof(PriceListInput.DiscountPercent), home);
        }

        var isNew = input.Id is null || create;
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<PriceList>(ct);
        var list = isNew ? new PriceList { AppId = Chosen(input.Id) } : await StoredAsync(input.Id!.Value, ct);
        db.ExpectRevision(list, isNew ? null : input.Revision);
        await DemandFreeAsync(code, list.Id, ct);
        var mode = input.PriceMode ?? (isNew ? PriceMode.Net : list.PriceMode);
        if (!isNew && (list.Currency != currency || list.PriceMode != mode) && await db.PriceListLine.AnyAsync(l => l.PriceListId == list.Id, ct))
        {
            throw PricelistError.Of("list_has_prices", "pricelists.Error.ListHasPrices", list.Currency != currency ? nameof(PriceListInput.Currency) : nameof(PriceListInput.PriceMode));
        }

        (list.Code, list.Name, list.Currency, list.PriceMode, list.ValidFrom, list.ValidTo) = (code, name, currency, mode, input.ValidFrom, input.ValidTo);
        (list.IsActive, list.DiscountPercent, list.Notes) = (input.IsActive ?? (isNew || list.IsActive), percent, notes);
        if (isNew)
        {
            db.PriceList.Add(list);
        }

        await SaveAsync(db, list, ct);
        await tx.CommitAsync(ct);
        return (await ReadAsync(list.AppId, ct))!;
    }

    /// <summary>Deletes a price list with its prices and assignments. Documents keep the prices they took.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(PricelistRights.Write);
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<PriceList>(ct);
        var list = await StoredAsync(id, ct);
        db.ExpectRevision(list, revision);
        db.PriceListLine.RemoveRange(await db.PriceListLine.Where(l => l.PriceListId == list.Id).ToListAsync(ct));
        db.PriceListAssignment.RemoveRange(await db.PriceListAssignment.Where(a => a.PriceListId == list.Id).ToListAsync(ct));
        db.PriceList.Remove(list);
        Publish(db, list, deleted: true);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Makes a new list with every price of <paramref name="id"/>, each with the surcharge or deduction in percent and rounded once. The discount of the list, currency
    /// and price mode come along; whom the list is for does not: two lists for the same customer would only say something by their rank.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>required</c>, <c>too_long</c>, <c>code_exists</c>, <c>invalid_period</c>,
    /// <c>invalid_percent</c>, <c>invalid_price</c>: a price would be too large.</exception>
    public async Task<PriceListDto> CopyAsync(Guid id, PriceListCopyInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PricelistRights.Write);
        var code = PricelistError.Need(input.Code, PriceList.CodeLength, nameof(PriceListCopyInput.Code), "pricelists.Error.CodeRequired");
        var name = PricelistError.Need(input.Name, PriceList.NameLength, nameof(PriceListCopyInput.Name), "pricelists.Error.NameRequired");
        CheckPeriod(input.ValidFrom, input.ValidTo);
        var percent = Rounding.Commercial(input.Percent ?? 0m, 2);
        if (percent is < -PriceListRules.MaxPercent or > PriceListRules.MaxSurcharge)
        {
            throw PricelistError.Of("invalid_percent", "pricelists.Error.CopyPercent", nameof(PriceListCopyInput.Percent));
        }

        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<PriceList>(ct);
        var from = await db.PriceList.AsNoTracking().FirstOrDefaultAsync(l => l.AppId == id, ct) ?? throw PricelistError.ListNotFound();
        await DemandFreeAsync(code, 0, ct);
        var copy = new PriceList
        {
            AppId = Chosen(input.Id), Code = code, Name = name, Currency = from.Currency, PriceMode = from.PriceMode, ValidFrom = input.ValidFrom, ValidTo = input.ValidTo,
            DiscountPercent = from.DiscountPercent, Notes = from.Notes,
        };
        foreach (var line in await db.PriceListLine.AsNoTracking().Where(l => l.PriceListId == from.Id).OrderBy(l => l.Id).ToListAsync(ct))
        {
            var price = PriceListRules.Adjust(line.Price, percent);
            if (price > MaxPrice)
            {
                throw PricelistError.Of("invalid_price", "pricelists.Error.CopyPrice", nameof(PriceListCopyInput.Percent));
            }

            copy.Lines.Add(new PriceListLine { ListAppId = copy.AppId, ItemId = line.ItemId, MinQuantity = line.MinQuantity, Price = price });
        }

        db.PriceList.Add(copy);
        await SaveAsync(db, copy, ct);
        await tx.CommitAsync(ct);
        return (await ReadAsync(copy.AppId, ct))!;
    }

    // ------------------------------------------------------------------------------------------------------------- prices

    /// <summary>What the prices of a list offer (K-12).</summary>
    public Task<ListDefinitionDto> LineDefinitionAsync(CancellationToken ct = default) => Task.FromResult(PriceListLines.Definition(_scope.Actor.Language));

    /// <summary>A page of the prices of a list, by item and quantity.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<PageResult<PriceListLineDto>> LinesAsync(Guid id, ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(PricelistRights.Read);
        if (!await _scope.Db.PriceList.AnyAsync(l => l.AppId == id, ct))
        {
            throw PricelistError.ListNotFound();
        }

        var filters = request.Filters.Where(f => f.Key != PriceListLines.ListFilter).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
        return PriceListLines.Page(await LineDtosAsync(_scope.Db.PriceListLine.Where(l => l.ListAppId == id), ct), request with { Filters = filters });
    }

    /// <summary>A price; null when the list has none with this id.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PriceListLineDto?> FindLineAsync(Guid id, Guid lineId, CancellationToken ct = default)
    {
        _scope.Demand(PricelistRights.Read);
        return (await LineDtosAsync(_scope.Db.PriceListLine.Where(l => l.AppId == lineId && l.ListAppId == id), ct)).FirstOrDefault();
    }

    /// <summary>Every price the request selects, for the export (K-21): of one list with the filter <see cref="PriceListLines.ListFilter"/>, else of all.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async IAsyncEnumerable<PriceListLineDto> ExportAsync(ListRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(PricelistRights.Export, PricelistRights.Read);
        foreach (var line in PriceListLines.Rows(await LineDtosAsync(_scope.Db.PriceListLine, ct), request))
        {
            yield return line;
        }
    }

    /// <summary>
    /// Creates or changes a price of a list: with the id of a stored price that one, else a new one. An item has one price for each quantity.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>required</c>, <c>unknown_item</c>, <c>invalid_price</c>, <c>invalid_quantity</c>,
    /// <c>price_exists</c>: the item has a price from this quantity on; <c>conflict</c>.</exception>
    public async Task<PriceListLineDto> SaveLineAsync(Guid id, PriceListLineInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PricelistRights.Write);
        var (quantity, price) = Checked(input);
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<PriceList>(ct);
        var list = await StoredAsync(id, ct);
        var line = input.Id is { } known ? await db.PriceListLine.FirstOrDefaultAsync(l => l.AppId == known, ct) : null;
        if (line is not null && line.PriceListId != list.Id)
        {
            throw PricelistError.LineNotFound();
        }

        if (line is null && input.Revision is > 0)
        {
            // it was there when the page was opened: somebody removed it, and it is not made again
            throw PricelistError.LineNotFound();
        }

        if (line is null)
        {
            line = new PriceListLine { AppId = Chosen(input.Id), PriceListId = list.Id, ListAppId = list.AppId };
            db.PriceListLine.Add(line);
        }
        else
        {
            db.ExpectRevision(line, input.Revision);
        }

        if (line.ItemId != input.ItemId)
        {
            await DemandItemAsync(input.ItemId, ct);
        }

        if (await db.PriceListLine.AnyAsync(l => l.PriceListId == list.Id && l.ItemId == input.ItemId && l.MinQuantity == quantity && l.AppId != line.AppId, ct))
        {
            throw PricelistError.Of("price_exists", "pricelists.Error.PriceExists", nameof(PriceListLineInput.MinQuantity));
        }

        (line.ItemId, line.MinQuantity, line.Price) = (input.ItemId, quantity, price);
        await SaveAsync(db, list, ct);
        await tx.CommitAsync(ct);
        return (await LineDtosAsync(db.PriceListLine.Where(l => l.AppId == line.AppId), ct)).Single();
    }

    /// <summary>Whether <see cref="SaveLineAsync"/> would take a price for a list, without saving it (the test run of an import).</summary>
    /// <exception cref="BizException">As <see cref="SaveLineAsync"/>.</exception>
    internal async Task ValidateLineAsync(PriceListLineInput input, CancellationToken ct)
    {
        _scope.Demand(PricelistRights.Write);
        _ = Checked(input);
        await DemandItemAsync(input.ItemId, ct);
    }

    /// <summary>The price list a row of an import names: by its short name, else by its name when only one has it.</summary>
    /// <exception cref="BizException"><c>not_found</c>, <c>ambiguous</c>.</exception>
    internal async Task<Guid> ByNameAsync(string text, string field, CancellationToken ct)
    {
        var found = await _scope.Db.PriceList.AsNoTracking().Where(l => l.Code == text || l.Name == text).Select(l => new { l.AppId, l.Code }).ToListAsync(ct);
        return found.FirstOrDefault(l => l.Code == text)?.AppId ?? found.Count switch
        {
            1 => found[0].AppId,
            0 => throw PricelistError.Of("not_found", "pricelists.Error.ListUnknown", field, text),
            _ => throw PricelistError.Of("ambiguous", "pricelists.Error.ListAmbiguous", field, text),
        };
    }

    /// <summary>The price a list has for an item from a quantity on; null for none.</summary>
    internal async Task<Guid?> LineOfAsync(Guid list, Guid item, decimal quantity, CancellationToken ct) =>
        await _scope.Db.PriceListLine.AsNoTracking().Where(l => l.ListAppId == list && l.ItemId == item && l.MinQuantity == quantity).Select(l => (Guid?)l.AppId).FirstOrDefaultAsync(ct);

    /// <summary>Removes a price of a list.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task RemoveLineAsync(Guid id, Guid lineId, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(PricelistRights.Write);
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<PriceList>(ct);
        var list = await StoredAsync(id, ct);
        var line = await db.PriceListLine.FirstOrDefaultAsync(l => l.AppId == lineId && l.PriceListId == list.Id, ct) ?? throw PricelistError.LineNotFound();
        db.ExpectRevision(line, revision);
        db.PriceListLine.Remove(line);
        await SaveAsync(db, list, ct);
        await tx.CommitAsync(ct);
    }

    // ------------------------------------------------------------------------------------------------------------- assignments

    /// <summary>Whom a list is for: the groups first, then the contacts by name. A contact that is gone is left out.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<PriceListAssignmentDto>> AssignmentsAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(PricelistRights.Read);
        return await _scope.Db.PriceList.AnyAsync(l => l.AppId == id, ct)
            ? await AssignmentDtosAsync(_scope.Db.PriceListAssignment.Where(a => a.ListAppId == id), ct)
            : throw PricelistError.ListNotFound();
    }

    /// <summary>Assigns a list to a contact or to a price group, or changes the rank of an assignment. A list has each of them once.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>required</c>: not exactly one of the two; <c>unknown_contact</c>, <c>unknown_group</c>,
    /// <c>invalid_rank</c>, <c>assignment_exists</c>, <c>conflict</c>.</exception>
    public async Task<PriceListAssignmentDto> AssignAsync(Guid id, PriceListAssignmentInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PricelistRights.Write);
        var group = string.IsNullOrWhiteSpace(input.PriceGroup) ? null : input.PriceGroup.Trim();
        var contact = input.ContactId is { } given && given != Guid.Empty ? given : (Guid?)null;
        if (contact is null == group is null)
        {
            throw PricelistError.Of("required", "pricelists.Error.AssignmentTarget", nameof(PriceListAssignmentInput.ContactId));
        }

        var rank = input.Rank ?? 1;
        if (rank is < 1 or > MaxRank)
        {
            throw PricelistError.Of("invalid_rank", "pricelists.Error.Rank", nameof(PriceListAssignmentInput.Rank), MaxRank);
        }

        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<PriceList>(ct);
        var list = await StoredAsync(id, ct);
        var assignment = input.Id is { } known ? await db.PriceListAssignment.FirstOrDefaultAsync(a => a.AppId == known, ct) : null;
        if ((assignment is not null && assignment.PriceListId != list.Id) || (assignment is null && input.Revision is > 0))
        {
            throw PricelistError.AssignmentNotFound();
        }

        if (assignment is null)
        {
            assignment = new PriceListAssignment { AppId = Chosen(input.Id), PriceListId = list.Id, ListAppId = list.AppId };
            db.PriceListAssignment.Add(assignment);
        }
        else
        {
            db.ExpectRevision(assignment, input.Revision);
        }

        if (contact is { } customer && customer != assignment.ContactId && await _scope.Contacts.FindAsync(customer, ct) is null)
        {
            throw PricelistError.Of("unknown_contact", "pricelists.Error.ContactUnknown", nameof(PriceListAssignmentInput.ContactId));
        }

        if (group is not null && group != assignment.PriceGroup && (await _scope.Lookups.ValuesAsync(PricelistsModule.GroupLookup, ct: ct)).All(v => v.Key != group))
        {
            throw PricelistError.Of("unknown_group", "pricelists.Error.GroupUnknown", nameof(PriceListAssignmentInput.PriceGroup));
        }

        if (await db.PriceListAssignment.AnyAsync(
            a => a.PriceListId == list.Id && a.AppId != assignment.AppId && ((contact != null && a.ContactId == contact) || (group != null && a.PriceGroup == group)), ct))
        {
            throw PricelistError.Of("assignment_exists", "pricelists.Error.AssignmentExists", contact is null ? nameof(PriceListAssignmentInput.PriceGroup) : nameof(PriceListAssignmentInput.ContactId));
        }

        (assignment.ContactId, assignment.PriceGroup, assignment.Rank) = (contact, group, rank);
        await SaveAsync(db, list, ct);
        await tx.CommitAsync(ct);
        return (await AssignmentDtosAsync(db.PriceListAssignment.Where(a => a.AppId == assignment.AppId), ct)).Single();
    }

    /// <summary>Takes a list from a contact or a price group.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task UnassignAsync(Guid id, Guid assignmentId, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(PricelistRights.Write);
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<PriceList>(ct);
        var list = await StoredAsync(id, ct);
        var assignment = await db.PriceListAssignment.FirstOrDefaultAsync(a => a.AppId == assignmentId && a.PriceListId == list.Id, ct) ?? throw PricelistError.AssignmentNotFound();
        db.ExpectRevision(assignment, revision);
        db.PriceListAssignment.Remove(assignment);
        await SaveAsync(db, list, ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>The price lists of a contact in the order they are asked: its own, then those of its price group; also those that do not apply today.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<ContactPriceListDto>> ForContactAsync(Guid contactId, CancellationToken ct = default)
    {
        _scope.Demand(PricelistRights.Read);
        var group = await _scope.PriceGroupAsync(contactId, ct);
        var assignments = await AssignmentDtosAsync(_scope.Db.PriceListAssignment.Where(a => a.ContactId == contactId || (group != null && a.PriceGroup == group)), ct);
        var ids = assignments.Select(a => a.PriceListId).ToList();
        var lists = (await DtosAsync(_scope.Db.PriceList.Where(l => ids.Contains(l.AppId)), ct)).ToDictionary(l => l.Id);
        return
        [
            .. assignments.Select(a => new ContactPriceListDto(lists[a.PriceListId], a))
                .OrderBy(a => a.Assignment.ContactId is null).ThenBy(a => a.Assignment.Rank).ThenBy(a => a.List.Code, StringComparer.Ordinal),
        ];
    }

    /// <summary>The prices of an item on all lists, by list and quantity.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<PriceListLineDto>> ForItemAsync(Guid itemId, CancellationToken ct = default)
    {
        _scope.Demand(PricelistRights.Read);
        return [.. (await LineDtosAsync(_scope.Db.PriceListLine.Where(l => l.ItemId == itemId), ct)).OrderBy(l => l.PriceListName, StringComparer.CurrentCultureIgnoreCase).ThenBy(l => l.MinQuantity)];
    }

    // ------------------------------------------------------------------------------------------------------------- others

    /// <summary>Forgets a contact or an item that is gone. As the system of the company.</summary>
    internal async Task ForgetAsync(Guid? contactId, Guid? itemId, CancellationToken ct)
    {
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<PriceList>(ct);
        var lines = itemId is null ? [] : await db.PriceListLine.Include(l => l.PriceList).Where(l => l.ItemId == itemId).ToListAsync(ct);
        var assignments = contactId is null ? [] : await db.PriceListAssignment.Include(a => a.PriceList).Where(a => a.ContactId == contactId).ToListAsync(ct);
        var lists = lines.Select(l => l.PriceList!).Concat(assignments.Select(a => a.PriceList!)).Distinct().ToList();
        db.PriceListLine.RemoveRange(lines);
        db.PriceListAssignment.RemoveRange(assignments);
        foreach (var list in lists)
        {
            db.ShowAnew(list);
            Publish(db, list);
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static Guid Chosen(Guid? id) => id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7();

    private static void CheckPeriod(DateOnly? from, DateOnly? to)
    {
        if (from is { } first && to is { } last && last < first)
        {
            throw PricelistError.Of("invalid_period", "pricelists.Error.Period", nameof(PriceListInput.ValidTo));
        }
    }

    private static (decimal Quantity, decimal Price) Checked(PriceListLineInput input)
    {
        if (input.ItemId == Guid.Empty)
        {
            throw PricelistError.Of("required", "pricelists.Error.ItemRequired", nameof(PriceListLineInput.ItemId));
        }

        var price = input.Price is { } given ? Rounding.Commercial(given, 4) : throw PricelistError.Of("required", "pricelists.Error.PriceRequired", nameof(PriceListLineInput.Price));
        if (price is < 0m or > MaxPrice)
        {
            throw PricelistError.Of("invalid_price", "pricelists.Error.Price", nameof(PriceListLineInput.Price));
        }

        var quantity = Rounding.Commercial(input.MinQuantity ?? 1m, 3);
        return quantity is <= 0m or > MaxQuantity ? throw PricelistError.Of("invalid_quantity", "pricelists.Error.Quantity", nameof(PriceListLineInput.MinQuantity)) : (quantity, price);
    }

    private async Task DemandItemAsync(Guid item, CancellationToken ct)
    {
        if (await _scope.Items.FindAsync(item, ct) is null)
        {
            throw PricelistError.Of("unknown_item", "pricelists.Error.ItemUnknown", nameof(PriceListLineInput.ItemId));
        }
    }

    private async Task DemandFreeAsync(string code, long except, CancellationToken ct)
    {
        // also in another spelling: "Haendler" beside "HAENDLER" would be found by nobody
#pragma warning disable CA1304, CA1311, CA1862 // translated to lower() in the database
        if (await _scope.Db.PriceList.AnyAsync(l => l.Id != except && l.Code.ToLower() == code.ToLower(), ct))
#pragma warning restore CA1304, CA1311, CA1862
        {
            throw PricelistError.Of("code_exists", "pricelists.Error.CodeExists", nameof(PriceListInput.Code), code);
        }
    }

    private async Task<PriceList> StoredAsync(Guid id, CancellationToken ct) => await _scope.Db.PriceList.FirstOrDefaultAsync(l => l.AppId == id, ct) ?? throw PricelistError.ListNotFound();

    /// <summary>Saves what changed of a list, its prices or its assignments, with its event; nothing when nothing changed. A client sees the list anew.</summary>
    private static async Task SaveAsync(PricelistsDbContext db, PriceList list, CancellationToken ct)
    {
        if (!db.ChangeTracker.HasChanges())
        {
            return;
        }

        if (db.Entry(list).State == EntityState.Unchanged)
        {
            db.ShowAnew(list);
        }

        Publish(db, list);
        await db.SaveChangesAsync(ct);
    }

    private static void Publish(PricelistsDbContext db, PriceList list, bool deleted = false) =>
        db.Publish(PricelistEvents.ListChanged, 1, new PriceListChangedEvent { PriceListId = list.AppId, Code = list.Code, Name = list.Name, Deleted = deleted });

    private async Task<PriceListDto?> ReadAsync(Guid id, CancellationToken ct) => (await DtosAsync(_scope.Db.PriceList.Where(l => l.AppId == id), ct)).FirstOrDefault();

    private async Task<IReadOnlyList<PriceListDto>> DtosAsync(IQueryable<PriceList> lists, CancellationToken ct)
    {
        var today = await _scope.TodayAsync(ct);
        return await lists.AsNoTracking().OrderBy(l => l.Id)
            .Select(l => new PriceListDto
            {
                Id = l.AppId,
                Code = l.Code,
                Name = l.Name,
                Currency = l.Currency,
                PriceMode = l.PriceMode,
                ValidFrom = l.ValidFrom,
                ValidTo = l.ValidTo,
                IsActive = l.IsActive,
                DiscountPercent = l.DiscountPercent,
                Notes = l.Notes,
                AppliesToday = l.IsActive && (l.ValidFrom == null || l.ValidFrom <= today) && (l.ValidTo == null || l.ValidTo >= today),
                Lines = l.Lines.Count,
                Assignments = l.Assignments.Count,
                Revision = l.Revision,
                Updated = l.UpdateDate,
            })
            .ToListAsync(ct);
    }

    /// <summary>The prices with the names of their items; without those whose item is gone.</summary>
    private async Task<IReadOnlyList<PriceListLineDto>> LineDtosAsync(IQueryable<PriceListLine> lines, CancellationToken ct)
    {
        var today = await _scope.TodayAsync(ct);
        var found = await lines.AsNoTracking().OrderBy(l => l.Id)
            .Select(l => new { l.AppId, l.ItemId, l.MinQuantity, l.Price, l.Revision, l.UpdateDate, List = l.PriceList! })
            .ToListAsync(ct);
        var items = found.Count == 0 ? [] : (await _scope.Items.FindManyAsync([.. found.Select(l => l.ItemId).Distinct()], ct)).ToDictionary(i => i.AppId);
        return
        [
            .. found.Where(l => items.ContainsKey(l.ItemId)).Select(l => new PriceListLineDto
            {
                Id = l.AppId,
                PriceListId = l.List.AppId,
                PriceListCode = l.List.Code,
                PriceListName = l.List.Name,
                AppliesToday = l.List.IsActive && (l.List.ValidFrom is null || l.List.ValidFrom <= today) && (l.List.ValidTo is null || l.List.ValidTo >= today),
                ItemId = l.ItemId,
                ItemNumber = items[l.ItemId].Number,
                ItemName = items[l.ItemId].Name,
                Unit = items[l.ItemId].UnitLabel,
                MinQuantity = l.MinQuantity,
                Price = l.Price,
                Currency = l.List.Currency,
                PriceMode = l.List.PriceMode,
                Revision = l.Revision,
                Updated = l.UpdateDate,
            }),
        ];
    }

    private async Task<IReadOnlyList<PriceListAssignmentDto>> AssignmentDtosAsync(IQueryable<PriceListAssignment> assignments, CancellationToken ct)
    {
        var found = await assignments.AsNoTracking().ToListAsync(ct);
        IReadOnlyList<Guid> ids = [.. found.Select(a => a.ContactId).OfType<Guid>().Distinct()];
        IReadOnlyDictionary<Guid, ContactRef> contacts = ids.Count == 0 ? new Dictionary<Guid, ContactRef>() : (await _scope.Contacts.FindManyAsync(ids, ct)).ToDictionary(c => c.AppId);
        var groups = found.Any(a => a.PriceGroup is not null) ? await _scope.Lookups.LabelsAsync(PricelistsModule.GroupLookup, ct) : new Dictionary<string, string>(StringComparer.Ordinal);
        return
        [
            .. found.Where(a => a.ContactId is not { } contact || contacts.ContainsKey(contact)).Select(a => new PriceListAssignmentDto
            {
                Id = a.AppId,
                PriceListId = a.ListAppId,
                ContactId = a.ContactId,
                ContactNumber = a.ContactId is { } c ? contacts[c].Number : null,
                ContactName = a.ContactId is { } n ? contacts[n].Name : null,
                PriceGroup = a.PriceGroup,
                PriceGroupName = a.PriceGroup is { } g ? groups.GetValueOrDefault(g, g) : null,
                Rank = a.Rank,
                Revision = a.Revision,
            })
            .OrderBy(a => a.ContactId is not null).ThenBy(a => a.PriceGroupName ?? a.ContactName, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Id),
        ];
    }
}
