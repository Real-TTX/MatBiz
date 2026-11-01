using System.Globalization;
using System.Runtime.CompilerServices;
using MatBiz.Modules.Products.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Products.Services;

/// <summary>
/// Articles from a CSV file: one new article per row, with the checks of the page (GTIN, VAT rate, unit). The category is given by its name; the
/// purchase price is taken only from someone with the right to it.
/// </summary>
public sealed class ProductImport(ProductService products, ProductsDbContext db, ILookups lookups) : IImportTarget
{
    public string Type => "products.products";

    public string Label => "Artikel";

    public string ModuleId => ProductsModule.ModuleId;

    public string Permission => ProductsModule.Permissions.Write;

    public IReadOnlyList<ImportField> Fields { get; } =
    [
        new("name", "Name", Required: true, Aliases: ["Bezeichnung", "Artikel", "Artikelname"]),
        new("kind", "Art", Hint: ImportValue.Choices<ProductKind>(Labels.Of)),
        new("status", "Status", Hint: ImportValue.Choices<ProductStatus>(Labels.Of)),
        new("category", "Kategorie", Hint: "Name einer vorhandenen Kategorie"),
        new("unit", "Einheit", Aliases: ["ME", "Mengeneinheit"]),
        new("salesPrice", "Verkaufspreis netto", Aliases: ["Preis", "VK", "Verkaufspreis", "VK netto", "Verkaufspreis (netto)", "Einzelpreis", "Nettopreis"]),
        new("vatRate", "MwSt %", Aliases: ["MwSt", "Steuersatz", "USt"]),
        new("purchasePrice", "Einkaufspreis netto", Hint: "nur mit dem Recht „Einkaufspreise sehen“", Aliases: ["EK", "Einkaufspreis"]),
        new("gtin", "EAN/GTIN", Aliases: ["EAN", "GTIN", "Barcode"]),
        new("weightKg", "Gewicht (kg)", Aliases: ["Gewicht"]),
        new("description", "Beschreibung", Aliases: ["Langtext", "Artikelbeschreibung"]),
        new("shortDescription", "Kurztext", Aliases: ["Kurzbeschreibung"]),
        new("manufacturer", "Hersteller", Aliases: ["Marke", "Brand", "Vendor"]),
        new("manufacturerNumber", "Herstellernummer", Aliases: ["Modell", "MPN", "Herstellerartikelnummer"]),
        new("condition", "Zustand", Hint: "Bezeichnung oder Schlüssel der Werteliste Zustand (Neu, Gebraucht, B-Ware …)"),
        new("serialNumber", "Seriennummer", Aliases: ["SN", "Serien-Nr."]),
        new("isUnique", "Einzelstück", Hint: "ja/nein"),
        new("marginScheme", "Differenzbesteuerung", Hint: "ja/nein (§ 25a UStG)", Aliases: ["§ 25a", "§25a"]),
        new("tags", "Schlagwörter", Aliases: ["Tags"]),
    ];

    public async Task<ImportRowResult> ValidateAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct)
    {
        var (input, failure) = await ReadAsync(row, ct);
        if (failure is not null)
        {
            return failure;
        }

        var errors = await products.ValidateAsync(input!, ct);
        return errors.Count == 0 ? ImportRowResult.Ok() : ImportRowResult.Fail(Camel(errors));
    }

    public async Task<ImportRowResult> ImportAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct)
    {
        var (input, failure) = await ReadAsync(row, ct);
        if (failure is not null)
        {
            return failure;
        }

        var result = await products.CreateAsync(input!, ct);
        return result.Succeeded ? ImportRowResult.Ok(result.Value!.Id) : ImportRowResult.Fail(Camel(result.Errors));
    }

    private async Task<(ProductInput? Input, ImportRowResult? Failure)> ReadAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct)
    {
        if (!ImportValue.TryEnum<ProductKind>(ImportValue.Text(row, "kind"), Labels.Of, out var kind))
        {
            return (null, ImportRowResult.Fail("kind", "Unbekannte Art. Möglich: " + ImportValue.Choices<ProductKind>(Labels.Of) + "."));
        }

        if (!ImportValue.TryEnum<ProductStatus>(ImportValue.Text(row, "status"), Labels.Of, out var status))
        {
            return (null, ImportRowResult.Fail("status", "Unbekannter Status. Möglich: " + ImportValue.Choices<ProductStatus>(Labels.Of) + "."));
        }

        foreach (var field in new[] { "salesPrice", "vatRate", "purchasePrice", "weightKg" })
        {
            if (!ImportValue.TryDecimal(ImportValue.Text(row, field), out _))
            {
                return (null, ImportRowResult.Fail(field, "Das ist keine Zahl."));
            }
        }

        if (!ImportValue.TryBool(ImportValue.Text(row, "isUnique"), out var unique))
        {
            return (null, ImportRowResult.Fail("isUnique", "Bitte ja oder nein."));
        }

        if (!ImportValue.TryBool(ImportValue.Text(row, "marginScheme"), out var margin))
        {
            return (null, ImportRowResult.Fail("marginScheme", "Bitte ja oder nein."));
        }

        string? condition = null;
        if (ImportValue.Text(row, "condition") is { } conditionText)
        {
            var values = await lookups.ValuesAsync(ProductsModule.Lists.Condition, false, ct);
            condition = values.FirstOrDefault(v => string.Equals(v.Key, conditionText, StringComparison.OrdinalIgnoreCase)
                || string.Equals(v.Label, conditionText, StringComparison.OrdinalIgnoreCase))?.Key;
            if (condition is null)
            {
                return (null, ImportRowResult.Fail("condition", $"Unbekannter Zustand. Möglich: {string.Join(", ", values.Select(v => v.Label))}."));
            }
        }

        long? categoryId = null;
        if (ImportValue.Text(row, "category") is { } categoryName)
        {
            categoryId = await db.ProductCategory.Where(c => c.Name.ToLower() == categoryName.ToLower()).Select(c => (long?)c.Id).FirstOrDefaultAsync(ct);
            if (categoryId is null)
            {
                return (null, ImportRowResult.Fail("category", $"Die Kategorie „{categoryName}“ gibt es nicht. Lege sie zuerst an."));
            }
        }

        ImportValue.TryDecimal(ImportValue.Text(row, "salesPrice"), out var sales);
        ImportValue.TryDecimal(ImportValue.Text(row, "vatRate"), out var vat);
        ImportValue.TryDecimal(ImportValue.Text(row, "purchasePrice"), out var purchase);
        ImportValue.TryDecimal(ImportValue.Text(row, "weightKg"), out var weight);
        return (new ProductInput
        {
            Name = ImportValue.Text(row, "name") ?? string.Empty,
            Kind = kind ?? ProductKind.Goods,
            Status = status ?? ProductStatus.Active,
            CategoryId = categoryId,
            Unit = ImportValue.Text(row, "unit"),
            SalesPrice = sales,
            VatRate = vat,
            PurchasePrice = purchase,
            Gtin = ImportValue.Text(row, "gtin"),
            WeightKg = weight,
            Description = ImportValue.Text(row, "description"),
            Tags = ImportValue.List(ImportValue.Text(row, "tags")),
            ShortDescription = ImportValue.Text(row, "shortDescription"),
            Manufacturer = ImportValue.Text(row, "manufacturer"),
            ManufacturerNumber = ImportValue.Text(row, "manufacturerNumber"),
            Condition = condition,
            SerialNumber = ImportValue.Text(row, "serialNumber"),
            IsUnique = unique ?? false,
            MarginScheme = margin ?? false,
        }, null);
    }

    private static Dictionary<string, string> Camel(IReadOnlyDictionary<string, string> errors)
        => errors.ToDictionary(e => e.Key switch
        {
            "" => "",
            nameof(ProductInput.CategoryId) => "category",
            _ => char.ToLowerInvariant(e.Key[0]) + e.Key[1..],
        }, e => e.Value);
}

/// <summary>All articles of the tenant as a table; purchase price and margin only for someone with the right to them.</summary>
public sealed class ProductExport(ProductsDbContext db, ProductService products, ILookups lookups) : IExportSource
{
    public string Type => "products.products";

    public string Label => "Artikel";

    public string ModuleId => ProductsModule.ModuleId;

    public string Permission => ProductsModule.Permissions.Export;

    public IReadOnlyList<string> Columns => products.SeesPurchasePrices
        ? [.. Base, "Einkaufspreis netto", "Marge %", .. Rest]
        : [.. Base, .. Rest];

    private static readonly string[] Rest = ["EAN/GTIN", "Gewicht (kg)", "Schlagwörter", "Hersteller", "Herstellernummer", "Zustand", "Seriennummer", "Einzelstück", "Differenzbesteuerung"];

    private static readonly string[] Base = ["Nummer", "Art", "Status", "Name", "Kategorie", "Einheit", "Verkaufspreis netto", "MwSt %"];

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        var purchase = products.SeesPurchasePrices;
        var conditions = (await lookups.ValuesAsync(ProductsModule.Lists.Condition, true, ct)).ToDictionary(v => v.Key, v => v.Label);
        await foreach (var p in db.Product.AsNoTracking().Include(p => p.Category).OrderBy(p => p.Number).AsAsyncEnumerable().WithCancellation(ct))
        {
            var row = new List<string?>
            {
                p.Number, Labels.Of(p.Kind), Labels.Of(p.Status), p.Name, p.Category?.Name, p.Unit, p.SalesPrice?.ToString("0.00##", de), p.VatRate.ToString("0.##", de),
            };
            if (purchase)
            {
                row.Add(p.PurchasePrice?.ToString("0.00##", de));
                row.Add(ProductService.Margin(p)?.ToString("0.0", de));
            }

            row.Add(p.Gtin);
            row.Add(p.WeightKg?.ToString("0.###", de));
            row.Add(string.Join(", ", p.Tags));
            row.Add(p.Manufacturer);
            row.Add(p.ManufacturerNumber);
            row.Add(p.Condition is null ? null : conditions.GetValueOrDefault(p.Condition, p.Condition));
            row.Add(p.SerialNumber);
            row.Add(p.IsUnique ? "ja" : "nein");
            row.Add(p.MarginScheme ? "ja" : "nein");
            yield return row;
        }
    }
}
