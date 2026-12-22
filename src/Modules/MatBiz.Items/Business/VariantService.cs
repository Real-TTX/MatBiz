using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MatBiz.Items.Business;

/// <summary>
/// Variants (port of generation 2's <c>VariantService</c>): a main item names its attributes and their values; every combination can become
/// a variant, an item of its own (number, GTIN, price, stock) below the main item, named after it (<c>Shirt – M / Rot</c>). A variant has no
/// variants; at most <see cref="MaxOptions"/> attributes with <see cref="MaxValues"/> values each and <see cref="MaxCombinations"/> combinations.
/// </summary>
public sealed class VariantService
{
    public const int MaxOptions = 3;
    public const int MaxValues = 20;
    public const int MaxCombinations = 100;
    public const int MaxLength = 40;

    private readonly ItemContext _context;
    private readonly ItemService _items;

    internal VariantService(ItemContext context, ItemService items)
    {
        _context = context;
        _items = items;
    }

    /// <summary>The variants of a main item, by number; empty for any other.</summary>
    public async Task<IReadOnlyList<ItemListItem>> ListAsync(Guid itemId, CancellationToken ct = default)
    {
        if (_context.Actor.CompanyId is null)
        {
            return [];
        }

        _context.Demand(ItemsModule.Read);
        var parent = await _context.Db.Item.AsNoTracking().Where(i => i.AppId == itemId).Select(i => new { i.Id, i.VariantOptions }).FirstOrDefaultAsync(ct);
        if (parent is null)
        {
            return [];
        }

        var options = VariantJson.Options(parent.VariantOptions);
        var sees = _context.SeesPurchasePrices;
        var rows = await _context.Db.Item.AsNoTracking().Where(i => i.ParentId == parent.Id).OrderBy(i => i.Number).ToListAsync(ct);
        return [.. rows.Select(i => new ItemListItem
        {
            Id = i.AppId,
            Number = i.Number,
            Kind = i.Kind,
            Status = i.Status,
            Name = i.Name,
            Unit = i.Unit,
            SalesPrice = i.SalesPrice,
            PriceMode = i.PriceMode,
            PurchasePrice = sees ? i.PurchasePrice : null,
            RateClass = i.RateClass,
            Gtin = i.Gtin,
            ParentId = itemId,
            Variant = VariantJson.Label(VariantJson.Values(i.VariantValues), options),
            Revision = i.Revision,
        })];
    }

    /// <summary>
    /// Sets the attributes of a main item. Existing variants keep their values; an attribute that only got another name (<see cref="Renames"/>)
    /// gets it in them too, so they stay the variants of their combinations.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>is_variant</c>, <c>invalid</c> (field <c>Options</c>).</exception>
    public async Task<ItemDto> SetOptionsAsync(Guid itemId, VariantOptionsInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(ItemsModule.Write);
        var item = await _items.FindAsync(itemId, ct);
        if (item.ParentId is not null)
        {
            throw ItemService.Error("is_variant", "items.Error.VariantOfVariant", nameof(VariantOptionsInput.Options));
        }

        var clean = (input.Options ?? [])
            .Select(o => new VariantOption(
                o?.Name?.Trim() ?? string.Empty,
                [.. (o?.Values ?? []).Select(v => v?.Trim() ?? string.Empty).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)]))
            .Where(o => o.Name.Length > 0 || o.Values.Count > 0)
            .ToList();
        if (clean.Any(o => o.Name.Length is 0 or > MaxLength || o.Values.Count == 0 || o.Values.Any(v => v.Length > MaxLength)))
        {
            throw ItemService.Error("invalid", "items.Error.VariantOption", nameof(VariantOptionsInput.Options), MaxLength);
        }

        if (clean.Count > MaxOptions || clean.Any(o => o.Values.Count > MaxValues))
        {
            throw ItemService.Error("invalid", "items.Error.VariantLimits", nameof(VariantOptionsInput.Options), MaxOptions, MaxValues);
        }

        if (clean.GroupBy(o => o.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
        {
            throw ItemService.Error("invalid", "items.Error.VariantTwice", nameof(VariantOptionsInput.Options));
        }

        if (clean.Aggregate(1, (n, o) => n * o.Values.Count) > MaxCombinations)
        {
            throw ItemService.Error("invalid", "items.Error.VariantCombinations", nameof(VariantOptionsInput.Options), MaxCombinations);
        }

        // not while variants are being made: they would get the old names, and the next run would make them all again
        await using var tx = await LockAsync(item, ct);
        var renames = Renames(VariantJson.Options(item.VariantOptions), clean);
        if (renames.Count > 0)
        {
            foreach (var variant in await _context.Db.Item.Where(i => i.ParentId == item.Id && i.VariantValues != null).ToListAsync(ct))
            {
                var values = VariantJson.Values(variant.VariantValues);
                if (values.Keys.Any(renames.ContainsKey))
                {
                    var renamed = values.Where(v => !renames.ContainsKey(v.Key)).ToDictionary(StringComparer.Ordinal);
                    foreach (var (old, name) in renames.Where(r => values.ContainsKey(r.Key)))
                    {
                        renamed[name] = values[old];
                    }

                    variant.VariantValues = JsonSerializer.Serialize(renamed, VariantJson.Json);
                    await _items.PublishChangedAsync(variant, ct);
                }
            }
        }

        item.VariantOptions = clean.Count == 0 ? null : JsonSerializer.Serialize(clean, VariantJson.Json);
        await _items.PublishChangedAsync(item, ct);
        await _context.Db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await _items.GetAsync(itemId, ct))!;
    }

    /// <summary>
    /// The attributes that only got another name, old to new: written in other capitals, or gone while the new name stands at its place and has
    /// at least one of its values (<c>Grösse</c> S, M, L becomes <c>Größe</c> S, M, L, XL).
    /// </summary>
    internal static IReadOnlyDictionary<string, string> Renames(IReadOnlyList<VariantOption> before, IReadOnlyList<VariantOption> after)
    {
        var renames = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < before.Count; i++)
        {
            var old = before[i];
            if (after.FirstOrDefault(o => Same(o.Name, old.Name)) is { } kept)
            {
                if (kept.Name != old.Name)
                {
                    renames[old.Name] = kept.Name;
                }
            }
            else if (i < after.Count && !before.Any(o => Same(o.Name, after[i].Name)) && after[i].Values.Intersect(old.Values, StringComparer.OrdinalIgnoreCase).Any())
            {
                renames[old.Name] = after[i].Name;
            }
        }

        return renames;

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Creates the variants that are missing for the combinations of the attributes, all or none; returns those it made.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>is_variant</c>, <c>no_options</c>.</exception>
    public async Task<IReadOnlyList<ItemDto>> GenerateAsync(Guid itemId, CancellationToken ct = default)
    {
        _context.Demand(ItemsModule.Write);
        var parent = await _items.FindAsync(itemId, ct);
        if (parent.ParentId is not null)
        {
            throw new BizException("is_variant", "items.Error.VariantOfVariant");
        }

        // one at a time per main item: a second click finds the combinations the first one made, and the attributes are those the variants have
        await using var tx = await LockAsync(parent, ct);
        var options = VariantJson.Options(parent.VariantOptions);
        if (options.Count == 0)
        {
            throw new BizException("no_options", "items.Error.NoOptions");
        }

        var existing = (await _context.Db.Item.AsNoTracking().Where(i => i.ParentId == parent.Id).Select(i => i.VariantValues).ToListAsync(ct))
            .Select(v => Key(VariantJson.Values(v), options)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var made = new List<ItemDto>();
        var purchase = _context.SeesPurchasePrices ? parent.PurchasePrice : null;
        var category = parent.CategoryId is { } c ? await _context.Db.ItemCategory.Where(x => x.Id == c).Select(x => (Guid?)x.AppId).FirstOrDefaultAsync(ct) : null;
        foreach (var combination in Combinations(options))
        {
            if (!existing.Add(Key(combination, options)))
            {
                continue;
            }

            var name = $"{parent.Name} \u2013 {VariantJson.Label(combination, options)}";
            var input = new ItemInput
            {
                Kind = parent.Kind,
                Status = parent.Status,
                Name = name.Length > Models.Item.NameLength ? name[..Models.Item.NameLength] : name,
                ShortDescription = parent.ShortDescription,
                Description = parent.Description,
                CategoryId = category,
                Unit = parent.Unit,
                SalesPrice = parent.SalesPrice,
                PriceMode = parent.PriceMode,
                PurchasePrice = purchase,
                RateClass = parent.RateClass,
                TracksStock = parent.TracksStock,
                WeightKg = parent.WeightKg,
                LengthCm = parent.LengthCm,
                WidthCm = parent.WidthCm,
                HeightCm = parent.HeightCm,
                PackagingUnit = parent.PackagingUnit,
                Manufacturer = parent.Manufacturer,
                CustomsTariff = parent.CustomsTariff,
                CountryOfOrigin = parent.CountryOfOrigin,
                Tags = parent.Tags,
            };
            made.Add(await _items.CreateAsync(input, parent, JsonSerializer.Serialize(combination, VariantJson.Json), ct));
        }

        await tx.CommitAsync(ct);
        return made;
    }

    /// <summary>Holds a main item, read anew, until the transaction ends: its attributes and its variants change one after the other.</summary>
    /// <exception cref="BizException"><c>not_found</c>: deleted in the meantime.</exception>
    private async Task<IDbContextTransaction> LockAsync(Models.Item item, CancellationToken ct)
    {
        var tx = await _context.Db.Database.BeginTransactionAsync(ct);
        try
        {
            return await _context.Db.LockAsync(item, ct) ? tx : throw new BizException("not_found", "items.Error.NotFound");
        }
        catch
        {
            await tx.DisposeAsync();
            throw;
        }
    }

    private static string Key(IReadOnlyDictionary<string, string> values, IReadOnlyList<VariantOption> options) =>
        string.Join("\u001f", options.Select(o => VariantJson.Value(values, o.Name) ?? string.Empty));

    private static IEnumerable<Dictionary<string, string>> Combinations(IReadOnlyList<VariantOption> options)
    {
        IEnumerable<Dictionary<string, string>> result = [new Dictionary<string, string>(StringComparer.Ordinal)];
        foreach (var option in options)
        {
            result = result.SelectMany(r => option.Values.Select(v => new Dictionary<string, string>(r, StringComparer.Ordinal) { [option.Name] = v }));
        }

        return result;
    }
}

/// <summary>The attributes and values of variants as JSON (<c>jsonb</c> columns).</summary>
internal static class VariantJson
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<VariantOption> Options(string? json) =>
        string.IsNullOrEmpty(json) ? [] : JsonSerializer.Deserialize<List<VariantOption>>(json, Json) ?? [];

    public static IReadOnlyDictionary<string, string> Values(string? json) =>
        string.IsNullOrEmpty(json) ? new Dictionary<string, string>() : JsonSerializer.Deserialize<Dictionary<string, string>>(json, Json) ?? [];

    /// <summary>The value of an attribute, its name in any capitals; null when the variant has none.</summary>
    public static string? Value(IReadOnlyDictionary<string, string> values, string name) =>
        values.GetValueOrDefault(name) ?? values.FirstOrDefault(v => string.Equals(v.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>The values of a variant as text, in the order of the attributes of its main item (<c>M / Rot</c>).</summary>
    public static string Label(IReadOnlyDictionary<string, string> values, IReadOnlyList<VariantOption> options) =>
        string.Join(" / ", options.Count == 0 ? values.Values : options.Select(o => Value(values, o.Name)).OfType<string>());
}
