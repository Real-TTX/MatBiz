using MatBiz.Modules.Products.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Products.Services;

/// <summary>The tile of the dashboard: how many active articles, and how many categories and discontinued ones.</summary>
public sealed class ProductTile(ProductsDbContext db) : IDashboardTile
{
    public string? Permission => ProductsModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var active = await db.Product.CountAsync(p => p.Status == ProductStatus.Active, ct);
        var discontinued = await db.Product.CountAsync(p => p.Status == ProductStatus.Discontinued, ct);
        var categories = await db.ProductCategory.CountAsync(ct);
        var note = $"{Ui.Plural(categories, "Kategorie", "Kategorien")} · {Fmt.Integer(discontinued)} ausgelaufen";
        return new DashboardTileValue("Aktive Artikel", Fmt.Integer(active), note, "box", "/products", Order: 20);
    }
}

/// <summary>The global search finds articles by name, number and GTIN.</summary>
public sealed class ProductSearch(ProductsDbContext db) : ISearchProvider
{
    public string Title => "Artikel";

    public string? Permission => ProductsModule.Permissions.Read;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var pattern = SqlLike.Contains(text);
        return await db.Product.AsNoTracking()
            .Where(p => EF.Functions.ILike(p.Name, pattern, "\\") || EF.Functions.ILike(p.Number, pattern, "\\") || (p.Gtin != null && EF.Functions.ILike(p.Gtin, pattern, "\\"))
                || (p.CustomText != null && EF.Functions.ILike(p.CustomText, pattern, "\\")))
            .OrderBy(p => p.Name)
            .Take(max)
            .Select(p => new SearchHit(p.Name, p.Number + (p.Category == null ? "" : " · " + p.Category.Name), "/products/Details?id=" + p.Id, "box"))
            .ToListAsync(ct);
    }
}

/// <summary>An article shared by a link (the role "Anonym"): the product sheet with the sales price, never the purchase price or the remarks.</summary>
public sealed class ProductShare(ProductsDbContext db, ISettings settings) : IShareProvider
{
    public const string Type = "products.product";

    public string ResourceType => Type;

    public string Label => "Produktblatt";

    public string Permission => ProductsModule.Permissions.Read;

    public async Task<SharedResource?> LoadAsync(long resourceId, CancellationToken ct)
    {
        var p = await db.Product.AsNoTracking().Include(x => x.Category).FirstOrDefaultAsync(x => x.Id == resourceId, ct);
        if (p is null)
        {
            return null;
        }

        var currency = settings.Get(ProductsModule.ModuleId, ProductsModule.Settings.Currency) ?? "EUR";
        var sheet = new SharedSection("Produktdaten",
        [
            ("Artikelnummer", p.Number),
            ("Art", Labels.Of(p.Kind)),
            ("Kategorie", p.Category?.Name),
            ("Einheit", p.Unit),
            ("Preis netto", p.MarginScheme ? null : p.SalesPrice is { } net ? Fmt.Money(net, currency) : null),
            ("Preis brutto", ProductService.Gross(p) is { } gross
                ? Fmt.Money(gross, currency) + (p.MarginScheme ? " (differenzbesteuert nach § 25a UStG)" : " (inkl. " + Labels.Vat(p.VatRate) + " MwSt.)") : null),
            ("EAN/GTIN", p.Gtin),
            ("Gewicht", p.WeightKg is { } kg ? Fmt.Number(kg, 2) + " kg" : null),
        ]);
        var sections = new List<SharedSection> { sheet };
        if (!string.IsNullOrWhiteSpace(p.Description))
        {
            sections.Add(new SharedSection("Beschreibung", [("Text", p.Description)]));
        }

        return new SharedResource(p.Name, Labels.Of(p.Status), "box", sections);
    }
}
