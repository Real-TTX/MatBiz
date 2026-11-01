using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MatBiz.Modules.Products.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Products.Services;

/// <summary>What a person or the API sends to create or change an article.</summary>
public sealed record ProductInput
{
    public ProductKind Kind { get; init; } = ProductKind.Goods;

    public ProductStatus Status { get; init; } = ProductStatus.Active;

    public string Name { get; init; } = "";

    public string? Description { get; init; }

    public long? CategoryId { get; init; }

    public string? Unit { get; init; }

    public decimal? SalesPrice { get; init; }

    /// <summary>Taken only from someone with the right "Einkaufspreise"; for everybody else the stored value stays.</summary>
    public decimal? PurchasePrice { get; init; }

    public decimal? VatRate { get; init; }

    public string? Gtin { get; init; }

    public decimal? WeightKg { get; init; }

    public IReadOnlyList<string>? Tags { get; init; }

    public string? Remarks { get; init; }

    public string? ShortDescription { get; init; }

    public string? Manufacturer { get; init; }

    public string? ManufacturerNumber { get; init; }

    public decimal? LengthCm { get; init; }

    public decimal? WidthCm { get; init; }

    public decimal? HeightCm { get; init; }

    public decimal? PackagingUnit { get; init; }

    public string? CustomsTariff { get; init; }

    public string? CountryOfOrigin { get; init; }

    /// <summary>The condition: a key of the value list <c>products.condition</c> (neu, vorfuehr, b-ware, gebraucht, defekt …).</summary>
    public string? Condition { get; init; }

    public string? ConditionNote { get; init; }

    public string? SerialNumber { get; init; }

    public bool IsUnique { get; init; }

    /// <summary>Differenzbesteuerung (§ 25a UStG): the sales price is the final price.</summary>
    public bool MarginScheme { get; init; }

    /// <summary>The struck-through former price (net, like the sales price).</summary>
    public decimal? CompareAtPrice { get; init; }

    /// <summary>The address part in a shop; empty: made from the name.</summary>
    public string? Handle { get; init; }

    public string? SeoTitle { get; init; }

    public string? SeoDescription { get; init; }

    /// <summary>The custom fields (<c>{"material": "stahl"}</c>); left out, they stay as they are.</summary>
    public JsonElement? CustomFields { get; init; }

    [JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }
}

public sealed record CategoryInput(string Name, string? Description, int SortOrder = 0, long? ParentId = null);

/// <summary>The payload of the article events (version 1): what other modules need to know, never the purchase price.</summary>
public sealed record ProductEventPayload(long Id, string Number, string Name, string Kind, string Status, string Unit, decimal? SalesPrice, decimal VatRate, string? Category,
    string? ShortDescription = null, string? Manufacturer = null, string? ManufacturerNumber = null, JsonElement? CustomFields = null, long? ParentId = null,
    IReadOnlyList<PriceTierPayload>? Prices = null, string? Condition = null, string? SerialNumber = null, bool IsUnique = false, bool MarginScheme = false,
    string? Gtin = null, string? Description = null, IReadOnlyList<long>? Images = null, string? ConditionNote = null,
    decimal? CompareAtPrice = null, string? Handle = null, string? SeoTitle = null, string? SeoDescription = null,
    IReadOnlyDictionary<string, string>? VariantValues = null, IReadOnlyList<VariantOption>? VariantOptions = null);

/// <summary>The result of a change: the record, or the errors by field.</summary>
public sealed record ChangeResult<T>(T? Value, IReadOnlyDictionary<string, string> Errors) where T : class
{
    public bool Succeeded => Value is not null && Errors.Count == 0;

    public static ChangeResult<T> Ok(T value) => new(value, new Dictionary<string, string>());

    public static ChangeResult<T> Fail(IReadOnlyDictionary<string, string> errors) => new(null, errors);

    public static ChangeResult<T> Fail(string field, string message) => new(null, new Dictionary<string, string> { [field] = message });
}

/// <summary>
/// The business rules of articles, for the pages and the REST API alike: checks (GTIN with check digit, VAT rates, units of the settings), numbering,
/// the right to purchase prices, the events. Everything happens in the active tenant.
/// </summary>
public sealed partial class ProductService(ProductsDbContext db, ISettings settings, IPlatformContext platform, ICustomFields customFields, ImageStore images, ILookups lookups)
{
    public static readonly decimal[] VatRates = [19m, 7m, 0m];

    public bool UsesPurchasePrices => settings.Get(ProductsModule.ModuleId, ProductsModule.Settings.UsePurchasePrices) != "false";

    /// <summary>Whether this person sees and changes purchase prices: the module uses them and the person has the right.</summary>
    public bool SeesPurchasePrices => UsesPurchasePrices && platform.Has(ProductsModule.Permissions.PurchasePrices);

    public string Currency => settings.Get(ProductsModule.ModuleId, ProductsModule.Settings.Currency) ?? "EUR";

private IReadOnlyList<string>? _units;

    /// <summary>The units of the tenant: the value list <c>products.unit</c> (Administration › Wertelisten) and, from before it existed, the setting.</summary>
    public async Task<IReadOnlyList<string>> UnitsAsync(CancellationToken ct = default)
    {
        if (_units is null)
        {
            var listed = (await lookups.ValuesAsync(ProductsModule.Lists.Unit, false, ct)).Select(v => v.Label);
            var configured = (settings.Get(ProductsModule.ModuleId, ProductsModule.Settings.Units) ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            _units = [.. listed.Concat(configured).Distinct(StringComparer.OrdinalIgnoreCase).DefaultIfEmpty("Stück")];
        }

        return _units;
    }

    /// <summary>The units after <see cref="UnitsAsync"/> was read (the checks of a change always read it first).</summary>
    private IReadOnlyList<string> Units => _units ?? ["Stück"];

    public decimal DefaultVatRate
        => decimal.TryParse(settings.Get(ProductsModule.ModuleId, ProductsModule.Settings.DefaultVatRate), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 19m;

    public IQueryable<Product> Query() => db.Product.AsNoTracking().Include(p => p.Category);

    public Task<Product?> FindAsync(long id, CancellationToken ct = default)
        => db.Product.Include(p => p.Category).Include(p => p.Images.OrderByDescending(i => i.IsMain).ThenBy(i => i.SortOrder).ThenBy(i => i.Id))
            .Include(p => p.Prices.OrderBy(x => x.CustomerGroup).ThenBy(x => x.MinQuantity))
            .FirstOrDefaultAsync(p => p.Id == id, ct);

    public Task<List<ProductCategory>> CategoriesAsync(CancellationToken ct = default)
        => db.ProductCategory.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync(ct);

    public async Task<Dictionary<string, string>> ValidateAsync(ProductInput input, CancellationToken ct, string? currentUnit = null)
    {
        await UnitsAsync(ct);
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            errors[nameof(ProductInput.Name)] = "Bitte gib einen Namen ein.";
        }
        else if (input.Name.Trim().Length > 200)
        {
            errors[nameof(ProductInput.Name)] = "Der Name ist zu lang (höchstens 200 Zeichen).";
        }

        if (input.SalesPrice is < 0)
        {
            errors[nameof(ProductInput.SalesPrice)] = "Der Preis kann nicht negativ sein.";
        }

        if (input.PurchasePrice is < 0)
        {
            errors[nameof(ProductInput.PurchasePrice)] = "Der Preis kann nicht negativ sein.";
        }

        if (input.VatRate is { } rate && !VatRates.Contains(rate))
        {
            errors[nameof(ProductInput.VatRate)] = "Erlaubt sind 19, 7 und 0 Prozent.";
        }

        if (!string.IsNullOrWhiteSpace(input.Unit) && !Units.Contains(input.Unit.Trim(), StringComparer.OrdinalIgnoreCase)
            && !string.Equals(input.Unit.Trim(), currentUnit, StringComparison.OrdinalIgnoreCase))
        {
            errors[nameof(ProductInput.Unit)] = $"Unbekannte Einheit. Möglich: {string.Join(", ", Units)}.";
        }

        if (input.Kind == ProductKind.Goods && !string.IsNullOrWhiteSpace(input.Gtin) && !Gtin.IsValid(input.Gtin))
        {
            errors[nameof(ProductInput.Gtin)] = "Das ist keine gültige EAN/GTIN (8, 12, 13 oder 14 Ziffern mit Prüfziffer).";
        }

        if (input.WeightKg is < 0)
        {
            errors[nameof(ProductInput.WeightKg)] = "Das Gewicht kann nicht negativ sein.";
        }

        if (input.CategoryId is { } category && !await db.ProductCategory.AnyAsync(c => c.Id == category, ct))
        {
            errors[nameof(ProductInput.CategoryId)] = "Diese Kategorie gibt es nicht.";
        }

        if ((input.ShortDescription?.Trim().Length ?? 0) > 500)
        {
            errors[nameof(ProductInput.ShortDescription)] = "Der Kurztext ist zu lang (höchstens 500 Zeichen).";
        }

        if (input.LengthCm is < 0 || input.WidthCm is < 0 || input.HeightCm is < 0)
        {
            errors[nameof(ProductInput.LengthCm)] = "Maße können nicht negativ sein.";
        }

        if (input.PackagingUnit is <= 0)
        {
            errors[nameof(ProductInput.PackagingUnit)] = "Die Verpackungseinheit muss größer als 0 sein.";
        }

        if (!string.IsNullOrWhiteSpace(input.CustomsTariff) && !CustomsPattern().IsMatch(input.CustomsTariff.Replace(" ", "", StringComparison.Ordinal)))
        {
            errors[nameof(ProductInput.CustomsTariff)] = "Die Zolltarifnummer hat 6 bis 11 Ziffern.";
        }

        if (!string.IsNullOrWhiteSpace(input.CountryOfOrigin) && !CountryPattern().IsMatch(input.CountryOfOrigin.Trim().ToUpperInvariant()))
        {
            errors[nameof(ProductInput.CountryOfOrigin)] = "Bitte den Ländercode mit zwei Buchstaben (DE, CN, IT …).";
        }

        if (!string.IsNullOrWhiteSpace(input.Condition)
            && (await lookups.ValuesAsync(ProductsModule.Lists.Condition, true, ct)).All(v => !string.Equals(v.Key, input.Condition.Trim(), StringComparison.Ordinal)))
        {
            errors[nameof(ProductInput.Condition)] = "Diesen Zustand gibt es nicht (Administration › Wertelisten › Zustand).";
        }

        if ((input.SerialNumber?.Trim().Length ?? 0) > 100)
        {
            errors[nameof(ProductInput.SerialNumber)] = "Die Seriennummer ist zu lang (höchstens 100 Zeichen).";
        }

        if ((input.ConditionNote?.Trim().Length ?? 0) > 4000)
        {
            errors[nameof(ProductInput.ConditionNote)] = "Die Zustandsbeschreibung ist zu lang (höchstens 4000 Zeichen).";
        }

        if (input.CompareAtPrice is < 0)
        {
            errors[nameof(ProductInput.CompareAtPrice)] = "Der Preis kann nicht negativ sein.";
        }
        else if (input.CompareAtPrice is { } compare && input.SalesPrice is { } sales && compare <= sales)
        {
            errors[nameof(ProductInput.CompareAtPrice)] = "Der Streichpreis muss höher sein als der Verkaufspreis.";
        }

        if (!string.IsNullOrWhiteSpace(input.Handle) && !HandlePattern().IsMatch(input.Handle.Trim()))
        {
            errors[nameof(ProductInput.Handle)] = "Nur Kleinbuchstaben, Ziffern und Bindestriche (z. B. thorens-td-160), höchstens 120 Zeichen.";
        }

        if ((input.SeoTitle?.Trim().Length ?? 0) > 120)
        {
            errors[nameof(ProductInput.SeoTitle)] = "Höchstens 120 Zeichen.";
        }

        if ((input.SeoDescription?.Trim().Length ?? 0) > 320)
        {
            errors[nameof(ProductInput.SeoDescription)] = "Höchstens 320 Zeichen.";
        }

        if (input.MarginScheme && input.Kind != ProductKind.Goods)
        {
            errors[nameof(ProductInput.MarginScheme)] = "Differenzbesteuerung gibt es nur für Waren (Gebrauchtgegenstände).";
        }

        return errors;
    }

    [System.Text.RegularExpressions.GeneratedRegex("^[0-9]{6,11}$")]
    private static partial System.Text.RegularExpressions.Regex CustomsPattern();

    [System.Text.RegularExpressions.GeneratedRegex("^[A-Z]{2}$")]
    private static partial System.Text.RegularExpressions.Regex CountryPattern();

    [System.Text.RegularExpressions.GeneratedRegex("^(?=.{1,120}$)[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial System.Text.RegularExpressions.Regex HandlePattern();

    /// <summary>An address part from a name: lower case, umlauts written out, everything else a hyphen (<c>Thorens TD 160</c> → <c>thorens-td-160</c>).</summary>
    public static string Slug(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name.Trim().ToLowerInvariant())
        {
            var part = ch switch
            {
                'ä' => "ae", 'ö' => "oe", 'ü' => "ue", 'ß' => "ss",
                _ when char.IsAsciiLetterOrDigit(ch) => ch.ToString(),
                _ => "-",
            };
            sb.Append(part);
        }

        var slug = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), "-+", "-").Trim('-');
        slug = slug.Length > 100 ? slug[..100].TrimEnd('-') : slug;
        return slug.Length == 0 ? "artikel" : slug;
    }

    /// <summary>The handle an article gets: the one asked for, else one made from the name, made unique in the tenant with -2, -3 ….</summary>
    private async Task<string> HandleAsync(string? wanted, string name, long? id, CancellationToken ct)
    {
        var baseHandle = string.IsNullOrWhiteSpace(wanted) ? Slug(name) : wanted.Trim();
        var handle = baseHandle;
        for (var n = 2; await db.Product.AnyAsync(p => p.Handle == handle && p.Id != id, ct); n++)
        {
            handle = $"{baseHandle}-{n}";
        }

        return handle;
    }

    /// <summary>The custom fields of a change: from a form, from the API, or none sent (they stay).</summary>
    private Task<CustomFieldResult> CustomAsync(ProductInput input, string? previous, CancellationToken ct)
        => customFields.ValidateAsync(ProductsModule.Records.Product, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), previous, ct);

    private static Dictionary<string, string> CustomErrors(CustomFieldResult result)
        => result.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value, StringComparer.Ordinal);

    /// <summary>Creates an article; a variant names its main article and its values (see <see cref="VariantService"/>).</summary>
    public async Task<ChangeResult<Product>> CreateAsync(ProductInput input, CancellationToken ct = default, long? parentId = null, string? variantValues = null)
    {
        var errors = await ValidateAsync(input, ct);
        if (errors.Count > 0)
        {
            return ChangeResult<Product>.Fail(errors);
        }

        var custom = await CustomAsync(input, null, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<Product>.Fail(CustomErrors(custom));
        }

        var product = new Product
        {
            Number = await NextNumberAsync(ct), VatRate = DefaultVatRate, Unit = Units.FirstOrDefault() ?? "Stück", CustomValues = custom.Json, ParentId = parentId,
            VariantValues = variantValues,
        };
        Apply(product, input);
        product.Handle = await HandleAsync(input.Handle, product.Name, null, ct);

        // The id is known only after the insert: the article and its event are one transaction.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Product.Add(product);
        await db.SaveChangesAsync(ct);
        await db.Entry(product).Reference(p => p.Category).LoadAsync(ct);
        db.Publish(ProductsModule.Events.ProductCreated, 1, Payload(product, true));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<Product>.Ok(product);
    }

    public async Task<ChangeResult<Product>> UpdateAsync(long id, ProductInput input, CancellationToken ct = default)
    {
        // The prices go with every event of the article (other modules keep them): they are loaded with it.
        var product = await db.Product.Include(p => p.Prices).Include(p => p.Images).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null)
        {
            return ChangeResult<Product>.Fail(string.Empty, "Den Artikel gibt es nicht (mehr).");
        }

        var errors = await ValidateAsync(input, ct, product.Unit);
        if (errors.Count > 0)
        {
            return ChangeResult<Product>.Fail(errors);
        }

        var custom = await CustomAsync(input, product.CustomValues, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<Product>.Fail(CustomErrors(custom));
        }

        if (!string.IsNullOrWhiteSpace(input.Handle) && input.Handle.Trim() != product.Handle
            && await db.Product.AnyAsync(p => p.Handle == input.Handle.Trim() && p.Id != id, ct))
        {
            return ChangeResult<Product>.Fail(nameof(ProductInput.Handle), "Diese Adresse hat schon ein anderer Artikel.");
        }

        product.CustomValues = custom.Json;
        Apply(product, input);
        product.Handle = string.IsNullOrWhiteSpace(input.Handle) ? product.Handle ?? await HandleAsync(null, product.Name, id, ct) : input.Handle.Trim();
        await db.Entry(product).Reference(p => p.Category).LoadAsync(ct);
        db.Publish(ProductsModule.Events.ProductUpdated, 1, Payload(product, true));
        await db.SaveChangesAsync(ct);
        return ChangeResult<Product>.Ok(product);
    }

    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default)
    {
        var product = await db.Product.Include(p => p.Category).Include(p => p.Prices).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null || await db.Product.AnyAsync(p => p.ParentId == id, ct))
        {
            // A main article with variants stays until its variants are gone.
            return false;
        }

        db.Product.Remove(product);
        db.Publish(ProductsModule.Events.ProductDeleted, 1, Payload(product));
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ------------------------------------------------------------------------------------------------ categories

    public Task<ProductCategory?> FindCategoryAsync(long id, CancellationToken ct = default) => db.ProductCategory.FirstOrDefaultAsync(c => c.Id == id, ct);

    public async Task<ChangeResult<ProductCategory>> SaveCategoryAsync(long? id, CategoryInput input, CancellationToken ct = default)
    {
        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length == 0 || name.Length > 100)
        {
            return ChangeResult<ProductCategory>.Fail(nameof(CategoryInput.Name), "Bitte gib einen Namen ein (höchstens 100 Zeichen).");
        }

        if (await db.ProductCategory.AnyAsync(c => c.Name == name && c.ParentId == input.ParentId && c.Id != id, ct))
        {
            return ChangeResult<ProductCategory>.Fail(nameof(CategoryInput.Name), "Diese Kategorie gibt es an dieser Stelle schon.");
        }

        if (input.ParentId is { } parent)
        {
            // Walking up from the parent: meeting the category itself means it would sit below itself.
            var all = await db.ProductCategory.AsNoTracking().Select(c => new { c.Id, c.ParentId }).ToDictionaryAsync(c => c.Id, c => c.ParentId, ct);
            if (!all.ContainsKey(parent))
            {
                return ChangeResult<ProductCategory>.Fail(nameof(CategoryInput.ParentId), "Diese übergeordnete Kategorie gibt es nicht.");
            }

            var seen = new HashSet<long>();
            for (long? current = parent; current is { } c && seen.Add(c); current = all.GetValueOrDefault(c))
            {
                if (c == id)
                {
                    return ChangeResult<ProductCategory>.Fail(nameof(CategoryInput.ParentId), "Eine Kategorie kann nicht unter sich selbst stehen.");
                }
            }
        }

        var category = id is { } existing ? await db.ProductCategory.FirstOrDefaultAsync(c => c.Id == existing, ct) : new ProductCategory();
        if (category is null)
        {
            return ChangeResult<ProductCategory>.Fail(string.Empty, "Die Kategorie gibt es nicht (mehr).");
        }

        category.Name = name;
        category.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        category.SortOrder = input.SortOrder;
        category.ParentId = input.ParentId;
        if (id is null)
        {
            db.ProductCategory.Add(category);
        }

        await db.SaveChangesAsync(ct);
        return ChangeResult<ProductCategory>.Ok(category);
    }

    /// <summary>Deletes a category; its articles stay, without a category.</summary>
    public async Task<bool> DeleteCategoryAsync(long id, CancellationToken ct = default)
    {
        var category = await db.ProductCategory.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (category is null)
        {
            return false;
        }

        // Its articles lose the category; its subcategories move up to its parent.
        await db.Product.Where(p => p.CategoryId == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.CategoryId, (long?)null), ct);
        foreach (var child in await db.ProductCategory.Where(c => c.ParentId == id).ToListAsync(ct))
        {
            child.ParentId = category.ParentId;
        }

        db.ProductCategory.Remove(category);
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ------------------------------------------------------------------------------------------------ helpers

    /// <summary>The categories in the order of the tree (each parent before its children) with their depth; a category whose parent is gone counts as a root.</summary>
    public static List<(ProductCategory Category, int Depth)> Tree(IReadOnlyList<ProductCategory> categories)
    {
        var ids = categories.Select(c => c.Id).ToHashSet();
        var children = categories.ToLookup(c => c.ParentId is { } p && ids.Contains(p) ? p : (long?)null);
        var result = new List<(ProductCategory, int)>();
        void Add(long? parent, int depth)
        {
            foreach (var c in children[parent].OrderBy(c => c.SortOrder).ThenBy(c => c.Name, StringComparer.CurrentCulture))
            {
                if (result.Count <= categories.Count)
                {
                    result.Add((c, depth));
                    Add(c.Id, depth + 1);
                }
            }
        }

        Add(null, 0);
        return result;
    }

    /// <summary>The margin in percent of the sales price, or null when a price is missing.</summary>
    public static decimal? Margin(Product p)
        => p is { SalesPrice: > 0, PurchasePrice: { } purchase } ? Math.Round((p.SalesPrice.Value - purchase) / p.SalesPrice.Value * 100m, 1) : null;

    /// <summary>The final price: net plus VAT, or under the margin scheme the sales price itself (no VAT is added to it).</summary>
    public static decimal? Gross(Product p)
        => p.SalesPrice is not { } net ? null : p.MarginScheme ? Math.Round(net, 2) : Math.Round(net * (1 + p.VatRate / 100m), 2);

    /// <summary>The articles as CSV (semicolon, UTF-8 with BOM). The purchase price only with <paramref name="withPurchase"/>; cells that start with = + - @ are made harmless.</summary>
    public static string ToCsv(IEnumerable<Product> products, bool withPurchase)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Nummer;Art;Status;Name;Kategorie;Einheit;Verkaufspreis netto;MwSt %" + (withPurchase ? ";Einkaufspreis netto;Marge %" : "") + ";GTIN;Schlagwörter");
        foreach (var p in products)
        {
            var cells = new List<string>
            {
                p.Number, Labels.Of(p.Kind), Labels.Of(p.Status), p.Name, p.Category?.Name ?? "", p.Unit, Number(p.SalesPrice), p.VatRate.ToString("0.##", CultureInfo.GetCultureInfo("de-DE")),
            };
            if (withPurchase)
            {
                cells.Add(Number(p.PurchasePrice));
                cells.Add(Number(Margin(p)));
            }

            cells.Add(p.Gtin ?? "");
            cells.Add(string.Join(", ", p.Tags));
            sb.AppendLine(string.Join(';', cells.Select(Cell)));
        }

        return sb.ToString();

        static string Number(decimal? value) => value?.ToString("0.00##", CultureInfo.GetCultureInfo("de-DE")) ?? "";

        static string Cell(string value)
        {
            if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@')
            {
                value = "'" + value;
            }

            return value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
        }
    }

    /// <summary>The payload of an article event; <paramref name="withImages"/> when its pictures are loaded (else <c>Images</c> is null: unchanged).</summary>
    public static ProductEventPayload Payload(Product p, bool withImages = false)
        => new(p.Id, p.Number, p.Name, p.Kind.ToString(), p.Status.ToString(), p.Unit, p.SalesPrice, p.VatRate, p.Category?.Name, p.ShortDescription, p.Manufacturer,
            p.ManufacturerNumber, CustomFieldPost.Element(p.CustomValues), p.ParentId, [.. p.Prices.Select(PricingService.Payload)], p.Condition, p.SerialNumber,
            p.IsUnique, p.MarginScheme, p.Gtin, p.Description,
            withImages ? [.. p.Images.OrderByDescending(i => i.IsMain).ThenBy(i => i.SortOrder).ThenBy(i => i.Id).Select(i => i.Id)] : null, p.ConditionNote,
            p.CompareAtPrice, p.Handle, p.SeoTitle, p.SeoDescription,
            p.ParentId is null ? null : VariantService.ValuesOf(p), p.ParentId is null && p.VariantOptions is not null ? VariantService.OptionsOf(p) : null);

    private void Apply(Product product, ProductInput input)
    {
        product.Kind = input.Kind;
        product.Status = input.Status;
        product.Name = input.Name.Trim();
        product.Description = Text(input.Description);
        product.CategoryId = input.CategoryId;
        product.Unit = string.IsNullOrWhiteSpace(input.Unit) ? product.Unit : Units.FirstOrDefault(u => string.Equals(u, input.Unit.Trim(), StringComparison.OrdinalIgnoreCase)) ?? product.Unit;
        product.SalesPrice = input.SalesPrice;
        product.VatRate = input.VatRate ?? product.VatRate;
        if (SeesPurchasePrices)
        {
            product.PurchasePrice = input.PurchasePrice;
        }

        // Dependent fields: a GTIN and a weight only for goods.
        product.Gtin = input.Kind == ProductKind.Goods ? Text(input.Gtin)?.Replace(" ", string.Empty, StringComparison.Ordinal) : null;
        product.WeightKg = input.Kind == ProductKind.Goods ? input.WeightKg : null;
        product.Tags = [.. (input.Tags ?? []).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(20)];
        product.Remarks = Text(input.Remarks);
        product.ShortDescription = Text(input.ShortDescription);
        product.Manufacturer = Text(input.Manufacturer);
        product.ManufacturerNumber = Text(input.ManufacturerNumber);
        var goods = input.Kind == ProductKind.Goods;
        product.LengthCm = goods ? input.LengthCm : null;
        product.WidthCm = goods ? input.WidthCm : null;
        product.HeightCm = goods ? input.HeightCm : null;
        product.PackagingUnit = goods ? input.PackagingUnit : null;
        product.CustomsTariff = goods ? Text(input.CustomsTariff)?.Replace(" ", string.Empty, StringComparison.Ordinal) : null;
        product.CountryOfOrigin = goods ? Text(input.CountryOfOrigin)?.ToUpperInvariant() : null;
        product.Condition = goods ? Text(input.Condition) : null;
        product.ConditionNote = goods ? Text(input.ConditionNote) : null;
        product.SerialNumber = goods ? Text(input.SerialNumber) : null;
        product.IsUnique = goods && input.IsUnique;
        product.MarginScheme = goods && input.MarginScheme;
        product.CompareAtPrice = input.CompareAtPrice;
        product.SeoTitle = Text(input.SeoTitle);
        product.SeoDescription = Text(input.SeoDescription);
    }

    // ------------------------------------------------------------------------------------------------ pictures

    public Task<ProductImage?> FindImageAsync(long id, CancellationToken ct = default) => db.ProductImage.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct);

    public Stream? OpenImage(string key) => images.Open(key);

    /// <summary>Adds a picture to an article; the first one becomes the main picture.</summary>
    public async Task<ChangeResult<ProductImage>> AddImageAsync(long productId, Stream content, string? fileName, string? altText, CancellationToken ct = default)
    {
        if (!await db.Product.AnyAsync(p => p.Id == productId, ct))
        {
            return ChangeResult<ProductImage>.Fail(string.Empty, "Den Artikel gibt es nicht (mehr).");
        }

        if (await db.ProductImage.CountAsync(i => i.ProductId == productId, ct) >= 20)
        {
            return ChangeResult<ProductImage>.Fail("Image", "Ein Artikel hat höchstens 20 Bilder.");
        }

        var (key, type, size, error) = await images.SaveAsync(db.CurrentTenantId, content, ct);
        if (error is not null)
        {
            return ChangeResult<ProductImage>.Fail("Image", error);
        }

        var first = !await db.ProductImage.AnyAsync(i => i.ProductId == productId, ct);
        var image = new ProductImage
        {
            ProductId = productId, StorageKey = key!, ContentType = type!, Size = size, IsMain = first,
            FileName = Path.GetFileName(fileName ?? "bild") is { Length: > 0 } name ? (name.Length > 200 ? name[^200..] : name) : "bild",
            AltText = Text(altText) is { } alt ? (alt.Length > 200 ? alt[..200] : alt) : null,
            SortOrder = (await db.ProductImage.Where(i => i.ProductId == productId).MaxAsync(i => (int?)i.SortOrder, ct) ?? 0) + 10,
        };
        db.ProductImage.Add(image);
        try
        {
            await db.SaveChangesAsync(ct);
            await PublishPicturesAsync(productId, ct);
        }
        catch
        {
            images.Delete(key!);
            throw;
        }

        return ChangeResult<ProductImage>.Ok(image);
    }

    public async Task<bool> SetMainImageAsync(long productId, long imageId, CancellationToken ct = default)
    {
        var all = await db.ProductImage.Where(i => i.ProductId == productId).ToListAsync(ct);
        if (all.All(i => i.Id != imageId))
        {
            return false;
        }

        all.ForEach(i => i.IsMain = i.Id == imageId);
        await db.SaveChangesAsync(ct);
        await PublishPicturesAsync(productId, ct);
        return true;
    }

    /// <summary>Changes price and EAN of a variant from the variant table of its main article; null when done, else the reason.</summary>
    public async Task<string?> SetVariantFieldsAsync(long variantId, decimal? salesPrice, string? gtin, CancellationToken ct = default)
    {
        var variant = await db.Product.Include(p => p.Category).Include(p => p.Prices).FirstOrDefaultAsync(p => p.Id == variantId && p.ParentId != null, ct);
        if (variant is null)
        {
            return "Die Variante gibt es nicht (mehr).";
        }

        gtin = Text(gtin)?.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (salesPrice is < 0)
        {
            return $"{variant.Number}: Der Preis kann nicht negativ sein.";
        }

        if (gtin is not null && !Gtin.IsValid(gtin))
        {
            return $"{variant.Number}: „{gtin}“ ist keine gültige EAN/GTIN.";
        }

        if (variant.SalesPrice == salesPrice && variant.Gtin == gtin)
        {
            return null;
        }

        variant.SalesPrice = salesPrice;
        variant.Gtin = variant.Kind == ProductKind.Goods ? gtin : null;
        db.Publish(ProductsModule.Events.ProductUpdated, 1, Payload(variant));
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Puts the pictures in the given order; the first is the main picture (pictures not named keep their place behind).</summary>
    public async Task SetImageOrderAsync(long productId, IReadOnlyList<long> order, CancellationToken ct = default)
    {
        var all = await db.ProductImage.Where(i => i.ProductId == productId).ToListAsync(ct);
        if (all.Count == 0 || order.Count == 0)
        {
            return;
        }

        var position = order.Distinct().Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
        var sorted = all.OrderBy(i => position.TryGetValue(i.Id, out var p) ? p : int.MaxValue).ThenBy(i => i.SortOrder).ThenBy(i => i.Id).ToList();
        var changed = false;
        for (var i = 0; i < sorted.Count; i++)
        {
            var sort = (i + 1) * 10;
            var main = i == 0;
            if (sorted[i].SortOrder != sort || sorted[i].IsMain != main)
            {
                sorted[i].SortOrder = sort;
                sorted[i].IsMain = main;
                changed = true;
            }
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct);
            await PublishPicturesAsync(productId, ct);
        }
    }

    /// <summary>Removes a picture (the row softly, the file stays for a restore); the next one becomes the main picture.</summary>
    public async Task<bool> RemoveImageAsync(long productId, long imageId, CancellationToken ct = default)
    {
        var all = await db.ProductImage.Where(i => i.ProductId == productId).OrderBy(i => i.SortOrder).ToListAsync(ct);
        if (all.FirstOrDefault(i => i.Id == imageId) is not { } image)
        {
            return false;
        }

        db.ProductImage.Remove(image);
        if (image.IsMain && all.FirstOrDefault(i => i.Id != imageId) is { } next)
        {
            next.IsMain = true;
        }

        await db.SaveChangesAsync(ct);
        await PublishPicturesAsync(productId, ct);
        return true;
    }

    /// <summary>Sets (or with null content removes) the picture of a category.</summary>
    public async Task<string?> SetCategoryImageAsync(long categoryId, Stream? content, CancellationToken ct = default)
    {
        var category = await db.ProductCategory.FirstOrDefaultAsync(c => c.Id == categoryId, ct);
        if (category is null)
        {
            return "Die Kategorie gibt es nicht (mehr).";
        }

        if (content is null)
        {
            category.ImageKey = null;
            category.ImageType = null;
        }
        else
        {
            var (key, type, _, error) = await images.SaveAsync(db.CurrentTenantId, content, ct);
            if (error is not null)
            {
                return error;
            }

            category.ImageKey = key;
            category.ImageType = type;
        }

        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>An update event after the pictures of an article changed: the sales channels show them.</summary>
    private async Task PublishPicturesAsync(long productId, CancellationToken ct)
    {
        var product = await db.Product.Include(p => p.Category).Include(p => p.Prices).Include(p => p.Images).AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId, ct);
        if (product is not null)
        {
            db.Publish(ProductsModule.Events.ProductUpdated, 1, Payload(product, true));
            await db.SaveChangesAsync(ct);
        }
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>The next article number of the tenant: prefix and running number, taken with one atomic statement.</summary>
    private async Task<string> NextNumberAsync(CancellationToken ct)
    {
        var tenant = db.CurrentTenantId;
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO products."NumberSequence" ("TenantId", "Name", "NextValue", "CreateDate", "UpdateDate")
            VALUES ({0}, 'product', 1, now(), now())
            ON CONFLICT ("TenantId", "Name") DO NOTHING
            """, [tenant], ct);
        var values = await db.Database.SqlQueryRaw<long>(
            """
            UPDATE products."NumberSequence" SET "NextValue" = "NextValue" + 1, "UpdateDate" = now()
            WHERE "TenantId" = {0} AND "Name" = 'product'
            RETURNING "NextValue" - 1 AS "Value"
            """, tenant).ToListAsync(ct);
        var prefix = settings.Get(ProductsModule.ModuleId, ProductsModule.Settings.NumberPrefix) ?? "A-";
        var digits = Math.Clamp(settings.GetInt(ProductsModule.ModuleId, ProductsModule.Settings.NumberDigits, 5), 3, 10);
        return prefix + values.Single().ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
    }
}

/// <summary>EAN/GTIN: 8, 12, 13 or 14 digits, the last is the check digit (weights 3 and 1 from the right).</summary>
public static class Gtin
{
    public static bool IsValid(string? text)
    {
        var digits = (text ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal);
        if (digits.Length is not (8 or 12 or 13 or 14) || !digits.All(char.IsAsciiDigit))
        {
            return false;
        }

        var sum = 0;
        for (var i = digits.Length - 2; i >= 0; i--)
        {
            var weight = (digits.Length - 2 - i) % 2 == 0 ? 3 : 1;
            sum += (digits[i] - '0') * weight;
        }

        return (10 - sum % 10) % 10 == digits[^1] - '0';
    }
}

/// <summary>The German words for the enums of the module.</summary>
public static class Labels
{
    public static string Of(ProductKind kind) => kind == ProductKind.Goods ? "Ware" : "Dienstleistung";

    public static string Of(RelationKind kind) => kind switch
    {
        RelationKind.Accessory => "Zubehör",
        RelationKind.Alternative => "Alternative",
        _ => "Ersatzteil",
    };

    /// <summary>How the other side reads: B is an accessory of A, so A is "Zubehör für" B.</summary>
    public static string Reverse(RelationKind kind) => kind switch
    {
        RelationKind.Accessory => "Zubehör für",
        RelationKind.Alternative => "Alternative zu",
        _ => "Ersatzteil für",
    };

    public static string Of(ProductStatus status) => status switch
    {
        ProductStatus.Active => "Aktiv",
        ProductStatus.Inactive => "Inaktiv",
        _ => "Ausgelaufen",
    };

    public static string Tone(ProductStatus status) => status switch
    {
        ProductStatus.Active => "ok",
        ProductStatus.Inactive => "plain",
        _ => "warn",
    };

    public static string Vat(decimal rate) => rate.ToString("0.##", CultureInfo.GetCultureInfo("de-DE")) + " %";
}
