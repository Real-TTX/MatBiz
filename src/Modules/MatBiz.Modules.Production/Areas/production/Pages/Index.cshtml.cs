using MatBiz.Modules.Production.Data;
using MatBiz.Modules.Production.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Production.Pages;

/// <summary>The production orders: article, quantity, dates, status; open ones by default.</summary>
[RequirePermission(ProductionModule.Permissions.Read)]
public sealed class IndexModel(ProductionService production, IPlatformContext platform, IEventReplay replay) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(ProductionModule.Permissions.Write);

    public bool KnowsProducts { get; private set; }

    public async Task OnGetAsync()
    {
        Head("Fertigungsaufträge", platform.TenantName, ("Artikel & Lager", null), ("Fertigungsaufträge", null));
        KnowsProducts = await production.Products().AnyAsync(HttpContext.RequestAborted);
        var result = await ListBuilder.RunAsync(production.Orders(), Request, Spec, HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        var today = production.Today;
        Table = TableModel.Of("order-table", "Fertigungsaufträge", result.Items,
        [
            (new TableColumn("Auftrag"), o => Ui.NameWithSub(o.Number, $"/production/Details?id={o.Id}", $"{o.ProductName} · {o.ProductNumber}")),
            (new TableColumn("Menge", Numeric: true), o => Ui.Text($"{Fmt.Number(o.Quantity)} {o.Unit}")),
            (new TableColumn("Start", HideOnPhone: true), o => Ui.TextOrNone(o.PlannedStart is { } s ? Fmt.Date(s) : null)),
            (new TableColumn("Termin"), o => o.DueDate is { } d
                ? ProductionService.IsOpen(o) && d < today ? Ui.Pill(Fmt.Date(d), "error") : Ui.Text(Fmt.Date(d))
                : Ui.TextOrNone(null)),
            (new TableColumn("Status"), o => Ui.Pill(Labels.Of(o.Status), Labels.Tone(o.Status))),
        ],
        o => [new RowAction("eye", "Öffnen", $"/production/Details?id={o.Id}")]);
        Table = Table with { EmptyIcon = "layers" };
    }

    /// <summary>Reads the articles that existed before this module was switched on (their stored events, once more).</summary>
    public async Task<IActionResult> OnPostCatalogAsync()
    {
        if (!CanWrite && !platform.Has(ProductionModule.Permissions.Boms))
        {
            return Forbid();
        }

        var count = await replay.ReplayAsync(ProductionModule.ModuleId, ProductionModule.CatalogEvents, HttpContext.RequestAborted);
        Flash(count == 0 ? "Es gibt noch keine Artikel." : $"{Ui.Plural(count, "Ereignis", "Ereignisse")} eingelesen: die Artikel sind jetzt bekannt.");
        return Redirect("/production");
    }

    private static readonly ListSpec<ProductionOrder> Spec = new()
    {
        Id = "production",
        Action = "/production",
        Label = "Fertigungsaufträge",
        Noun = "Aufträge",
        SearchPlaceholder = "Nummer oder Artikel …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(o => EF.Functions.ILike(o.Number, like) || EF.Functions.ILike(o.ProductName, like) || EF.Functions.ILike(o.ProductNumber, like));
        },
        Filters =
        [
            new FilterSpec<ProductionOrder>("stand", "Stand", [new("offen", "Offen"), new("fertig", "Abgeschlossen oder storniert")],
                (q, v) => v == "fertig"
                    ? q.Where(o => o.Status == OrderStatus.Completed || o.Status == OrderStatus.Cancelled)
                    : q.Where(o => o.Status == OrderStatus.Planned || o.Status == OrderStatus.Started)),
            new FilterSpec<ProductionOrder>("status", "Status", ListBuilder.EnumOptions<OrderStatus>(Labels.Of), (q, v) => q.Where(o => o.Status == Enum.Parse<OrderStatus>(v))),
        ],
        Sorts = new Dictionary<string, (string, Func<IQueryable<ProductionOrder>, bool, IOrderedQueryable<ProductionOrder>>)>
        {
            ["number"] = ("Nummer", (q, d) => d ? q.OrderBy(o => o.Number) : q.OrderByDescending(o => o.Number)),
            ["due"] = ("Termin", (q, d) => d ? q.OrderByDescending(o => o.DueDate) : q.OrderBy(o => o.DueDate == null).ThenBy(o => o.DueDate)),
        },
        DefaultSort = "number",
    };
}
