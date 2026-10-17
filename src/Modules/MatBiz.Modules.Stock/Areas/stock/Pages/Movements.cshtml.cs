using MatBiz.Modules.Stock.Data;
using MatBiz.Modules.Stock.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Stock.Pages;

/// <summary>The stock journal: every movement of every article, newest first, with its cause.</summary>
[RequirePermission(StockModule.Permissions.Read)]
public sealed class MovementsModel(StockService stock, IPlatformContext platform, IRecordLinks links) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        Head("Lagerbewegungen", platform.TenantName, ("Artikel & Lager", null), ("Lagerbewegungen", null));
        var result = await ListBuilder.RunAsync(stock.Movements(), Request, Spec, HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        var products = await stock.ProductsAsync(result.Items.Select(m => m.ProductId), HttpContext.RequestAborted);
        var warehouses = (await stock.WarehousesAsync(HttpContext.RequestAborted)).ToDictionary(w => w.Id, w => w.Code);
        Table = TableModel.Of("journal-table", "Lagerbewegungen", result.Items,
        [
            (new TableColumn("Datum"), m => Ui.Text(Fmt.Date(m.MovementDate))),
            (new TableColumn("Artikel"), m => products.TryGetValue(m.ProductId, out var p) ? Ui.NameWithSub(p.Name, $"/stock/Product?id={m.ProductId}", p.Number) : Ui.Text($"Artikel {m.ProductId}")),
            (new TableColumn("Art", HideOnPhone: true), m => Ui.Text(Labels.Of(m.Kind))),
            (new TableColumn("Lager", HideOnPhone: true), m => Ui.Text(warehouses.GetValueOrDefault(m.WarehouseId) ?? "")),
            (new TableColumn("Menge", Numeric: true), m => Ui.Pill(Labels.Signed(m.Quantity), m.Quantity > 0 ? "ok" : "plain")),
            (new TableColumn("Anlass"), m => links.Href(m.ReferenceType, m.ReferenceId) is { } href ? Ui.Link(m.ReferenceLabel ?? "", href) : Ui.TextOrNone(m.ReferenceLabel ?? m.Note)),
        ]);
        Table = Table with { EmptyIcon = "history" };
    }

    private static readonly ListSpec<StockMovement> Spec = new()
    {
        Id = "journal",
        Action = "/stock/Movements",
        Label = "Lagerbewegungen",
        Noun = "Bewegungen",
        SearchPlaceholder = "Anlass oder Bemerkung …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(m => (m.ReferenceLabel != null && EF.Functions.ILike(m.ReferenceLabel, like)) || (m.Note != null && EF.Functions.ILike(m.Note, like)));
        },
        Filters =
        [
            new FilterSpec<StockMovement>("art", "Art", ListBuilder.EnumOptions<MovementKind>(Labels.Of), (q, v) => q.Where(m => m.Kind == Enum.Parse<MovementKind>(v))),
            new FilterSpec<StockMovement>("quelle", "Quelle", [new("einkauf", "Einkauf"), new("vertrieb", "Vertrieb"), new("hand", "Von Hand")],
                (q, v) => v switch
                {
                    "einkauf" => q.Where(m => m.ReferenceType == "purchasing.order"),
                    "vertrieb" => q.Where(m => m.ReferenceType == "sales.order"),
                    _ => q.Where(m => m.ReferenceType == null),
                }),
        ],
        Sorts = new Dictionary<string, (string, Func<IQueryable<StockMovement>, bool, IOrderedQueryable<StockMovement>>)>
        {
            ["newest"] = ("Neueste", (q, d) => d ? q.OrderBy(m => m.Id) : q.OrderByDescending(m => m.Id)),
        },
        DefaultSort = "newest",
    };
}
