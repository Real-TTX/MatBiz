using System.Text.Json;
using MatBiz.Modules.Products.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Products.Services;

/// <summary>An attribute of the variants of an article (Größe) and its values (S, M, L).</summary>
public sealed record VariantOption(string Name, IReadOnlyList<string> Values);

public sealed record VariantOptionsInput(IReadOnlyList<VariantOption> Options);

/// <summary>
/// Variants: a main article names its attributes and their values; every combination can become a variant – a full article of its own (number, EAN,
/// price, stock), linked to the main article and named after it ("Shirt – M / Rot"). Variants have no variants; at most 3 attributes, 20 values each and
/// 100 combinations. Sales, purchasing, stock and invoicing treat a variant like any article.
/// </summary>
public sealed class VariantService(ProductsDbContext db, ProductService products)
{
    public const int MaxOptions = 3;
    public const int MaxValues = 20;
    public const int MaxCombinations = 100;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<VariantOption> OptionsOf(Product p)
        => string.IsNullOrEmpty(p.VariantOptions) ? [] : JsonSerializer.Deserialize<List<VariantOption>>(p.VariantOptions, Json) ?? [];

    public static IReadOnlyDictionary<string, string> ValuesOf(Product p)
        => string.IsNullOrEmpty(p.VariantValues) ? new Dictionary<string, string>() : JsonSerializer.Deserialize<Dictionary<string, string>>(p.VariantValues, Json) ?? [];

    /// <summary>The values of a variant as text, in the order of the attributes of its main article.</summary>
    public static string Label(IReadOnlyDictionary<string, string> values, IReadOnlyList<VariantOption> options)
        => string.Join(" / ", options.Count == 0 ? values.Values : options.Select(o => values.GetValueOrDefault(o.Name)).OfType<string>());

    public Task<List<Product>> VariantsAsync(long parentId, CancellationToken ct = default)
        => db.Product.AsNoTracking().Where(p => p.ParentId == parentId).OrderBy(p => p.Number).ToListAsync(ct);

    /// <summary>Sets the attributes of a main article (only names and values; existing variants keep their values).</summary>
    public async Task<string?> SetOptionsAsync(long productId, IReadOnlyList<VariantOption> options, CancellationToken ct = default)
    {
        var product = await db.Product.FirstOrDefaultAsync(p => p.Id == productId, ct);
        if (product is null)
        {
            return "Den Artikel gibt es nicht (mehr).";
        }

        if (product.ParentId is not null)
        {
            return "Eine Variante hat selbst keine Varianten.";
        }

        var clean = options
            .Select(o => new VariantOption(o.Name?.Trim() ?? "", [.. (o.Values ?? []).Select(v => v?.Trim() ?? "").Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)]))
            .Where(o => o.Name.Length > 0 || o.Values.Count > 0).ToList();
        if (clean.Any(o => o.Name.Length is 0 or > 40 || o.Values.Count == 0 || o.Values.Any(v => v.Length > 40)))
        {
            return "Jedes Merkmal braucht einen Namen und mindestens einen Wert (je höchstens 40 Zeichen).";
        }

        if (clean.Count > MaxOptions || clean.Any(o => o.Values.Count > MaxValues))
        {
            return $"Höchstens {MaxOptions} Merkmale mit je {MaxValues} Werten.";
        }

        if (clean.GroupBy(o => o.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
        {
            return "Jedes Merkmal nur einmal.";
        }

        if (clean.Aggregate(1, (n, o) => n * o.Values.Count) > MaxCombinations)
        {
            return $"Das ergäbe mehr als {MaxCombinations} Varianten.";
        }

        product.VariantOptions = clean.Count == 0 ? null : JsonSerializer.Serialize(clean, Json);
        await db.Entry(product).Reference(p => p.Category).LoadAsync(ct);
        await db.Entry(product).Collection(p => p.Prices).LoadAsync(ct);
        db.Publish(ProductsModule.Events.ProductUpdated, 1, ProductService.Payload(product));
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Creates the variants that are missing for the combinations of the attributes; returns how many were made, or an error.</summary>
    public async Task<(int Created, string? Error)> GenerateAsync(long productId, CancellationToken ct = default)
    {
        var parent = await db.Product.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId, ct);
        if (parent is null)
        {
            return (0, "Den Artikel gibt es nicht (mehr).");
        }

        var options = OptionsOf(parent);
        if (options.Count == 0)
        {
            return (0, "Lege zuerst die Merkmale fest (z. B. Größe: S, M, L).");
        }

        var existing = (await VariantsAsync(productId, ct)).Select(v => Key(ValuesOf(v), options)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var created = 0;
        foreach (var combination in Combinations(options))
        {
            if (!existing.Add(Key(combination, options)))
            {
                continue;
            }

            var input = new ProductInput
            {
                Kind = parent.Kind, Status = parent.Status, Name = Truncate($"{parent.Name} – {Label(combination, options)}", 200), Description = parent.Description,
                ShortDescription = parent.ShortDescription, CategoryId = parent.CategoryId, Unit = parent.Unit, SalesPrice = parent.SalesPrice,
                PurchasePrice = parent.PurchasePrice, VatRate = parent.VatRate, WeightKg = parent.WeightKg, Manufacturer = parent.Manufacturer,
                LengthCm = parent.LengthCm, WidthCm = parent.WidthCm, HeightCm = parent.HeightCm, PackagingUnit = parent.PackagingUnit,
                CustomsTariff = parent.CustomsTariff, CountryOfOrigin = parent.CountryOfOrigin, Tags = parent.Tags,
            };
            var result = await products.CreateAsync(input, ct, parentId: productId, variantValues: JsonSerializer.Serialize(combination, Json));
            if (!result.Succeeded)
            {
                return (created, result.Errors.Values.First());
            }

            created++;
        }

        return (created, null);
    }

    private static string Key(IReadOnlyDictionary<string, string> values, IReadOnlyList<VariantOption> options)
        => string.Join("\u001f", options.Select(o => values.GetValueOrDefault(o.Name) ?? ""));

    private static IEnumerable<Dictionary<string, string>> Combinations(IReadOnlyList<VariantOption> options)
    {
        IEnumerable<Dictionary<string, string>> result = [new Dictionary<string, string>()];
        foreach (var option in options)
        {
            result = result.SelectMany(r => option.Values.Select(v => new Dictionary<string, string>(r) { [option.Name] = v }));
        }

        return result;
    }

    private static string Truncate(string text, int max) => text.Length > max ? text[..max] : text;
}
