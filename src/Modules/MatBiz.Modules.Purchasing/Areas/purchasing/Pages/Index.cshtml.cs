using MatBiz.Modules.Purchasing.Data;
using MatBiz.Modules.Purchasing.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Purchasing.Pages;

/// <summary>The purchase orders of the tenant: toolbar, table (late deliveries marked), pager, actions.</summary>
[RequirePermission(PurchasingModule.Permissions.Read)]
public sealed class IndexModel(PurchasingService purchasing, IPlatformContext platform, IEventReplay replay, ICustomFields customFields, ILookups lookups) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(PurchasingModule.Permissions.Write);

    public bool KnowsCatalog { get; private set; }

    public async Task OnGetAsync()
    {
        Head("Bestellungen", platform.TenantName, ("Einkauf", null), ("Bestellungen", null));
        KnowsCatalog = await purchasing.KnowsCatalogAsync(HttpContext.RequestAborted);
        var today = purchasing.Today;
        var result = await ListBuilder.RunAsync(purchasing.Query(), Request,
            await Spec().WithCustomFieldsAsync(PurchasingModule.Records.Order, o => o.CustomValues, customFields, lookups, HttpContext.RequestAborted), HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        Table = TableModel.Of("purchase-table", "Bestellungen", result.Items,
        [
            (new TableColumn("Bestellung"), o => Ui.NameWithSub(o.Number, $"/purchasing/Details?id={o.Id}", o.SupplierName)),
            (new TableColumn("Datum", HideOnPhone: true), o => Ui.Text(Fmt.Date(o.OrderDate))),
            (new TableColumn("Liefertermin"), o => Expected(o, today)),
            (new TableColumn("Netto", Numeric: true), o => Ui.Text(Fmt.Money(o.NetTotal, o.Currency))),
            (new TableColumn("Status"), o => Ui.Pill(Labels.Of(o.Status), Labels.Tone(o.Status))),
        ],
        o => [new RowAction("eye", "Öffnen", $"/purchasing/Details?id={o.Id}"), new RowAction("printer", "Drucken", $"/purchasing/Print?id={o.Id}")]);
        Table = Table with { EmptyIcon = "receipt" };
    }

    public async Task<IActionResult> OnPostCatalogAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var count = await replay.ReplayAsync(PurchasingModule.ModuleId, PurchasingModule.CatalogEvents, HttpContext.RequestAborted);
        Flash(count == 0 ? "Es gibt noch keine Lieferanten oder Artikel." : $"{Ui.Plural(count, "Ereignis", "Ereignisse")} eingelesen: Lieferanten, Preise und Artikel sind jetzt bekannt.");
        return Redirect("/purchasing");
    }

    private static IHtmlContent Expected(PurchaseOrder o, DateOnly today)
    {
        if (o.ExpectedDate is not { } date)
        {
            return Ui.None;
        }

        var late = date < today && o.Status is PurchaseStatus.Ordered or PurchaseStatus.PartiallyReceived;
        return late ? Ui.Pill(Fmt.Date(date), "error") : Ui.Text(Fmt.Date(date));
    }

    private ListSpec<PurchaseOrder> Spec()
    {
        var today = purchasing.Today;
        return new ListSpec<PurchaseOrder>
        {
            Id = "purchasing",
            Action = "/purchasing",
            Label = "Bestellungen",
            Noun = "Bestellungen",
            SearchPlaceholder = "Nummer, Lieferant oder Referenz …",
            Search = (q, text) =>
            {
                var like = SqlLike.Contains(text);
                return q.Where(o => EF.Functions.ILike(o.Number, like) || EF.Functions.ILike(o.SupplierName, like) || (o.SupplierReference != null && EF.Functions.ILike(o.SupplierReference, like)));
            },
            Filters =
            [
                new FilterSpec<PurchaseOrder>("stand", "Stand", [new("offen", "Bestellt, nicht geliefert"), new("spaet", "Überfällig"), new("entwurf", "Entwürfe")],
                    (q, v) => v switch
                    {
                        "entwurf" => q.Where(o => o.Status == PurchaseStatus.Draft),
                        "spaet" => q.Where(o => (o.Status == PurchaseStatus.Ordered || o.Status == PurchaseStatus.PartiallyReceived) && o.ExpectedDate < today),
                        _ => q.Where(o => o.Status == PurchaseStatus.Ordered || o.Status == PurchaseStatus.PartiallyReceived),
                    }),
                new FilterSpec<PurchaseOrder>("status", "Status", ListBuilder.EnumOptions<PurchaseStatus>(Labels.Of), (q, v) => q.Where(o => o.Status == Enum.Parse<PurchaseStatus>(v))),
            ],
            Sorts = new Dictionary<string, (string, Func<IQueryable<PurchaseOrder>, bool, IOrderedQueryable<PurchaseOrder>>)>
            {
                ["date"] = ("Datum", (q, d) => d ? q.OrderBy(x => x.OrderDate).ThenBy(x => x.Id) : q.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.Id)),
                ["expected"] = ("Liefertermin", (q, d) => d ? q.OrderByDescending(x => x.ExpectedDate) : q.OrderBy(x => x.ExpectedDate == null).ThenBy(x => x.ExpectedDate)),
                ["supplier"] = ("Lieferant", (q, d) => d ? q.OrderByDescending(x => x.SupplierName) : q.OrderBy(x => x.SupplierName)),
                ["value"] = ("Wert", (q, d) => d ? q.OrderBy(x => x.NetTotal) : q.OrderByDescending(x => x.NetTotal)),
            },
            DefaultSort = "date",
        };
    }
}
