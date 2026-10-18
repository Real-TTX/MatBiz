using MatBiz.Modules.Products.Data;
using MatBiz.Modules.Products.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Products.Pages.Categories;

/// <summary>The categories of the articles, in their order, with the number of articles in each.</summary>
[RequirePermission(ProductsModule.Permissions.Read)]
public sealed class IndexModel(ProductsDbContext db, IPlatformContext platform) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(ProductsModule.Permissions.Write);

    public async Task OnGetAsync()
    {
        Head("Kategorien", platform.TenantName, ("Artikel & Lager", null), ("Kategorien", null));
        var result = await ListBuilder.RunAsync(db.ProductCategory.AsNoTracking().Include(c => c.Products), Request, Spec, HttpContext.RequestAborted);
        var parents = await db.ProductCategory.AsNoTracking().Select(c => new { c.Id, c.ParentId, c.Name }).ToDictionaryAsync(c => c.Id, HttpContext.RequestAborted);
        string Path(ProductCategory c)
        {
            var names = new List<string>();
            var seen = new HashSet<long>();
            for (var current = c.ParentId; current is { } id && seen.Add(id) && parents.TryGetValue(id, out var parent); current = parent.ParentId)
            {
                names.Insert(0, parent.Name);
            }

            return string.Join(" › ", names);
        }

        Toolbar = result.Toolbar;
        Pager = result.Pager;
        Table = TableModel.Of("category-table", "Kategorien", result.Items,
        [
            (new TableColumn("Kategorie"), c => Ui.NameWithSub(c.Name, CanWrite ? $"/products/Categories/Edit?id={c.Id}" : null, Path(c) is { Length: > 0 } path ? "in " + path : null)),
            (new TableColumn("Bild", HideOnPhone: true), c => c.ImageKey is null ? Ui.None
                : new Microsoft.AspNetCore.Html.HtmlString($"<img class=\"mb-thumb\" src=\"/api/v1/products/categories/{c.Id}/image\" alt=\"\" loading=\"lazy\" />")),
            (new TableColumn("Beschreibung", HideOnPhone: true), c => Ui.TextOrNone(c.Description)),
            (new TableColumn("Artikel", Numeric: true), c => Ui.Link(Fmt.Integer(c.Products.Count), $"/products?kategorie={c.Id}")),
        ],
        c => CanWrite
            ? [new RowAction("box", "Artikel zeigen", $"/products?kategorie={c.Id}"), new RowAction("edit", "Bearbeiten", $"/products/Categories/Edit?id={c.Id}")]
            : [new RowAction("box", "Artikel zeigen", $"/products?kategorie={c.Id}")]);
        Table = Table with { EmptyIcon = "tag" };
    }

    private static readonly ListSpec<ProductCategory> Spec = new()
    {
        Id = "categories",
        Action = "/products/Categories",
        Label = "Kategorien",
        Noun = "Kategorien",
        SearchPlaceholder = "Name …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(c => EF.Functions.ILike(c.Name, like));
        },
        Sorts = new Dictionary<string, (string, Func<IQueryable<ProductCategory>, bool, IOrderedQueryable<ProductCategory>>)>
        {
            ["order"] = ("Reihenfolge", (q, d) => d ? q.OrderByDescending(c => c.SortOrder).ThenBy(c => c.Name) : q.OrderBy(c => c.SortOrder).ThenBy(c => c.Name)),
            ["name"] = ("Name", (q, d) => d ? q.OrderByDescending(c => c.Name) : q.OrderBy(c => c.Name)),
        },
        DefaultSort = "order",
    };
}
