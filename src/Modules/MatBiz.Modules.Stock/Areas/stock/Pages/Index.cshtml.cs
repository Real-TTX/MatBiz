using MatBiz.Modules.Stock.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Stock.Pages;

/// <summary>The stock of every article (goods): on hand, reserved, available, reorder point; short articles are marked.</summary>
[RequirePermission(StockModule.Permissions.Read)]
public sealed class IndexModel(StockService stock, IPlatformContext platform, IEventReplay replay) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanBook => platform.Has(StockModule.Permissions.Book);

    public bool KnowsProducts { get; private set; }

    public async Task OnGetAsync()
    {
        Head("Bestände", platform.TenantName, ("Artikel & Lager", null), ("Bestände", null));
        KnowsProducts = await stock.KnowsProductsAsync(HttpContext.RequestAborted);
        var result = await ListBuilder.RunAsync(stock.Rows(), Request, Spec, HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        Table = TableModel.Of("stock-table", "Bestände", result.Items,
        [
            (new TableColumn("Artikel"), r => Ui.NameWithSub(r.Name, $"/stock/Product?id={r.ProductId}", r.Number)),
            (new TableColumn("Bestand", Numeric: true), r => Amount(r.OnHand, r.Unit, r.OnHand < 0 ? "error" : null)),
            (new TableColumn("Reserviert", Numeric: true, HideOnPhone: true), r => r.Reserved == 0 ? Ui.None : Ui.Text(StockService.Quantity(r.Reserved))),
            (new TableColumn("Verfügbar", Numeric: true), r => Amount(r.Available, r.Unit, r.Available < 0 ? "warn" : null)),
            (new TableColumn("Meldebestand", Numeric: true, HideOnPhone: true), r => r.MinQuantity is { } min ? Ui.Text(StockService.Quantity(min)) : Ui.None),
            (new TableColumn("Status"), r => r.OnHand < 0 ? Ui.Pill("Fehlbestand", "error") : r.IsLow ? Ui.Pill("Nachbestellen", "warn") : Ui.Pill("OK", "ok")),
        ],
        r => [new RowAction("eye", "Öffnen", $"/stock/Product?id={r.ProductId}")]);
        Table = Table with { EmptyIcon = "layers" };
    }

    public async Task<IActionResult> OnPostCatalogAsync()
    {
        if (!CanBook)
        {
            return Forbid();
        }

        var count = await replay.ReplayAsync(StockModule.ModuleId, StockModule.SourceEvents, HttpContext.RequestAborted);
        Flash(count == 0 ? "Es gibt noch nichts einzulesen." : $"{Ui.Plural(count, "Ereignis", "Ereignisse")} eingelesen: Artikel, Wareneingänge und Aufträge sind gebucht.");
        return Redirect("/stock");
    }

    private static IHtmlContent Amount(decimal value, string unit, string? tone)
        => tone is null ? Ui.Text($"{StockService.Quantity(value)} {unit}") : Ui.Pill($"{StockService.Quantity(value)} {unit}", tone);

    private static readonly ListSpec<StockRow> Spec = new()
    {
        Id = "stock",
        Action = "/stock",
        Label = "Bestände",
        Noun = "Artikel",
        SearchPlaceholder = "Artikel oder Nummer …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(r => EF.Functions.ILike(r.Name, like) || EF.Functions.ILike(r.Number, like));
        },
        Filters =
        [
            new FilterSpec<StockRow>("stand", "Stand", [new("knapp", "Unter Meldebestand"), new("negativ", "Fehlbestand"), new("reserviert", "Mit Reservierung"), new("leer", "Ohne Bestand")],
                (q, v) => v switch
                {
                    "negativ" => q.Where(r => r.OnHand < 0),
                    "reserviert" => q.Where(r => r.Reserved > 0),
                    "leer" => q.Where(r => r.OnHand == 0),
                    _ => q.Where(r => r.MinQuantity != null && r.OnHand < r.MinQuantity),
                }),
        ],
        Sorts = new Dictionary<string, (string, Func<IQueryable<StockRow>, bool, IOrderedQueryable<StockRow>>)>
        {
            ["name"] = ("Artikel", (q, d) => d ? q.OrderByDescending(r => r.Name) : q.OrderBy(r => r.Name)),
            ["number"] = ("Nummer", (q, d) => d ? q.OrderByDescending(r => r.Number) : q.OrderBy(r => r.Number)),
            ["onhand"] = ("Bestand", (q, d) => d ? q.OrderByDescending(r => r.OnHand) : q.OrderBy(r => r.OnHand)),
        },
        DefaultSort = "name",
    };
}
