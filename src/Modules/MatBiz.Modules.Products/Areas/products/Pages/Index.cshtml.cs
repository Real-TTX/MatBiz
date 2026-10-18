using System.Globalization;
using System.Text;
using MatBiz.Modules.Products.Data;
using MatBiz.Modules.Products.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Products.Pages;

/// <summary>The articles of the tenant: a toolbar (search, filter, sort) above, the table, the pager directly below, the actions below it on the left.</summary>
[RequirePermission(ProductsModule.Permissions.Read)]
public sealed class IndexModel(ProductService products, IPlatformContext platform, ICustomFields customFields, ILookups lookups) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(ProductsModule.Permissions.Write);

    public bool CanExport => platform.Has(ProductsModule.Permissions.Export);

    public bool IsFirst { get; private set; }

    public async Task OnGetAsync()
    {
        Head("Artikel", platform.TenantName, ("Artikel & Lager", null), ("Artikel", null));
        var result = await ListBuilder.RunAsync(products.Query(), Request, await SpecAsync(), HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        IsFirst = result.Toolbar.Total == 0;
        var currency = products.Currency;
        var purchase = products.SeesPurchasePrices;
        var columns = new List<(TableColumn, Func<Product, Microsoft.AspNetCore.Html.IHtmlContent>)>
        {
            (new TableColumn("Artikel"), p => Ui.NameWithSub(p.Name, $"/products/Details?id={p.Id}", p.Number)),
            (new TableColumn("Kategorie", HideOnPhone: true), p => Ui.TextOrNone(p.Category?.Name)),
            (new TableColumn("Einheit", HideOnPhone: true), p => Ui.Text(p.Unit)),
            (new TableColumn("Preis netto", Numeric: true), p => p.SalesPrice is { } net ? Ui.Text(Fmt.Money(net, currency)) : Ui.None),
        };
        if (purchase)
        {
            columns.Add((new TableColumn("Marge", Numeric: true, HideOnPhone: true), p => ProductService.Margin(p) is { } m ? Ui.Text(m.ToString("0.0", Fmt.Culture) + " %") : Ui.None));
        }

        columns.Add((new TableColumn("Status"), p => Ui.Pill(Labels.Of(p.Status), Labels.Tone(p.Status))));
        Table = TableModel.Of("product-table", "Artikel", result.Items, columns,
            p => CanWrite
                ? [new RowAction("eye", "Öffnen", $"/products/Details?id={p.Id}"), new RowAction("edit", "Bearbeiten", $"/products/Edit?id={p.Id}")]
                : [new RowAction("eye", "Öffnen", $"/products/Details?id={p.Id}")]);
        Table = Table with { EmptyIcon = "box" };
    }

    /// <summary>The list as it is filtered and sorted now, as CSV (all pages); the purchase price only with the right to it.</summary>
    public async Task<IActionResult> OnGetExportAsync()
    {
        if (!CanExport)
        {
            return Forbid();
        }

        var spec = await SpecAsync() with { PageSize = 100_000 };
        var result = await ListBuilder.RunAsync(products.Query(), Request, spec, HttpContext.RequestAborted);
        var csv = ProductService.ToCsv(result.Items, products.SeesPurchasePrices);
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"artikel-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    /// <summary>The address of the export with the tools of the list that are in effect.</summary>
    public string ExportUrl
    {
        get
        {
            var url = Toolbar.UrlWithout(string.Empty);
            return url + (url.Contains('?') ? "&" : "?") + "handler=Export";
        }
    }

    private async Task<ListSpec<Product>> SpecAsync()
    {
        var categories = await products.CategoriesAsync(HttpContext.RequestAborted);
        var filters = new List<FilterSpec<Product>>
        {
            new("status", "Status", ListBuilder.EnumOptions<ProductStatus>(Labels.Of), (q, v) => q.Where(p => p.Status == Enum.Parse<ProductStatus>(v))),
            new("art", "Art", ListBuilder.EnumOptions<ProductKind>(Labels.Of), (q, v) => q.Where(p => p.Kind == Enum.Parse<ProductKind>(v))),
        };
        if (categories.Count > 0)
        {
            filters.Add(new("kategorie", "Kategorie", [.. categories.Select(c => new FilterOption(c.Id.ToString(CultureInfo.InvariantCulture), c.Name))],
                (q, v) => long.TryParse(v, CultureInfo.InvariantCulture, out var id) ? q.Where(p => p.CategoryId == id) : q));
        }

        filters.AddRange(await CustomFieldFilters.ForAsync<Product>(ProductsModule.Records.Product, p => p.CustomValues, customFields, lookups, HttpContext.RequestAborted));

        return new ListSpec<Product>
        {
            Id = "products",
            Action = "/products",
            Label = "Artikel",
            Noun = "Artikel",
            SearchPlaceholder = "Name, Nummer oder EAN …",
            Search = (q, text) =>
            {
                var like = SqlLike.Contains(text);
                return q.Where(p => EF.Functions.ILike(p.Name, like) || EF.Functions.ILike(p.Number, like) || (p.Gtin != null && EF.Functions.ILike(p.Gtin, like))
                    || (p.CustomText != null && EF.Functions.ILike(p.CustomText, like)));
            },
            Filters = filters,
            Sorts = new Dictionary<string, (string, Func<IQueryable<Product>, bool, IOrderedQueryable<Product>>)>
            {
                ["name"] = ("Name", (q, d) => d ? q.OrderByDescending(p => p.Name) : q.OrderBy(p => p.Name)),
                ["number"] = ("Artikelnummer", (q, d) => d ? q.OrderByDescending(p => p.Number) : q.OrderBy(p => p.Number)),
                ["price"] = ("Preis", (q, d) => d ? q.OrderByDescending(p => p.SalesPrice).ThenBy(p => p.Name) : q.OrderBy(p => p.SalesPrice).ThenBy(p => p.Name)),
                ["created"] = ("Angelegt", (q, d) => d ? q.OrderByDescending(p => p.CreateDate) : q.OrderBy(p => p.CreateDate)),
            },
            DefaultSort = "name",
        };
    }
}
