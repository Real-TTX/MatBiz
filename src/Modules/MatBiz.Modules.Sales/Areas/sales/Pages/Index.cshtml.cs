using MatBiz.Modules.Sales.Data;
using MatBiz.Modules.Sales.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Sales.Pages;

/// <summary>Quotes or orders (the filter "art" decides, the menu has one entry each): toolbar, table, pager, actions.</summary>
[RequirePermission(SalesModule.Permissions.Read)]
public sealed class IndexModel(SalesService sales, IPlatformContext platform, IEventReplay replay, ICustomFields customFields, ILookups lookups) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public string? Art { get; set; }

    public SalesKind Kind => Art == "Order" ? SalesKind.Order : SalesKind.Quote;

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(SalesModule.Permissions.Write);

    public bool KnowsCatalog { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (Art is not ("Quote" or "Order"))
        {
            return Redirect("/sales?art=Quote");
        }

        var title = Kind == SalesKind.Quote ? "Angebote" : "Aufträge";
        Head(title, platform.TenantName, ("Vertrieb & Kunden", null), (title, null));
        ViewData["ActiveHref"] = "/sales?art=" + Art;
        KnowsCatalog = await sales.KnowsCatalogAsync(HttpContext.RequestAborted);
        var result = await ListBuilder.RunAsync(sales.Query().Where(d => d.Kind == Kind), Request,
            await Spec().WithCustomFieldsAsync(SalesModule.Records.Document, d => d.CustomValues, customFields, lookups, HttpContext.RequestAborted), HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        Table = TableModel.Of("sales-table", title, result.Items,
        [
            (new TableColumn(Kind == SalesKind.Quote ? "Angebot" : "Auftrag"), d => Ui.NameWithSub(d.Number, $"/sales/Details?id={d.Id}", d.CustomerName)),
            (new TableColumn("Datum", HideOnPhone: true), d => Ui.Text(Fmt.Date(d.DocumentDate))),
            (new TableColumn(Kind == SalesKind.Quote ? "Gültig bis" : "Liefertermin", HideOnPhone: true),
                d => (Kind == SalesKind.Quote ? d.ValidUntil : d.DeliveryDate) is { } date ? Ui.Text(Fmt.Date(date)) : Ui.None),
            (new TableColumn("Netto", Numeric: true), d => Ui.Text(Fmt.Money(d.NetTotal, d.Currency))),
            (new TableColumn("Brutto", Numeric: true, HideOnPhone: true), d => Ui.Text(Fmt.Money(d.GrossTotal, d.Currency))),
            (new TableColumn("Status"), d => Ui.Pill(Labels.Of(d.Status), Labels.Tone(d.Status))),
        ],
        d => [new RowAction("eye", "Öffnen", $"/sales/Details?id={d.Id}"), new RowAction("printer", "Drucken", $"/sales/Print?id={d.Id}")]);
        Table = Table with { EmptyIcon = Kind == SalesKind.Quote ? "file-text" : "receipt" };
        return Page();
    }

    /// <summary>Reads the customers and articles that existed before this module was switched on (their stored events, once more).</summary>
    public async Task<IActionResult> OnPostCatalogAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var count = await replay.ReplayAsync(SalesModule.ModuleId, SalesModule.CatalogEvents, HttpContext.RequestAborted);
        Flash(count == 0 ? "Es gibt noch keine Kunden oder Artikel." : $"{Ui.Plural(count, "Ereignis", "Ereignisse")} eingelesen: Kunden und Artikel sind jetzt bekannt.");
        return Redirect("/sales?art=" + (Art == "Order" ? "Order" : "Quote"));
    }

    private ListSpec<SalesDocument> Spec() => new()
    {
        Id = "sales",
        Action = "/sales",
        Label = Kind == SalesKind.Quote ? "Angebote" : "Aufträge",
        Noun = Kind == SalesKind.Quote ? "Angebote" : "Aufträge",
        Keep = new Dictionary<string, string?> { ["art"] = Art },
        SearchPlaceholder = "Nummer, Kunde oder Referenz …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(d => EF.Functions.ILike(d.Number, like) || EF.Functions.ILike(d.CustomerName, like) || (d.CustomerReference != null && EF.Functions.ILike(d.CustomerReference, like)));
        },
        Filters =
        [
            new FilterSpec<SalesDocument>("stand", "Stand", [new("offen", "In Arbeit"), new("fertig", "Erledigt")],
                (q, v) => v == "offen"
                    ? q.Where(d => d.Status == SalesStatus.Draft || d.Status == SalesStatus.Sent || d.Status == SalesStatus.Open || d.Status == SalesStatus.Confirmed)
                    : q.Where(d => d.Status == SalesStatus.Accepted || d.Status == SalesStatus.Rejected || d.Status == SalesStatus.Completed || d.Status == SalesStatus.Cancelled)),
            new FilterSpec<SalesDocument>("status", "Status",
                [.. (Kind == SalesKind.Quote
                    ? new[] { SalesStatus.Draft, SalesStatus.Sent, SalesStatus.Accepted, SalesStatus.Rejected }
                    : [SalesStatus.Open, SalesStatus.Confirmed, SalesStatus.Completed, SalesStatus.Cancelled]).Select(s => new FilterOption(s.ToString(), Labels.Of(s)))],
                (q, v) => q.Where(d => d.Status == Enum.Parse<SalesStatus>(v))),
        ],
        Sorts = new Dictionary<string, (string, Func<IQueryable<SalesDocument>, bool, IOrderedQueryable<SalesDocument>>)>
        {
            ["date"] = ("Datum", (q, d) => d ? q.OrderBy(x => x.DocumentDate).ThenBy(x => x.Id) : q.OrderByDescending(x => x.DocumentDate).ThenByDescending(x => x.Id)),
            ["number"] = ("Nummer", (q, d) => d ? q.OrderByDescending(x => x.Number) : q.OrderBy(x => x.Number)),
            ["customer"] = ("Kunde", (q, d) => d ? q.OrderByDescending(x => x.CustomerName) : q.OrderBy(x => x.CustomerName)),
            ["value"] = ("Wert", (q, d) => d ? q.OrderBy(x => x.NetTotal) : q.OrderByDescending(x => x.NetTotal)),
        },
        DefaultSort = "date",
    };
}
