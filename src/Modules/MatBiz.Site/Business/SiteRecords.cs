using MatBiz.Contracts.Home;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Site;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Site.Business;

/// <summary>Construction sites as a kind of record (K-13): found by number, name, customer and place.</summary>
internal sealed class SiteSource(IBizHost host, SiteService sites) : IRecordSource
{
    public string RecordType => SiteNames.SiteRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await sites.NameAsync(id, ct) is { } found ? Summary(found) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text) ? [.. (await sites.SearchAsync(text, max, ct)).Select(Summary)] : [];

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(SiteModule.Read);

    private RecordSummaryDto Summary((Guid Id, string Number, string Name, string? Contact) found) => new(
        new RecordRef(RecordType, found.Id), found.Name, string.Join(" \u00b7 ", new[] { found.Number, found.Contact }.Where(p => !string.IsNullOrEmpty(p))), SiteModule.SiteIcon);
}

/// <summary>Sheets of measurements as a kind of record: a link to one and its history find it, the search shows its site.</summary>
internal sealed class MeasurementSource(IBizHost host, MeasurementService sheets) : IRecordSource
{
    public string RecordType => SiteNames.MeasurementRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) =>
        host.Actor.CompanyId is not null && host.Actor.Has(SiteModule.Read) && await sheets.FindAsync(id, ct) is { } found
            ? new RecordSummaryDto(new RecordRef(RecordType, found.Id), found.Title, found.SiteNumber + " \u00b7 " + found.SiteName, SiteModule.SheetIcon)
            : null;

    public Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) => Task.FromResult<IReadOnlyList<RecordSummaryDto>>([]);
}

/// <summary>The files of a site (K-15): whoever reads it sees them, whoever changes it or measures there adds some.</summary>
internal sealed class SiteAttachments(IBizHost host, SiteService sites) : IAttachmentAccess
{
    public string RecordType => SiteNames.SiteRecord;

    public async Task<AttachmentRights> ForAsync(Guid recordId, CancellationToken ct = default)
    {
        var actor = host.Actor;
        return actor.CompanyId is not null && actor.Has(SiteModule.Read) && await sites.NameAsync(recordId, ct) is not null
            ? new AttachmentRights(true, actor.Has(SiteModule.Write) || actor.Has(SiteModule.Measure))
            : AttachmentRights.None;
    }
}

/// <summary>The tab "Baustellen" at a contact, with the number of those that are not closed.</summary>
internal sealed class ContactSitesTab(IBizHost host, SiteService sites) : IRecordTabs
{
    /// <summary>The key of the tab.</summary>
    public const string Key = SiteModule.ContactTab;

    public string RecordType => "contacts.contact";

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!host.Actor.Has(SiteModule.Read))
        {
            return [];
        }

        var count = await sites.CountAsync(record.Id, ct);
        return [new RecordTabDto(Key, Text.In(host.Actor.Language, "site.Tab.Contact"), SiteModule.SiteIcon, SiteModule.ContactPage + "?id=" + record.Id.ToString("D"), count == 0 ? null : count)];
    }
}

/// <summary>"Laufende Baustellen" on "Heute" (K-18), with those that wait for their final invoice.</summary>
internal sealed class SitesTile(SiteService sites) : ITile
{
    public string Id => "site.running";

    public string? Permission => SiteModule.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 480;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (running, accepted) = await sites.SummaryAsync(ct);
        return new TileDto(Id, TileKind.Kpi, context.Text("site.Tile.Running"))
        {
            Icon = SiteModule.SiteIcon,
            Href = SiteModule.SitePages + "?" + SiteList.StatusFilter + "=" + nameof(SiteStatus.Running),
            Kpi = new KpiTile(
                context.Number(running),
                Note: accepted == 0 ? null : context.Text(accepted == 1 ? "site.Tile.Accepted.One" : "site.Tile.Accepted", context.Number(accepted)))
            {
                RawValue = running,
            },
        };
    }
}

/// <summary>
/// "Zu erledigen" (K-17): a site that runs and was never measured, work that waits for its invoice, and money a customer kept back whose day comes. Each point has a key of its own per
/// occasion, so one somebody ticked off comes back only for the next one.
/// </summary>
internal sealed class SiteTodoSource(SiteScope scope) : ITodoSource
{
    public const string MeasureKind = "measurement.missing";

    public const string BillKind = "invoice.due";

    public const string RetentionKind = "retention.due";

    /// <summary>How many days a site runs before somebody asks for its measurements.</summary>
    public const int MeasureAfterDays = 14;

    /// <summary>How many days work waits before somebody asks for its invoice.</summary>
    public const int BillAfterDays = 30;

    /// <summary>How many days before its day the retention is asked for.</summary>
    public const int RetentionBeforeDays = 30;

    public string Module => ModuleIds.Site;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var live = new Dictionary<string, List<string>>(StringComparer.Ordinal) { [MeasureKind] = [], [BillKind] = [], [RetentionKind] = [] };
        if (scope.Actor.CompanyId is not null)
        {
            await foreach (var signal in SignalsAsync(ct))
            {
                live[signal.Kind].Add(signal.Key);
                await sink.RaiseAsync(signal, ct);
            }
        }

        foreach (var (kind, keys) in live)
        {
            await sink.ResolveMissingAsync(Module, kind, keys, ct);
        }
    }

    private async IAsyncEnumerable<TodoSignal> SignalsAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var db = scope.Db;
        var today = await scope.TodayAsync(ct);
        var open = await db.BuildingSite.AsNoTracking().Where(s => s.Status == SiteStatus.Running || s.Status == SiteStatus.Accepted).OrderBy(s => s.Id).ToListAsync(ct);
        var ids = open.Select(s => s.Id).ToList();
        var ordered = (await db.SiteOrder.AsNoTracking().Where(o => ids.Contains(o.SiteId)).Select(o => o.SiteId).Distinct().ToListAsync(ct)).ToHashSet();
        var sheets = (await db.Measurement.AsNoTracking().Where(m => ids.Contains(m.SiteId)).Select(m => new { m.SiteId, m.MeasureDate, IsOpen = m.Status == MeasurementStatus.Final && m.InvoiceId == null && db.MeasurementLine.Any(l => l.MeasurementId == m.Id && l.OrderLineId != null) }).ToListAsync(ct)).ToLookup(m => m.SiteId);
        var states = (await db.LineProgress.AsNoTracking().Where(p => ids.Contains(p.SiteId) && p.Percent > 0m).Select(p => new { p.SiteId, p.Day, p.InvoiceId }).ToListAsync(ct)).ToLookup(p => p.SiteId);
        var invoices = (await db.SiteInvoice.AsNoTracking().Where(i => ids.Contains(i.SiteId) && i.Status != SiteInvoiceStatus.Cancelled).Select(i => new { i.SiteId, i.Kind, i.Status, i.Basis }).ToListAsync(ct)).ToLookup(i => i.SiteId);
        var billable = await scope.BillableAsync(db, ids, null, ct);
        var bases = await scope.BasesAsync(db, ids, ct);
        foreach (var site in open.Where(s => ordered.Contains(s.Id)))
        {
            // what is billed by one state in percent needs no sheet: so says the last invoice or the setting, and a first draft that waits
            if (site.Status == SiteStatus.Running && site.StartDate is { } start && start.AddDays(MeasureAfterDays) <= today && !sheets[site.Id].Any() && !states[site.Id].Any()
                && bases[site.Id] != BillingBasis.Percent && !invoices[site.Id].Any(i => i.Basis == BillingBasis.Percent))
            {
                yield return Of(MeasureKind, site, "site.Todo.Measure", "site.Todo.Measure.Do", start.AddDays(MeasureAfterDays), start, SiteModule.Measure, "measurements");
            }

            if (invoices[site.Id].Any(i => i.Status == SiteInvoiceStatus.Draft || i.Kind == SiteInvoiceKind.Final))
            {
                continue;
            }

            if (site is { Status: SiteStatus.Accepted, AcceptanceDate: { } accepted })
            {
                yield return Of(BillKind, site, "site.Todo.Final", "site.Todo.Bill.Do", accepted, accepted, SiteModule.ReadInvoices, "invoices");
                continue;
            }

            var work = sheets[site.Id].Where(m => m.IsOpen).Select(m => m.MeasureDate).Concat(states[site.Id].Where(p => p.InvoiceId is null).Select(p => p.Day)).ToList();
            if (work.Count > 0 && billable.Contains(site.Id) && work.Min().AddDays(BillAfterDays) <= today)
            {
                yield return Of(BillKind, site, "site.Todo.Bill", "site.Todo.Bill.Do", work.Min().AddDays(BillAfterDays), work.Min(), SiteModule.ReadInvoices, "invoices");
            }
        }

        // money that is kept back is asked for also when the site is closed; one point for each day it is due. The day of the site counts: it is often agreed after the invoices
        var until = today.AddDays(RetentionBeforeDays);
        var kept = await db.SiteInvoice.AsNoTracking().Include(i => i.Site)
            .Where(i => i.Status == SiteInvoiceStatus.Issued && i.RetentionPercent > 0m && (i.Site!.RetentionDueDate ?? i.RetentionDueDate) <= until).OrderBy(i => i.Id).ToListAsync(ct);
        foreach (var due in kept.GroupBy(i => (i.SiteId, Day: (i.Site!.RetentionDueDate ?? i.RetentionDueDate)!.Value)))
        {
            yield return Of(RetentionKind, due.First().Site!, "site.Todo.Retention", "site.Todo.Retention.Do", due.Key.Day, due.Key.Day, SiteModule.ReadInvoices, "invoices") with
            {
                Severity = due.Key.Day < today ? TodoSeverity.Warn : TodoSeverity.Info,
            };
        }
    }

    private TodoSignal Of(string kind, Models.BuildingSite site, string title, string action, DateOnly due, DateOnly occasion, string right, string tab) => new(
        "site." + kind + ":" + site.AppId.ToString("D") + ":" + occasion.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture), Module, kind, title)
    {
        Args = [site.Number, site.Name],
        Record = new RecordRef(SiteNames.SiteRecord, site.AppId),
        ActionKey = action,
        ActionHref = SiteModule.SitePages + "/Details?tab=" + tab + "&id=" + site.AppId.ToString("D"),
        Icon = SiteModule.SiteIcon,
        Severity = TodoSeverity.Info,
        DueDate = due,
        Permission = right,
    };
}
