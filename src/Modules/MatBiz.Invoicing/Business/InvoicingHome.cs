using System.Globalization;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Shell;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;

namespace MatBiz.Invoicing.Business;

/// <summary>
/// The key figure of the module on "Heute" (K-18): what the customers still owe, how many invoices that are and how many of them are overdue. It does
/// not follow the period of the page: an invoice is open until it is paid.
/// </summary>
internal sealed class OpenInvoicesTile(InvoiceService invoices) : ITile
{
    public string Id => "invoicing.receivables";

    public string? Permission => InvoicingModule.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 120;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var sums = await invoices.OpenSumsAsync(ct);

        // the sum in the currency of the company; invoices in another one stand beside it, never added up with it
        var own = sums.FirstOrDefault(s => string.Equals(s.Currency, context.Currency, StringComparison.OrdinalIgnoreCase));
        var others = sums.Where(s => s != own).Select(s => HomeClock.Money(s.Open, s.Currency, context.Culture)).ToList();
        var count = sums.Sum(s => s.OpenCount);
        var overdue = sums.Sum(s => s.OverdueCount);
        var note = count == 0
            ? context.Text("invoicing.Tile.Open.None")
            : context.Text(count == 1 ? "invoicing.Tile.Open.One" : "invoicing.Tile.Open.Count", context.Number(count));
        return new TileDto(Id, TileKind.Kpi, context.Text("invoicing.Tile.Open"))
        {
            Icon = InvoicingModule.InvoiceIcon,
            Href = InvoicingModule.OpenList,
            Kpi = new KpiTile(
                context.Money(own?.Open ?? 0m),
                Note: others.Count == 0 ? note : note + " \u00b7 " + string.Join(" \u00b7 ", others),
                Pill: overdue == 0 ? null : context.Text("invoicing.Tile.Open.Overdue", context.Number(overdue)),
                PillTone: overdue == 0 ? TileTone.None : TileTone.Error)
            {
                RawValue = own?.Open ?? 0m,
            },
        };
    }
}

/// <summary>The overdue invoices, at "Rechnungen".</summary>
internal sealed class OverdueBadge(IBizHost host, InvoiceService invoices) : IMenuBadge
{
    public string Href => InvoicingModule.InvoicePages;

    public async Task<MenuBadge?> GetAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null || !host.Actor.Has(InvoicingModule.Read))
        {
            return null;
        }

        var count = (await invoices.OpenSumsAsync(ct)).Sum(s => s.OverdueCount);
        return count == 0 ? null : MenuBadge.Count(count, MenuBadgeTone.Error, Text.In(host.Actor.Language, "invoicing.Badge.Overdue", count));
    }
}

/// <summary>
/// "Zu erledigen" (K-17): an invoice whose day is over, until it is paid, credited or cancelled. One point per invoice under the stable key
/// <c>invoicing.invoice.overdue:&lt;id&gt;</c>.
/// </summary>
internal sealed class OverdueTodoSource(InvoiceService invoices) : ITodoSource
{
    /// <summary>The kind of the points.</summary>
    public const string Kind = "invoice.overdue";

    /// <summary>The key of an invoice's point.</summary>
    public static string KeyOf(Guid invoice) => "invoicing.invoice.overdue:" + invoice.ToString("D");

    public string Module => ModuleIds.Invoicing;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var overdue = new ListRequest { Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [InvoiceList.StatusFilter] = InvoiceList.Overdue } };
        var live = new List<string>();
        await foreach (var invoice in invoices.AllAsync(overdue, ct))
        {
            live.Add(KeyOf(invoice.Id));
            await sink.RaiseAsync(
                new TodoSignal(KeyOf(invoice.Id), Module, Kind, "invoicing.Todo.Overdue")
                {
                    Args = [invoice.Number ?? string.Empty, invoice.ContactName ?? string.Empty],
                    Record = new RecordRef(InvoicingDocuments.Invoice, invoice.Id),
                    ActionKey = "invoicing.Todo.Open",
                    ActionHref = InvoicingModule.InvoicePages + "/Details?id=" + invoice.Id.ToString("D", CultureInfo.InvariantCulture),
                    Icon = InvoicingModule.InvoiceIcon,
                    Severity = TodoSeverity.Urgent,
                    DueDate = invoice.DueDate,
                    Permission = InvoicingModule.Write,
                },
                ct);
        }

        await sink.ResolveMissingAsync(Module, Kind, live, ct);
    }
}
