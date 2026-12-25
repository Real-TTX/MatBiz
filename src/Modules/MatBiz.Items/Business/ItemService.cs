using System.Text.RegularExpressions;
using MatBiz.Contracts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Domain;
using MatBiz.Domain.Items;
using MatBiz.Items.Models;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Lists;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Items.Business;

/// <summary>
/// The items of the actor's company (port of generation 2's <c>ProductService</c>): list, read, create, change, delete. Every rule says no with
/// a <see cref="BizException"/> at its field; a number comes from the range of the kind (<c>items.goods</c>, <c>items.service</c>) unless one
/// is typed, which must be unique in the company. The purchase price is read and written only with <see cref="ItemsModule.PurchasePrices"/>.
/// </summary>
public sealed partial class ItemService
{
    /// <summary>The id of the list of items (saved views are kept under it).</summary>
    public const string ListId = "items.items";

    private readonly ItemContext _context;

    internal ItemService(ItemContext context)
    {
        _context = context;
    }

    /// <summary>Whether the actor sees and changes purchase prices and margins.</summary>
    public bool SeesPurchasePrices => _context.SeesPurchasePrices;

    /// <summary>Whether the actor may create and change items.</summary>
    public bool CanWrite => _context.Actor.Has(ItemsModule.Write);

    /// <summary>Whether the actor may delete items.</summary>
    public bool CanDelete => _context.Actor.Has(ItemsModule.Delete);

    /// <summary>Whether price groups exist (the module contacts is on).</summary>
    public bool HasPriceGroups => _context.HasPriceGroups;

    /// <summary>The units of the company (inactive ones too: an item may still carry one).</summary>
    public Task<IReadOnlyList<LookupValueDto>> UnitsAsync(CancellationToken ct = default) => _context.UnitsAsync(ct);

    /// <summary>The rate classes an item may carry.</summary>
    public Task<IReadOnlyList<string>> RateClassesAsync(CancellationToken ct = default) => _context.RateClassesAsync(ct);

    /// <summary>Today in the company (the default day of a price).</summary>
    public Task<DateOnly> TodayAsync(CancellationToken ct = default) => _context.TodayAsync(ct);

    /// <summary>What a new item starts with (the rate class one the country knows, X-04), and whether the company keeps purchase prices.</summary>
    public async Task<ItemDefaultsDto> DefaultsAsync(CancellationToken ct = default) => new(
        await _context.DefaultRateClassAsync(ct),
        _context.DefaultPriceMode,
        await _context.DefaultUnitAsync(ItemKind.Goods, ct),
        await _context.DefaultUnitAsync(ItemKind.Service, ct),
        _context.UsesPurchasePrices);

    /// <summary>The name of a rate class where the country of the company has one of its own (X-04); null for the general name.</summary>
    public Task<string?> RateClassNameAsync(string rateClass, CancellationToken ct = default) => _context.RateClassNameAsync(rateClass, ct);

    // ------------------------------------------------------------------------------------------------------------- the list

    /// <summary>What the list of items offers, in the language of the one who acts (the categories of the company among its filters).</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default) =>
        (await SpecAsync(ct)).Describe(_context.Actor.Language);

    /// <summary>One page of the items (search in number, name, GTIN, manufacturer's number; filters <c>kind</c>, <c>status</c>, <c>category</c>).</summary>
    public async Task<PageResult<ItemListItem>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var spec = await SpecAsync(ct);
        if (_context.Actor.CompanyId is null)
        {
            return new PageResult<ItemListItem>([], 0, 0, 1, spec.PageSize);
        }

        _context.Demand(ItemsModule.Read);
        var sees = _context.SeesPurchasePrices;
        var page = await ListRunner.RunAsync(_context.Db.Item.AsNoTracking(), request, spec, Row(sees), ct);
        var rates = await _context.RatesAsync(await _context.TodayAsync(ct), ct);
        return page with { Items = [.. page.Items.Select(row => Finish(row, rates))] };
    }

    /// <summary>One page of the items for <paramref name="query"/>.</summary>
    public Task<PageResult<ItemListItem>> ListAsync(ItemQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return ListAsync(query.ToRequest(), ct);
    }

    private static System.Linq.Expressions.Expression<Func<Item, ItemListItem>> Row(bool sees) => i => new ItemListItem
    {
        Id = i.AppId,
        Number = i.Number,
        Kind = i.Kind,
        Status = i.Status,
        Name = i.Name,
        Category = i.Category != null ? i.Category.Name : null,
        Unit = i.Unit,
        SalesPrice = i.SalesPrice,
        PriceMode = i.PriceMode,
        PurchasePrice = sees ? i.PurchasePrice : null,
        RateClass = i.RateClass,
        Gtin = i.Gtin,
        ParentId = i.Parent != null ? i.Parent.AppId : null,

        // the JSON of the values; Finish makes it the label
        Variant = i.VariantValues,
        Revision = i.Revision,
    };

    private static ItemListItem Finish(ItemListItem row, IReadOnlyDictionary<string, decimal> rates) => row with
    {
        Margin = row.PurchasePrice is null ? null : ItemMath.Margin(Net(row.SalesPrice, row.PriceMode, row.RateClass, rates), row.PurchasePrice),
        Variant = row.Variant is null ? null : VariantJson.Label(VariantJson.Values(row.Variant), []),
    };

    /// <summary>The list with the categories of the company as the options of the filter <c>category</c> (with their subcategories).</summary>
    private async Task<ListSpec<Item>> SpecAsync(CancellationToken ct)
    {
        var language = _context.Actor.Language;
        var categories = _context.Actor.CompanyId is null
            ? []
            : await _context.Db.ItemCategory.AsNoTracking().Select(c => new CategoryRow(c.Id, c.AppId, c.ParentId, c.Name, c.SortOrder)).ToListAsync(ct);
        var tree = CategoryTree.Order(categories);
        var below = CategoryTree.Below(categories);
        var fields = _context.Actor.CompanyId is null ? [] : await _context.CustomFields.FiltersAsync(ItemsModule.ItemType, ct);
        var spec = new ListSpec<Item>
        {
            Id = ListId,
            Title = "items.List.Title",
            Search = (items, text) =>
            {
                var pattern = SqlLike.Contains(text);
                return items.Where(i => EF.Functions.ILike(i.Number, pattern, SqlLike.Escape)
                                        || EF.Functions.ILike(i.Name, pattern, SqlLike.Escape)
                                        || (i.Gtin != null && EF.Functions.ILike(i.Gtin, pattern, SqlLike.Escape))
                                        || (i.ManufacturerNumber != null && EF.Functions.ILike(i.ManufacturerNumber, pattern, SqlLike.Escape)));
            },
            Filters =
            [
                new FilterSpec<Item>(
                    "kind",
                    "items.List.Filter.Kind",
                    [new FilterOptionDto("goods", "items.Kind.Goods"), new FilterOptionDto("service", "items.Kind.Service")],
                    (items, value) => value == "service" ? items.Where(i => i.Kind == ItemKind.Service) : items.Where(i => i.Kind == ItemKind.Goods)),
                new FilterSpec<Item>(
                    "status",
                    "items.List.Filter.Status",
                    [
                        new FilterOptionDto("active", "items.Status.Active"),
                        new FilterOptionDto("inactive", "items.Status.Inactive"),
                        new FilterOptionDto("discontinued", "items.Status.Discontinued"),
                    ],
                    (items, value) => items.Where(i => i.Status == (value == "inactive" ? ItemStatus.Inactive : value == "discontinued" ? ItemStatus.Discontinued : ItemStatus.Active))),
                new FilterSpec<Item>(
                    "category",
                    Kernel.Texts.Text.In(language, "items.List.Filter.Category"),
                    [.. tree.Select(c => new FilterOptionDto(c.Row.AppId.ToString("D"), new string('\u00a0', c.Depth * 2) + c.Row.Name))],
                    (items, value) =>
                    {
                        var ids = Guid.TryParse(value, out var id) && below.TryGetValue(id, out var found) ? found : [];
                        return items.Where(i => i.CategoryId != null && ids.Contains(i.CategoryId.Value));
                    }) { Literal = true },
            ],
            Sorts =
            [
                SortSpec<Item>.By("number", "items.List.Sort.Number", i => i.Number),
                SortSpec<Item>.By("name", "items.List.Sort.Name", i => i.Name),
                SortSpec<Item>.By("price", "items.List.Sort.Price", i => i.SalesPrice),
                SortSpec<Item>.By("updated", "items.List.Sort.Updated", i => i.UpdateDate),
            ],
            DefaultSort = "number",
            Columns =
            [
                new ColumnSpec("number", "items.Column.Number", Fixed: true),
                new ColumnSpec("name", "items.Column.Name", Fixed: true),
                new ColumnSpec("category", "items.Column.Category"),
                new ColumnSpec("unit", "items.Column.Unit"),
                new ColumnSpec("price", "items.Column.Price", Numeric: true),
                .. _context.SeesPurchasePrices
                    ? (ColumnSpec[])[new ColumnSpec("purchase", "items.Column.Purchase", Visible: false, Numeric: true), new ColumnSpec("margin", "items.Column.Margin", Numeric: true)]
                    : [],
                new ColumnSpec("status", "items.Column.Status"),
                new ColumnSpec("gtin", "items.Column.Gtin", Visible: false),
            ],
        };
        return spec.WithCustomFields(ItemsModule.ItemType, i => i.CustomValues, fields);
    }

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>An item of the company; null when there is none with this id (or it is deleted).</summary>
    public async Task<ItemDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        if (_context.Actor.CompanyId is null)
        {
            return null;
        }

        _context.Demand(ItemsModule.Read);
        var item = await _context.Db.Item.AsNoTracking().Include(i => i.Category).Include(i => i.Parent).FirstOrDefaultAsync(i => i.AppId == id, ct);
        return item is null ? null : await DtoAsync(item, ct);
    }

    /// <summary>The item with exactly this number; null when there is none.</summary>
    public async Task<ItemDto?> GetByNumberAsync(string number, CancellationToken ct = default)
    {
        if (_context.Actor.CompanyId is null || string.IsNullOrWhiteSpace(number))
        {
            return null;
        }

        var trimmed = number.Trim();
        var id = await _context.Db.Item.AsNoTracking().Where(i => i.Number == trimmed).Select(i => (Guid?)i.AppId).FirstOrDefaultAsync(ct);
        return id is { } found ? await GetAsync(found, ct) : null;
    }

    /// <summary>The items of <paramref name="ids"/> that exist (for <c>GET changes</c>).</summary>
    public async Task<IReadOnlyList<ItemDto>> ManyAsync(IReadOnlyList<Guid> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (_context.Actor.CompanyId is null || ids.Count == 0 || !_context.Actor.Has(ItemsModule.Read))
        {
            return [];
        }

        var items = await _context.Db.Item.AsNoTracking().Include(i => i.Category).Include(i => i.Parent).Where(i => ids.Contains(i.AppId)).ToListAsync(ct);
        var result = new List<ItemDto>(items.Count);
        foreach (var item in items)
        {
            result.Add(await DtoAsync(item, ct));
        }

        return result;
    }

    /// <summary>The number the next item of <paramref name="kind"/> would get (the draft of a form), without taking it.</summary>
    public async Task<string> PeekNumberAsync(ItemKind kind, CancellationToken ct = default) =>
        await _context.Numbers.PeekAsync(RangeOf(kind), await _context.TodayAsync(ct), ct);

    // ------------------------------------------------------------------------------------------------------------- changing

    /// <summary>Creates an item and publishes <see cref="ItemsModule.CreatedEvent"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>required</c>, <c>too_long</c>, <c>negative</c>, <c>invalid</c>,
    /// <c>unknown_unit</c>, <c>unknown_rate_class</c>, <c>unknown_category</c>, <c>invalid_gtin</c>, <c>number_taken</c> …</exception>
    public Task<ItemDto> CreateAsync(ItemInput input, CancellationToken ct = default) => CreateAsync(input, null, null, ct);

    /// <summary>Creates an item, a variant of <paramref name="parent"/> with <paramref name="variantValues"/> when given.</summary>
    internal async Task<ItemDto> CreateAsync(ItemInput input, Item? parent, string? variantValues, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(ItemsModule.Write);
        _ = _context.Company;
        var item = new Item
        {
            AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7(),
            RateClass = _context.DefaultRateClass,
            PriceMode = _context.DefaultPriceMode,
            ParentId = parent?.Id,
            VariantValues = variantValues,
        };
        await ApplyAsync(item, input, isNew: true, ct);

        // a variant starts with the custom values of its main item, like every other value it takes from there
        var custom = await _context.CustomFields.ValidateAsync(ItemsModule.ItemType, CustomInput(input), parent?.CustomValues, ct);
        ThrowCustom(custom);
        item.CustomValues = custom.Json;

        // the variants of one call are made in one transaction (VariantService): it is the caller's then
        var db = _context.Db;
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        var typed = Clean(input.Number);
        if (typed is null)
        {
            item.Number = await _context.Numbers.NextAsync(db, RangeOf(item.Kind), await _context.TodayAsync(ct), ct);
        }
        else
        {
            await CheckNumberAsync(typed, null, ct);
            item.Number = typed;
        }

        db.Item.Add(item);
        db.Publish(ItemsModule.CreatedEvent, 1, Event(item, parent?.AppId));
        await db.SaveChangesAsync(ct);
        if (tx is not null)
        {
            await tx.CommitAsync(ct);
        }

        return (await GetAsync(item.AppId, ct))!;
    }

    /// <summary>
    /// Changes an item (with <paramref name="revision"/> the caller saw) and publishes <see cref="ItemsModule.UpdatedEvent"/>. Without
    /// <see cref="ItemsModule.PurchasePrices"/> the purchase price stays as it is.
    /// </summary>
    /// <exception cref="BizException">As <see cref="CreateAsync(ItemInput, CancellationToken)"/>, and <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task<ItemDto> UpdateAsync(Guid id, ItemInput input, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(ItemsModule.Write);
        var item = await FindAsync(id, ct);
        _context.Db.ExpectRevision(item, revision);
        await ApplyAsync(item, input, isNew: false, ct);
        var custom = await _context.CustomFields.ValidateAsync(ItemsModule.ItemType, CustomInput(input), item.CustomValues, ct);
        ThrowCustom(custom);
        item.CustomValues = custom.Json;
        if (Clean(input.Number) is { } typed && typed != item.Number)
        {
            await CheckNumberAsync(typed, item.Id, ct);
            item.Number = typed;
        }

        _context.Db.Publish(ItemsModule.UpdatedEvent, 1, Event(item, await ParentAppIdAsync(item, ct)));
        await _context.Db.SaveChangesAsync(ct);
        return (await GetAsync(item.AppId, ct))!;
    }

    /// <summary>Deletes an item softly (its number stays taken) and publishes <see cref="ItemsModule.DeletedEvent"/>; a main item with variants stays.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>no_company</c>, <c>conflict</c>, <c>has_variants</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _context.Demand(ItemsModule.Delete);
        var item = await FindAsync(id, ct);
        _context.Db.ExpectRevision(item, revision);
        if (await _context.Db.Item.AnyAsync(i => i.ParentId == item.Id, ct))
        {
            throw new BizException("has_variants", "items.Error.HasVariants");
        }

        _context.Db.Item.Remove(item);
        _context.Db.Publish(ItemsModule.DeletedEvent, 1, Event(item, await ParentAppIdAsync(item, ct)));
        await _context.Db.SaveChangesAsync(ct);
    }

    /// <summary>Publishes <see cref="ItemsModule.UpdatedEvent"/> for an item whose prices or pictures changed (saved with the next save).</summary>
    internal async Task PublishChangedAsync(Item item, CancellationToken ct) =>
        _context.Db.Publish(ItemsModule.UpdatedEvent, 1, Event(item, await ParentAppIdAsync(item, ct)));

    /// <summary>A tracked item of the company.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>not_found</c>.</exception>
    internal async Task<Item> FindAsync(Guid id, CancellationToken ct)
    {
        _ = _context.Company;
        return await _context.Db.Item.FirstOrDefaultAsync(i => i.AppId == id, ct)
               ?? throw new BizException("not_found", "items.Error.NotFound");
    }

    // ------------------------------------------------------------------------------------------------------------- the rules

    [GeneratedRegex("^[0-9]{6,11}$", RegexOptions.CultureInvariant)]
    private static partial Regex CustomsPattern();

    [GeneratedRegex("^[A-Z]{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex CountryPattern();

    /// <summary>Checks <paramref name="input"/> and writes it into <paramref name="item"/>; a service drops what only goods have.</summary>
    private async Task ApplyAsync(Item item, ItemInput input, bool isNew, CancellationToken ct)
    {
        var name = Clean(input.Name) ?? throw Error("required", "items.Error.NameRequired", nameof(ItemInput.Name));
        TooLong(name, Item.NameLength, nameof(ItemInput.Name));
        var shortText = Clean(input.ShortDescription);
        TooLong(shortText, Item.ShortLength, nameof(ItemInput.ShortDescription));
        var description = input.Description?.Trim() is { Length: > 0 } longText ? longText : null;
        TooLong(description, Item.DescriptionLength, nameof(ItemInput.Description));
        NotNegative(input.SalesPrice, nameof(ItemInput.SalesPrice));
        if (_context.SeesPurchasePrices)
        {
            NotNegative(input.PurchasePrice, nameof(ItemInput.PurchasePrice));
        }

        var goods = input.Kind == ItemKind.Goods;
        var unit = await UnitAsync(input.Unit, isNew ? null : item.Unit, input.Kind, ct);
        var rateClass = Clean(input.RateClass) ?? (isNew ? await _context.DefaultRateClassAsync(ct) : item.RateClass);
        if (!(await _context.RateClassesAsync(ct)).Contains(rateClass, StringComparer.Ordinal))
        {
            throw Error("unknown_rate_class", "items.Error.RateClass", nameof(ItemInput.RateClass));
        }

        var gtin = goods && Clean(input.Gtin) is { } typedGtin ? Gtin.Clean(typedGtin) : null;
        if (gtin is not null && !Gtin.IsValid(gtin))
        {
            throw Error("invalid_gtin", "items.Error.Gtin", nameof(ItemInput.Gtin));
        }

        if (goods)
        {
            NotNegative(input.WeightKg, nameof(ItemInput.WeightKg));
            NotNegative(input.LengthCm, nameof(ItemInput.LengthCm));
            NotNegative(input.WidthCm, nameof(ItemInput.WidthCm));
            NotNegative(input.HeightCm, nameof(ItemInput.HeightCm));
        }

        if (goods && input.PackagingUnit is <= 0)
        {
            throw Error("invalid", "items.Error.PackagingUnit", nameof(ItemInput.PackagingUnit));
        }

        var customs = goods ? Clean(input.CustomsTariff)?.Replace(" ", string.Empty, StringComparison.Ordinal) : null;
        if (customs is not null && !CustomsPattern().IsMatch(customs))
        {
            throw Error("invalid", "items.Error.CustomsTariff", nameof(ItemInput.CustomsTariff));
        }

        var country = goods ? Clean(input.CountryOfOrigin)?.ToUpperInvariant() : null;
        if (country is not null && !CountryPattern().IsMatch(country))
        {
            throw Error("invalid", "items.Error.Country", nameof(ItemInput.CountryOfOrigin));
        }

        var manufacturer = Clean(input.Manufacturer);
        TooLong(manufacturer, Item.TextLength, nameof(ItemInput.Manufacturer));
        var mpn = Clean(input.ManufacturerNumber);
        TooLong(mpn, Item.MpnLength, nameof(ItemInput.ManufacturerNumber));
        var remarks = input.Remarks?.Trim() is { Length: > 0 } r ? r : null;
        TooLong(remarks, Item.RemarksLength, nameof(ItemInput.Remarks));
        long? categoryId = null;
        if (input.CategoryId is { } category)
        {
            categoryId = await _context.Db.ItemCategory.Where(c => c.AppId == category).Select(c => (long?)c.Id).FirstOrDefaultAsync(ct)
                         ?? throw Error("unknown_category", "items.Error.Category", nameof(ItemInput.CategoryId));
        }

        if (!isNew && item.Kind != input.Kind && item.ParentId is null && await _context.Db.Item.AnyAsync(i => i.ParentId == item.Id, ct))
        {
            throw Error("has_variants", "items.Error.KindWithVariants", nameof(ItemInput.Kind));
        }

        item.Kind = input.Kind;
        item.Status = input.Status;
        item.Name = name;
        item.ShortDescription = shortText;
        item.Description = description;
        item.CategoryId = categoryId;
        item.Unit = unit;
        item.SalesPrice = input.SalesPrice;
        item.PriceMode = input.PriceMode ?? (isNew ? _context.DefaultPriceMode : item.PriceMode);
        if (_context.SeesPurchasePrices)
        {
            item.PurchasePrice = input.PurchasePrice;
        }

        item.RateClass = rateClass;

        // a service is never counted in stock and has no GTIN, weight, measures or customs data
        item.TracksStock = goods && (input.TracksStock ?? true);
        item.Gtin = gtin;
        item.WeightKg = goods ? input.WeightKg : null;
        item.LengthCm = goods ? input.LengthCm : null;
        item.WidthCm = goods ? input.WidthCm : null;
        item.HeightCm = goods ? input.HeightCm : null;
        item.PackagingUnit = goods ? input.PackagingUnit : null;
        item.CustomsTariff = customs;
        item.CountryOfOrigin = country;
        item.Manufacturer = manufacturer;
        item.ManufacturerNumber = mpn;
        item.Tags = [.. (input.Tags ?? []).Select(t => t?.Trim() ?? string.Empty).Where(t => t.Length is > 0 and <= Item.TagLength)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(Item.TagCount)];
        item.Remarks = remarks;
    }

    /// <summary>The key of the unit: a key or a label of the list (an inactive one only when the item has it already); empty: a fitting default.</summary>
    private async Task<string> UnitAsync(string? typed, string? current, ItemKind kind, CancellationToken ct)
    {
        var units = await _context.UnitsAsync(ct);
        var wanted = Clean(typed);
        if (wanted is null)
        {
            if (current is not null)
            {
                return current;
            }

            return await _context.DefaultUnitAsync(kind, ct)
                   ?? throw Error("unknown_unit", "items.Error.Unit", nameof(ItemInput.Unit));
        }

        var match = units.FirstOrDefault(u => string.Equals(u.Key, wanted, StringComparison.Ordinal))
                    ?? units.FirstOrDefault(u => string.Equals(u.Label, wanted, StringComparison.OrdinalIgnoreCase));
        if (match is null || (!match.Active && match.Key != current))
        {
            throw Error("unknown_unit", "items.Error.Unit", nameof(ItemInput.Unit));
        }

        return match.Key;
    }

    /// <summary>A typed number: at most 40 characters and unique in the company, deleted items included.</summary>
    private async Task CheckNumberAsync(string number, long? itself, CancellationToken ct)
    {
        TooLong(number, Item.NumberLength, nameof(ItemInput.Number));
        if (await _context.Db.Item.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AnyAsync(i => i.Number == number && i.Id != itself, ct))
        {
            throw Error("number_taken", "items.Error.NumberTaken", nameof(ItemInput.Number), number);
        }
    }

    private static Dictionary<string, string[]> CustomInput(ItemInput input) =>
        input.CustomPost is { } posted ? new Dictionary<string, string[]>(posted, StringComparer.Ordinal) : CustomFieldJson.Read(input.CustomFields);

    private static void ThrowCustom(CustomFieldResult result)
    {
        if (result.Errors.Count > 0)
        {
            var (key, error) = result.Errors.First();
            throw new BizException("invalid", error.TextKey, [.. error.Args]) { Field = "cf." + key };
        }
    }

    private async Task<Guid?> ParentAppIdAsync(Item item, CancellationToken ct) =>
        item.ParentId is { } parent ? await _context.Db.Item.Where(i => i.Id == parent).Select(i => (Guid?)i.AppId).FirstOrDefaultAsync(ct) : null;

    internal static string RangeOf(ItemKind kind) => kind == ItemKind.Service ? ItemsModule.ServiceRange : ItemsModule.GoodsRange;

    internal static ItemEvent Event(Item item, Guid? parent) =>
        new(item.AppId, item.Number, item.Kind, item.Name, item.Status, item.Unit, item.RateClass, item.TracksStock, parent);

    private async Task<ItemDto> DtoAsync(Item item, CancellationToken ct)
    {
        var sees = _context.SeesPurchasePrices;
        var variants = item.ParentId is null ? await _context.Db.Item.CountAsync(i => i.ParentId == item.Id, ct) : 0;
        var main = await _context.Db.ItemImage.AsNoTracking().Where(i => i.ItemId == item.Id && i.IsMain).Select(i => (Guid?)i.FileId).FirstOrDefaultAsync(ct);
        return new ItemDto
        {
            Id = item.AppId,
            Number = item.Number,
            Kind = item.Kind,
            Status = item.Status,
            Name = item.Name,
            ShortDescription = item.ShortDescription,
            Description = item.Description,
            CategoryId = item.Category?.AppId,
            Category = item.Category?.Name,
            Unit = item.Unit,
            UnitLabel = await _context.UnitLabelAsync(item.Unit, ct),
            SalesPrice = item.SalesPrice,
            PriceMode = item.PriceMode,
            PurchasePrice = sees ? item.PurchasePrice : null,
            Margin = sees && item.PurchasePrice is not null
                ? ItemMath.Margin(Net(item.SalesPrice, item.PriceMode, item.RateClass, await _context.RatesAsync(await _context.TodayAsync(ct), ct)), item.PurchasePrice)
                : null,
            RateClass = item.RateClass,
            TracksStock = item.TracksStock,
            Gtin = item.Gtin,
            WeightKg = item.WeightKg,
            LengthCm = item.LengthCm,
            WidthCm = item.WidthCm,
            HeightCm = item.HeightCm,
            PackagingUnit = item.PackagingUnit,
            Manufacturer = item.Manufacturer,
            ManufacturerNumber = item.ManufacturerNumber,
            CustomsTariff = item.CustomsTariff,
            CountryOfOrigin = item.CountryOfOrigin,
            Tags = [.. item.Tags],
            Remarks = item.Remarks,
            ParentId = item.Parent?.AppId,
            VariantOptions = VariantJson.Options(item.VariantOptions),
            VariantValues = VariantJson.Values(item.VariantValues),
            VariantCount = variants,
            MainImageFileId = main,
            CustomFields = CustomFieldJson.Element(item.CustomValues),
            Revision = item.Revision,
            Created = item.CreateDate,
            Updated = item.UpdateDate,
        };
    }

    /// <summary>The net sales price: a gross price taken net at the rate of its class today; null without a price or a rate.</summary>
    internal static decimal? Net(decimal? sales, PriceMode mode, string rateClass, IReadOnlyDictionary<string, decimal> rates) =>
        sales is not { } price ? null
        : mode == PriceMode.Net ? price
        : rates.TryGetValue(rateClass, out var percent) ? ItemMath.Convert(price, PriceMode.Gross, PriceMode.Net, percent) : null;

    internal static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    internal static BizException Error(string code, string textKey, string field, params object[] args) => new(code, textKey, args) { Field = field };

    private static void TooLong(string? text, int max, string field)
    {
        if (text is not null && text.Length > max)
        {
            throw Error("too_long", "items.Error.TooLong", field, max);
        }
    }

    private static void NotNegative(decimal? value, string field)
    {
        if (value is < 0)
        {
            throw Error("negative", "items.Error.Negative", field);
        }
    }
}
