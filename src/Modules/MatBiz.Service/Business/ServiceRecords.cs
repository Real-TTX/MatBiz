using MatBiz.Contracts.Home;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Service;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using MatBiz.Service.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Service.Business;

/// <summary>Service orders as a kind of record (K-13): found by number, title, customer and installation.</summary>
internal sealed class ServiceOrderSource(IBizHost host, ServiceOrderService orders) : IRecordSource
{
    public string RecordType => ServiceNames.OrderRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await orders.FindAsync(id, ct) is { } found ? Summary(found) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text) ? [.. (await orders.ListAsync(new ListRequest { Search = text, PageSize = max }, ct)).Items.Select(Summary)] : [];

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(ServiceModule.Read);

    private RecordSummaryDto Summary(ServiceOrderDto found) => new(
        new RecordRef(RecordType, found.Id), found.Title, string.Join(" \u00b7 ", new[] { found.Number, found.ContactName }.Where(p => !string.IsNullOrEmpty(p))), ServiceModule.OrderIcon);
}

/// <summary>Whom a service order is for: what leaves the stock for one goes to its customer, so a recall names it.</summary>
internal sealed class ServiceOrderContacts(ServiceDbContext db) : IRecordContacts
{
    public string RecordType => ServiceNames.OrderRecord;

    public async Task<IReadOnlyDictionary<Guid, RecordContact>> ForAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        await db.ServiceOrder.AsNoTracking().Where(o => ids.Contains(o.AppId) && o.ContactId != null).ToDictionaryAsync(o => o.AppId, o => new RecordContact(o.ContactId!.Value, o.ContactName), ct);
}

/// <summary>Installations as a kind of record (K-13): found by number, name, serial number, customer and place.</summary>
internal sealed class AssetSource(IBizHost host, AssetService assets) : IRecordSource
{
    public string RecordType => ServiceNames.AssetRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await assets.FindAsync(id, ct) is { } found ? Summary(found) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text) ? [.. (await assets.ListAsync(new ListRequest { Search = text, PageSize = max }, ct)).Items.Select(Summary)] : [];

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(ServiceModule.Read);

    private RecordSummaryDto Summary(AssetDto found) => new(
        new RecordRef(RecordType, found.Id), found.Name, string.Join(" \u00b7 ", new[] { found.Number, found.ContactName }.Where(p => !string.IsNullOrEmpty(p))), ServiceModule.AssetIcon);
}

/// <summary>The names of what the module adds to other records.</summary>
public static class ServiceTabs
{
    /// <summary>The key of the tab "Anlagen" at a contact.</summary>
    public const string ContactAssets = "service.contactAssets";

    /// <summary>The key of the tab "Serviceauftr\u00e4ge" at a contact.</summary>
    public const string ContactOrders = "service.contactOrders";

    /// <summary>The key of the tab "Serviceauftrag" at an invoice.</summary>
    public const string Invoice = "service.invoice";

    /// <summary>The kind of record of the module contacts.</summary>
    public const string ContactType = "contacts.contact";
}

/// <summary>The tab "Anlagen" at a contact, with the number of those that are looked after.</summary>
internal sealed class ContactAssetsTab(IBizHost host, AssetService assets) : IRecordTabs
{
    public string RecordType => ServiceTabs.ContactType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!host.Actor.Has(ServiceModule.Read))
        {
            return [];
        }

        var count = await assets.CountAsync(record.Id, ct);
        return [new RecordTabDto(ServiceTabs.ContactAssets, Text.In(host.Actor.Language, "service.Tab.Assets"), ServiceModule.AssetIcon, ServiceModule.ContactAssetsPage + "?id=" + record.Id.ToString("D"), count == 0 ? null : count)];
    }
}

/// <summary>The tab "Serviceauftr\u00e4ge" at a contact, with the number of open ones.</summary>
internal sealed class ContactOrdersTab(IBizHost host, ServiceOrderService orders) : IRecordTabs
{
    public string RecordType => ServiceTabs.ContactType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!host.Actor.Has(ServiceModule.Read))
        {
            return [];
        }

        var count = await orders.CountAsync(record.Id, ct);
        return [new RecordTabDto(ServiceTabs.ContactOrders, Text.In(host.Actor.Language, "service.Tab.Orders"), ServiceModule.OrderIcon, ServiceModule.ContactOrdersPage + "?id=" + record.Id.ToString("D"), count == 0 ? null : count)];
    }
}

/// <summary>The tab "Serviceauftrag" at an invoice that was made of one.</summary>
internal sealed class InvoiceOrderTab(IBizHost host, ServiceOrderService orders) : IRecordTabs
{
    public string RecordType => InvoicingDocuments.Invoice;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        return host.Actor.Has(ServiceModule.Read) && await orders.OfInvoiceAsync(record.Id, ct) is not null
            ? [new RecordTabDto(ServiceTabs.Invoice, Text.In(host.Actor.Language, "service.Tab.Invoice"), ServiceModule.OrderIcon, ServiceModule.InvoicePage + "?id=" + record.Id.ToString("D"), null)]
            : [];
    }
}

/// <summary>"Wartungen f\u00e4llig" on "Heute" (K-18): installations whose maintenance is due and not planned, and how many orders are open.</summary>
internal sealed class MaintenanceTile(ServiceOrderService orders) : ITile
{
    public string Id => "service.maintenance";

    public string? Permission => ServiceModule.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 470;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var summary = await orders.SummaryAsync(ct);
        return new TileDto(Id, TileKind.Kpi, context.Text("service.Tile.Due"))
        {
            Icon = ServiceModule.AssetIcon,
            Href = ServiceModule.AssetPages + "?" + AssetList.MaintenanceFilter + "=" + AssetList.Unplanned,
            Kpi = new KpiTile(
                context.Number(summary.Due),
                Note: summary.Open == 1 ? context.Text("service.Tile.Orders.One") : context.Text("service.Tile.Orders", context.Number(summary.Open)),
                Pill: summary.Overdue == 0 ? null : context.Text("service.Tile.Overdue", context.Number(summary.Overdue)),
                PillTone: summary.Overdue == 0 ? TileTone.None : TileTone.Warn)
            {
                RawValue = summary.Due,
            },
        };
    }
}

/// <summary>
/// "Zu erledigen" (K-17): an installation whose maintenance is due, until an order for it is open. One point per installation and day, so one somebody ticked off is there again
/// for the next maintenance.
/// </summary>
internal sealed class MaintenanceTodoSource(IBizHost host, AssetService assets) : ITodoSource
{
    /// <summary>The kind of the points.</summary>
    public const string Kind = "maintenance.due";

    /// <summary>The key of the point of an installation for the maintenance on <paramref name="day"/>.</summary>
    public static string KeyOf(Guid asset, DateOnly day) => "service.maintenance.due:" + asset.ToString("D") + ":" + day.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);

    public string Module => ModuleIds.Service;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var live = new List<string>();
        foreach (var asset in host.Actor.CompanyId is null ? [] : await assets.DueAsync(unplanned: true, ct))
        {
            var key = KeyOf(asset.Id, asset.NextMaintenance!.Value);
            live.Add(key);
            await sink.RaiseAsync(
                new TodoSignal(key, Module, Kind, asset.ContactName is null ? "service.Todo.Due.Own" : "service.Todo.Due")
                {
                    Args = [asset.Name, asset.ContactName ?? string.Empty],
                    Record = new RecordRef(ServiceNames.AssetRecord, asset.Id),
                    ActionKey = "service.Todo.Plan",
                    ActionHref = ServiceModule.AssetPages + "/Details?id=" + asset.Id.ToString("D"),
                    Icon = ServiceModule.AssetIcon,
                    Severity = asset.IsOverdue ? TodoSeverity.Warn : TodoSeverity.Info,
                    DueDate = asset.NextMaintenance,
                    Permission = ServiceModule.Write,
                },
                ct);
        }

        await sink.ResolveMissingAsync(Module, Kind, live, ct);
    }
}
