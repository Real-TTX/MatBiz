using System.Globalization;
using System.Text;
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
}

public sealed record CategoryInput(string Name, string? Description, int SortOrder = 0);

/// <summary>The payload of the article events (version 1): what other modules need to know, never the purchase price.</summary>
public sealed record ProductEventPayload(long Id, string Number, string Name, string Kind, string Status, string Unit, decimal? SalesPrice, decimal VatRate, string? Category);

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
public sealed class ProductService(ProductsDbContext db, ISettings settings, IPlatformContext platform)
{
    public static readonly decimal[] VatRates = [19m, 7m, 0m];

    public bool UsesPurchasePrices => settings.Get(ProductsModule.ModuleId, ProductsModule.Settings.UsePurchasePrices) != "false";

    /// <summary>Whether this person sees and changes purchase prices: the module uses them and the person has the right.</summary>
    public bool SeesPurchasePrices => UsesPurchasePrices && platform.Has(ProductsModule.Permissions.PurchasePrices);

    public string Currency => settings.Get(ProductsModule.ModuleId, ProductsModule.Settings.Currency) ?? "EUR";

    public IReadOnlyList<string> Units
        => [.. (settings.Get(ProductsModule.ModuleId, ProductsModule.Settings.Units) ?? "Stück")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];

    public decimal DefaultVatRate
        => decimal.TryParse(settings.Get(ProductsModule.ModuleId, ProductsModule.Settings.DefaultVatRate), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 19m;

    public IQueryable<Product> Query() => db.Product.AsNoTracking().Include(p => p.Category);

    public Task<Product?> FindAsync(long id, CancellationToken ct = default) => db.Product.Include(p => p.Category).FirstOrDefaultAsync(p => p.Id == id, ct);

    public Task<List<ProductCategory>> CategoriesAsync(CancellationToken ct = default)
        => db.ProductCategory.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync(ct);

    public async Task<Dictionary<string, string>> ValidateAsync(ProductInput input, CancellationToken ct, string? currentUnit = null)
    {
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

        return errors;
    }

    public async Task<ChangeResult<Product>> CreateAsync(ProductInput input, CancellationToken ct = default)
    {
        var errors = await ValidateAsync(input, ct);
        if (errors.Count > 0)
        {
            return ChangeResult<Product>.Fail(errors);
        }

        var product = new Product { Number = await NextNumberAsync(ct), VatRate = DefaultVatRate, Unit = Units.FirstOrDefault() ?? "Stück" };
        Apply(product, input);

        // The id is known only after the insert: the article and its event are one transaction.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Product.Add(product);
        await db.SaveChangesAsync(ct);
        await db.Entry(product).Reference(p => p.Category).LoadAsync(ct);
        db.Publish(ProductsModule.Events.ProductCreated, 1, Payload(product));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<Product>.Ok(product);
    }

    public async Task<ChangeResult<Product>> UpdateAsync(long id, ProductInput input, CancellationToken ct = default)
    {
        var product = await db.Product.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null)
        {
            return ChangeResult<Product>.Fail(string.Empty, "Den Artikel gibt es nicht (mehr).");
        }

        var errors = await ValidateAsync(input, ct, product.Unit);
        if (errors.Count > 0)
        {
            return ChangeResult<Product>.Fail(errors);
        }

        Apply(product, input);
        await db.Entry(product).Reference(p => p.Category).LoadAsync(ct);
        db.Publish(ProductsModule.Events.ProductUpdated, 1, Payload(product));
        await db.SaveChangesAsync(ct);
        return ChangeResult<Product>.Ok(product);
    }

    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default)
    {
        var product = await db.Product.Include(p => p.Category).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null)
        {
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

        if (await db.ProductCategory.AnyAsync(c => c.Name == name && c.Id != id, ct))
        {
            return ChangeResult<ProductCategory>.Fail(nameof(CategoryInput.Name), "Diese Kategorie gibt es schon.");
        }

        var category = id is { } existing ? await db.ProductCategory.FirstOrDefaultAsync(c => c.Id == existing, ct) : new ProductCategory();
        if (category is null)
        {
            return ChangeResult<ProductCategory>.Fail(string.Empty, "Die Kategorie gibt es nicht (mehr).");
        }

        category.Name = name;
        category.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        category.SortOrder = input.SortOrder;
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

        await db.Product.Where(p => p.CategoryId == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.CategoryId, (long?)null), ct);
        db.ProductCategory.Remove(category);
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ------------------------------------------------------------------------------------------------ helpers

    /// <summary>The margin in percent of the sales price, or null when a price is missing.</summary>
    public static decimal? Margin(Product p)
        => p is { SalesPrice: > 0, PurchasePrice: { } purchase } ? Math.Round((p.SalesPrice.Value - purchase) / p.SalesPrice.Value * 100m, 1) : null;

    public static decimal? Gross(Product p) => p.SalesPrice is { } net ? Math.Round(net * (1 + p.VatRate / 100m), 2) : null;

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

    public static ProductEventPayload Payload(Product p)
        => new(p.Id, p.Number, p.Name, p.Kind.ToString(), p.Status.ToString(), p.Unit, p.SalesPrice, p.VatRate, p.Category?.Name);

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
