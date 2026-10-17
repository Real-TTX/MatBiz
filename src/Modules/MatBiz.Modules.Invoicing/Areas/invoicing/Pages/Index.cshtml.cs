using MatBiz.Modules.Invoicing.Data;
using MatBiz.Modules.Invoicing.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Invoicing.Pages;

/// <summary>Invoices and credit notes: toolbar (open, overdue, drafts), table with what is still open, pager, actions.</summary>
[RequirePermission(InvoicingModule.Permissions.Read)]
public sealed class IndexModel(InvoicingService invoicing, IPlatformContext platform, IEventReplay replay) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(InvoicingModule.Permissions.Write);

    public bool KnowsCatalog { get; private set; }

    public async Task OnGetAsync()
    {
        Head("Rechnungen", platform.TenantName, ("Finanzen", null), ("Rechnungen", null));
        KnowsCatalog = await invoicing.KnowsCatalogAsync(HttpContext.RequestAborted);
        var today = invoicing.Today;
        var result = await ListBuilder.RunAsync(invoicing.Query(), Request, Spec(today), HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        Table = TableModel.Of("invoice-table", "Rechnungen", result.Items,
        [
            (new TableColumn("Beleg"), i => Ui.NameWithSub(i.Number ?? "Entwurf", $"/invoicing/Details?id={i.Id}", $"{Labels.Of(i.Kind)} · {i.CustomerName}")),
            (new TableColumn("Datum", HideOnPhone: true), i => Ui.Text(Fmt.Date(i.InvoiceDate))),
            (new TableColumn("Fällig"), i => i.DueDate is not { } due || i.Kind == InvoiceKind.CreditNote ? Ui.None
                : InvoicingService.IsOverdue(i, today) ? Ui.Pill(Fmt.Date(due), "error") : Ui.Text(Fmt.Date(due))),
            (new TableColumn("Brutto", Numeric: true), i => Ui.Text(Fmt.Money(i.GrossTotal, i.Currency))),
            (new TableColumn("Offen", Numeric: true, HideOnPhone: true), i => i.Status is InvoiceStatus.Issued or InvoiceStatus.PartiallyPaid && i.Kind == InvoiceKind.Invoice
                ? Ui.Text(Fmt.Money(InvoicingService.Open(i), i.Currency)) : Ui.None),
            (new TableColumn("Status"), i => Ui.Pill(Labels.Of(i), Labels.Tone(i.Status))),
        ],
        i => [new RowAction("eye", "Öffnen", $"/invoicing/Details?id={i.Id}"), new RowAction("printer", "Drucken", $"/invoicing/Print?id={i.Id}")]);
        Table = Table with { EmptyIcon = "receipt" };
    }

    public async Task<IActionResult> OnPostCatalogAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var count = await replay.ReplayAsync(InvoicingModule.ModuleId, InvoicingModule.CatalogEvents, HttpContext.RequestAborted);
        Flash(count == 0 ? "Es gibt noch nichts einzulesen." : $"{Ui.Plural(count, "Ereignis", "Ereignisse")} eingelesen: Kunden, Artikel und Aufträge sind jetzt bekannt.");
        return Redirect("/invoicing");
    }

    private static ListSpec<Invoice> Spec(DateOnly today) => new()
    {
        Id = "invoicing",
        Action = "/invoicing",
        Label = "Rechnungen",
        Noun = "Belege",
        SearchPlaceholder = "Nummer, Kunde oder Auftrag …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(i => (i.Number != null && EF.Functions.ILike(i.Number, like)) || EF.Functions.ILike(i.CustomerName, like) || (i.OrderNumber != null && EF.Functions.ILike(i.OrderNumber, like)));
        },
        Filters =
        [
            new FilterSpec<Invoice>("stand", "Stand", [new("offen", "Offen"), new("ueberfaellig", "Überfällig"), new("entwurf", "Entwürfe")],
                (q, v) => v switch
                {
                    "entwurf" => q.Where(i => i.Status == InvoiceStatus.Draft),
                    "ueberfaellig" => q.Where(i => i.Kind == InvoiceKind.Invoice && (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid) && i.DueDate < today),
                    _ => q.Where(i => i.Kind == InvoiceKind.Invoice && (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid)),
                }),
            new FilterSpec<Invoice>("art", "Art", ListBuilder.EnumOptions<InvoiceKind>(Labels.Of), (q, v) => q.Where(i => i.Kind == Enum.Parse<InvoiceKind>(v))),
            new FilterSpec<Invoice>("status", "Status", ListBuilder.EnumOptions<InvoiceStatus>(Labels.Of), (q, v) => q.Where(i => i.Status == Enum.Parse<InvoiceStatus>(v))),
        ],
        Sorts = new Dictionary<string, (string, Func<IQueryable<Invoice>, bool, IOrderedQueryable<Invoice>>)>
        {
            ["date"] = ("Datum", (q, d) => d ? q.OrderBy(x => x.InvoiceDate).ThenBy(x => x.Id) : q.OrderByDescending(x => x.InvoiceDate).ThenByDescending(x => x.Id)),
            ["due"] = ("Fälligkeit", (q, d) => d ? q.OrderByDescending(x => x.DueDate) : q.OrderBy(x => x.DueDate == null).ThenBy(x => x.DueDate)),
            ["customer"] = ("Kunde", (q, d) => d ? q.OrderByDescending(x => x.CustomerName) : q.OrderBy(x => x.CustomerName)),
            ["amount"] = ("Betrag", (q, d) => d ? q.OrderBy(x => x.GrossTotal) : q.OrderByDescending(x => x.GrossTotal)),
        },
        DefaultSort = "date",
    };
}
