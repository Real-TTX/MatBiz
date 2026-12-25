using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Production;
using MatBiz.Domain;
using MatBiz.Domain.Production;
using MatBiz.Domain.Stock;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Lists;
using MatBiz.Production.Data;
using MatBiz.Production.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Production.Business;

/// <summary>
/// The bills of materials (E-08): one for each article, found by it. Articles and components are goods of the module items; a component may have a bill itself and is then
/// made with an order of its own. One bill at a time is saved in a company, so two of them never close a circle together.
/// </summary>
public sealed class BomService
{
    /// <summary>The id of the list.</summary>
    public const string ListId = "production.boms";

    private readonly ProductionScope _scope;

    internal BomService(ProductionScope scope) => _scope = scope;

    private ProductionDbContext Db => _scope.Db;

    /// <summary>Whether the actor may change bills.</summary>
    public bool CanWrite => _scope.Actor.Has(ProductionModule.Boms);

    /// <summary>Whether the actor sees what goods cost.</summary>
    public bool SeesCosts => _scope.Items.SeesPurchasePrices;

    // ------------------------------------------------------------------------------------------------------------- reading

    private static ListSpec<BomDto> Spec => new()
    {
        Id = ListId,
        Title = "production.Boms.Title",
        Search = (rows, text) => rows.Where(b => b.ItemNumber.Contains(text, StringComparison.CurrentCultureIgnoreCase) || b.ItemName.Contains(text, StringComparison.CurrentCultureIgnoreCase)),
        Filters = [],
        Sorts =
        [
            SortSpec<BomDto>.By("name", "production.Sort.Item", b => b.ItemName),
            SortSpec<BomDto>.By("number", "production.Sort.ItemNumber", b => b.ItemNumber),
            SortSpec<BomDto>.By("updated", "production.Sort.Updated", b => b.Updated),
        ],
        DefaultSort = "name",
        PageSize = 25,
        Columns =
        [
            new ColumnSpec("number", "production.Column.ItemNumber"),
            new ColumnSpec("item", "production.Column.Item", Fixed: true),
            new ColumnSpec("components", "production.Column.Components", Numeric: true),
            new ColumnSpec("updated", "production.Column.Updated"),
        ],
    };

    /// <summary>What the list offers, in the language of the actor.</summary>
    public ListDefinitionDto ListDefinition() => Spec.Describe(_scope.Actor.Language);

    /// <summary>A page of the bills, by the name of their article; without their components.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public Task<PageResult<BomDto>> ListAsync(ListRequest request, CancellationToken ct = default) => ListAsync(request, orderable: false, ct);

    /// <summary>The bills an order can be made of, as <see cref="ListAsync(ListRequest, CancellationToken)"/>: without those whose article is gone.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public Task<PageResult<BomDto>> OrderableAsync(ListRequest request, CancellationToken ct = default) => ListAsync(request, orderable: true, ct);

    private async Task<PageResult<BomDto>> ListAsync(ListRequest request, bool orderable, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(ProductionModule.Read);

        // the texts of an article belong to the module items: the rows are few and put together here
        var bills = await Db.Bom.AsNoTracking().Select(b => new { b.ItemId, b.Revision, b.UpdateDate, Components = b.Lines.Count }).ToListAsync(ct);
        var items = await _scope.ItemsAsync(bills.Select(b => b.ItemId), ct);
        var rows = bills.Select(b =>
        {
            var item = items.GetValueOrDefault(b.ItemId);
            return new BomDto
            {
                ItemId = b.ItemId, Revision = b.Revision, ItemNumber = item?.Number ?? string.Empty, ItemName = item?.Name ?? _scope.Gone, Unit = item?.UnitLabel ?? string.Empty,
                Components = b.Components, IsGone = item is not { Kind: ItemKind.Goods }, Updated = b.UpdateDate,
            };
        }).Where(b => !orderable || !b.IsGone).OrderBy(b => b.ItemNumber, StringComparer.Ordinal).AsQueryable();
        var spec = Spec;
        if (request.Search?.Trim() is { Length: > 0 } text)
        {
            rows = spec.Search!(rows, text);
        }

        var sort = spec.Sorts.FirstOrDefault(s => s.Name == request.Sort) ?? spec.Sorts[0];
        var found = sort.Order(rows, request.Descending ?? false).ToList();
        var size = Math.Clamp(request.PageSize ?? spec.PageSize, 1, ListRequest.MaxPageSize);
        var page = Math.Clamp(request.Page, 1, Math.Max(1, (found.Count + size - 1) / size));
        return new PageResult<BomDto>([.. found.Skip((page - 1) * size).Take(size)], bills.Count, found.Count, page, size);
    }

    /// <summary>The bill of an article; null when it has none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<BomDto?> FindAsync(Guid itemId, CancellationToken ct = default)
    {
        _scope.Demand(ProductionModule.Read);
        return await Db.Bom.AsNoTracking().Include(b => b.Lines.OrderBy(l => l.Id)).FirstOrDefaultAsync(b => b.ItemId == itemId, ct) is { } bom ? await DtoAsync(bom, ct) : null;
    }

    /// <summary>The articles a component goes into, by their number; only the first level.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<BomUseDto>> WhereUsedAsync(Guid componentId, CancellationToken ct = default)
    {
        _scope.Demand(ProductionModule.Read);
        var uses = await Db.BomLine.AsNoTracking().Where(l => l.ComponentId == componentId).Select(l => new { l.Bom!.ItemId, l.Quantity }).ToListAsync(ct);
        var items = await _scope.ItemsAsync(uses.Select(u => u.ItemId), ct);
        return
        [
            .. uses.Where(u => items.ContainsKey(u.ItemId)).Select(u => new BomUseDto(u.ItemId, items[u.ItemId].Number, items[u.ItemId].Name, items[u.ItemId].UnitLabel, u.Quantity))
                .OrderBy(u => u.ItemNumber, StringComparer.Ordinal),
        ];
    }

    /// <summary>What an article has to do with the production: whether it has a bill, and into how many others it goes.</summary>
    internal async Task<(bool HasBom, int Uses)> OfItemAsync(Guid itemId, CancellationToken ct) =>
        (await Db.Bom.AsNoTracking().AnyAsync(b => b.ItemId == itemId, ct), await Db.BomLine.AsNoTracking().CountAsync(l => l.ComponentId == itemId, ct));

    internal async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var dtos = new Dictionary<Guid, object>();
        foreach (var bom in await Db.Bom.AsNoTracking().Include(b => b.Lines.OrderBy(l => l.Id)).Where(b => ids.Contains(b.AppId)).ToListAsync(ct))
        {
            dtos[bom.AppId] = await DtoAsync(bom, ct);
        }

        return dtos;
    }

    private async Task<BomDto> DtoAsync(Bom bom, CancellationToken ct)
    {
        var parts = bom.Lines.Select(l => l.ComponentId).ToList();
        var items = await _scope.ItemsAsync(parts.Append(bom.ItemId), ct);
        var levels = await _scope.LevelsAsync(parts, ct);
        var made = await _scope.WithBomAsync(parts, ct);
        var item = items.GetValueOrDefault(bom.ItemId);
        var lines = bom.Lines.Select(l => new BomLineDto
        {
            ComponentId = l.ComponentId,
            ComponentNumber = items.GetValueOrDefault(l.ComponentId)?.Number ?? string.Empty,
            ComponentName = items.GetValueOrDefault(l.ComponentId)?.Name ?? _scope.Gone,
            Unit = items.GetValueOrDefault(l.ComponentId)?.UnitLabel ?? string.Empty,
            Quantity = l.Quantity,
            HasBom = made.Contains(l.ComponentId),
            UnitCost = ProductionScope.CostOf(l.ComponentId, levels, items),
        }).ToList();
        return new BomDto
        {
            ItemId = bom.ItemId,
            Revision = bom.Revision,
            ItemNumber = item?.Number ?? string.Empty,
            ItemName = item?.Name ?? _scope.Gone,
            Unit = item?.UnitLabel ?? string.Empty,
            Notes = bom.Notes,
            Components = lines.Count,
            IsGone = item is not { Kind: ItemKind.Goods },
            Lines = lines,
            UnitCost = BomRules.UnitCost(lines.Select(l => (l.Quantity, l.UnitCost)), 1m),
            Updated = bom.UpdateDate,
        };
    }

    // ------------------------------------------------------------------------------------------------------------- writing

    /// <summary>Saves the whole bill of an article, a new one or the one it has. Orders that were made before keep their components.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>unknown_item</c>, <c>not_goods</c>, <c>bom_empty</c>, <c>quantity</c>, <c>bom_twice</c>, <c>bom_circle</c>, <c>too_long</c>.</exception>
    /// <exception cref="BizConflictException">The bill has another revision.</exception>
    public Task<BomDto> SaveAsync(Guid itemId, BomInput input, long? revision = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return ChangeAsync(itemId, revision, _ => input, ct);
    }

    /// <summary>Changes the note of a bill.</summary>
    /// <exception cref="BizException">As <see cref="SaveAsync"/>; <c>not_found</c>.</exception>
    /// <exception cref="BizConflictException">The bill has another revision.</exception>
    public Task<BomDto> SetNotesAsync(Guid itemId, string? notes, long? revision = null, CancellationToken ct = default) =>
        ChangeAsync(itemId, revision, bill => (bill ?? throw NotFound()) with { Notes = notes }, ct);

    /// <summary>Adds a component or changes the one <paramref name="replaces"/> names; the first one makes the bill.</summary>
    /// <exception cref="BizException">As <see cref="SaveAsync"/>.</exception>
    /// <exception cref="BizConflictException">The bill has another revision.</exception>
    public Task<BomDto> SetLineAsync(Guid itemId, Guid? replaces, BomLineInput line, long? revision = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(line);
        return ChangeAsync(
            itemId,
            revision,
            bill =>
            {
                var lines = (bill?.Lines ?? []).ToList();
                var place = replaces is { } old ? lines.FindIndex(l => l.ComponentId == old) : -1;
                if (place >= 0)
                {
                    lines[place] = line;
                }
                else
                {
                    lines.Add(line);
                }

                return (bill ?? new BomInput()) with { Lines = lines };
            },
            ct);
    }

    /// <summary>Takes a component out; the last one stays, a bill without any is deleted instead.</summary>
    /// <exception cref="BizException">As <see cref="SaveAsync"/>; <c>not_found</c>.</exception>
    /// <exception cref="BizConflictException">The bill has another revision.</exception>
    public Task<BomDto> RemoveLineAsync(Guid itemId, Guid componentId, long? revision = null, CancellationToken ct = default) =>
        ChangeAsync(itemId, revision, bill => (bill ?? throw NotFound()) with { Lines = [.. bill.Lines.Where(l => l.ComponentId != componentId)] }, ct);

    /// <summary>Deletes the bill of an article. Orders that were made of it go on.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    /// <exception cref="BizConflictException">The bill has another revision.</exception>
    public async Task DeleteAsync(Guid itemId, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(ProductionModule.Boms);
        Db.ChangeTracker.Clear();
        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        await Db.LockAllAsync<Bom>(ct);
        var bom = await Db.Bom.Include(b => b.Lines).FirstOrDefaultAsync(b => b.ItemId == itemId, ct) ?? throw NotFound();
        Db.ExpectRevision(bom, revision);
        Db.Bom.Remove(bom);
        await Db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static BizException NotFound() => new("not_found", "production.Error.BomNotFound");

    private async Task<BomDto> ChangeAsync(Guid itemId, long? revision, Func<BomInput?, BomInput> change, CancellationToken ct)
    {
        _scope.Demand(ProductionModule.Boms);
        Db.ChangeTracker.Clear();
        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        await Db.LockAllAsync<Bom>(ct);
        var bom = await Db.Bom.Include(b => b.Lines.OrderBy(l => l.Id)).FirstOrDefaultAsync(b => b.ItemId == itemId, ct);
        if (bom is not null)
        {
            Db.ExpectRevision(bom, revision);
        }
        else if (revision > 0)
        {
            throw NotFound();
        }

        var input = change(bom is null ? null : new BomInput { Notes = bom.Notes, Lines = [.. bom.Lines.Select(l => new BomLineInput(l.ComponentId, l.Quantity))] });
        var notes = ProductionScope.Clean(input.Notes, Bom.NotesLength, nameof(BomInput.Notes));
        await CheckAsync(itemId, input.Lines, [.. (bom?.Lines ?? []).Select(l => l.ComponentId)], ct);
        if (bom is null)
        {
            bom = new Bom { ItemId = itemId };
            Db.Bom.Add(bom);
        }

        bom.Notes = notes;
        foreach (var gone in bom.Lines.Where(l => input.Lines.All(i => i.ComponentId != l.ComponentId)).ToList())
        {
            Db.BomLine.Remove(gone);
        }

        foreach (var line in input.Lines)
        {
            var quantity = StockRules.Round(line.Quantity);
            if (bom.Lines.FirstOrDefault(l => l.ComponentId == line.ComponentId) is { } known)
            {
                known.Quantity = quantity;
            }
            else
            {
                bom.Lines.Add(new BomLine { ComponentId = line.ComponentId, Quantity = quantity });
            }
        }

        if (bom.Id != 0 && Db.ChangeTracker.HasChanges())
        {
            // a change of a component is a change of the bill: an old revision of another page is a conflict
            Db.Entry(bom).Property(nameof(Kernel.Data.BizEntity.UpdateDate)).IsModified = true;
        }

        await Db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await FindSavedAsync(itemId, ct);
    }

    private async Task<BomDto> FindSavedAsync(Guid itemId, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        return await DtoAsync(await Db.Bom.AsNoTracking().Include(b => b.Lines.OrderBy(l => l.Id)).FirstAsync(b => b.ItemId == itemId, ct), ct);
    }

    /// <summary>
    /// Refuses a bill that is none. Whether a component is there, and goods, is asked only of those that are new to it: of two that were deleted one can be taken out after
    /// the other.
    /// </summary>
    private async Task CheckAsync(Guid itemId, IReadOnlyList<BomLineInput> lines, HashSet<Guid> known, CancellationToken ct)
    {
        const string field = nameof(BomInput.Lines);
        var items = await _scope.ItemsAsync(lines.Select(l => l.ComponentId).Append(itemId), ct);
        if (!items.TryGetValue(itemId, out var item))
        {
            throw ProductionScope.Error("unknown_item", "production.Error.ItemUnknown", nameof(BomDto.ItemId));
        }

        if (item.Kind != ItemKind.Goods)
        {
            throw ProductionScope.Error("not_goods", "production.Error.ServiceNotMade", nameof(BomDto.ItemId), item.Name);
        }

        string NameOf(Guid? id) => id is { } given && items.TryGetValue(given, out var found) ? found.Name : _scope.Gone;
        switch (BomRules.Check(itemId, [.. lines.Select(l => new BomPart(l.ComponentId, l.Quantity))], await _scope.TreeAsync(itemId, ct)))
        {
            case { Problem: BomProblem.Empty }:
                throw ProductionScope.Error("bom_empty", "production.Error.BomEmpty", field);
            case { Problem: BomProblem.Quantity } wrong:
                throw ProductionScope.Error("quantity", "production.Error.ComponentQuantity", nameof(BomLineInput.Quantity), NameOf(wrong.Component), BomRules.MaxQuantity);
            case { Problem: BomProblem.Twice } twice:
                throw ProductionScope.Error("bom_twice", "production.Error.BomTwice", nameof(BomLineInput.ComponentId), NameOf(twice.Component));
            case { Problem: BomProblem.Circle } circle:
                throw ProductionScope.Error("bom_circle", "production.Error.BomCircle", nameof(BomLineInput.ComponentId), item.Name, NameOf(circle.Component));
        }

        var added = lines.Select(l => l.ComponentId).Where(c => !known.Contains(c)).ToList();
        if (added.Any(c => !items.ContainsKey(c)))
        {
            throw ProductionScope.Error("unknown_item", "production.Error.ComponentUnknown", nameof(BomLineInput.ComponentId));
        }

        if (added.Select(c => items[c]).FirstOrDefault(i => i.Kind != ItemKind.Goods) is { } service)
        {
            throw ProductionScope.Error("not_goods", "production.Error.ServiceNoComponent", nameof(BomLineInput.ComponentId), service.Name);
        }
    }
}

/// <summary>The bills for <c>GET changes</c> (K-16): the DTO of <c>GET production/boms/{itemId}</c>.</summary>
internal sealed class BomChangeRecords(BomService boms) : IChangeRecords
{
    public string RecordType => ProductionNames.BomRecord;

    public string? ReadPermission => ProductionModule.Read;

    public Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) => boms.ReadAsync(ids, ct);
}
