using System.Globalization;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Todos;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;

namespace MatBiz.Tracking.Business;

/// <summary>Batches as a kind of record (K-13): found by their number, the supplier's and the item.</summary>
internal sealed class BatchSource(IBizHost host, BatchService batches) : IRecordSource
{
    public string RecordType => TrackingNames.BatchRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await batches.GetAsync(id, ct) is { } found ? Summary(found) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text) ? [.. (await batches.ListAsync(new ListRequest { Search = text, PageSize = max }, ct)).Items.Select(Summary)] : [];

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(TrackingRights.Read);

    private RecordSummaryDto Summary(BatchDto found) => new(
        new RecordRef(RecordType, found.Id),
        found.Number,
        string.Join(" \u00b7 ", new[] { found.ItemName, found.BestBefore is { } day ? Text.In(host.Actor.Language, "tracking.BestBefore", TrackingScope.Day(day, host.Actor.Language)) : null }.OfType<string>()),
        TrackingModule.BatchIcon);
}

/// <summary>Serial numbers as a kind of record: found by their number and the item.</summary>
internal sealed class SerialSource(IBizHost host, SerialService serials) : IRecordSource
{
    public string RecordType => TrackingNames.SerialRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await serials.GetAsync(id, ct) is { } found ? Summary(found) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text) ? [.. (await serials.ListAsync(new ListRequest { Search = text, PageSize = max }, ct)).Items.Select(Summary)] : [];

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(TrackingRights.Read);

    private RecordSummaryDto Summary(SerialDto found) => new(
        new RecordRef(RecordType, found.Id),
        found.Number,
        string.Join(" \u00b7 ", new[] { found.ItemName, Text.In(host.Actor.Language, "tracking.SerialStatus." + found.Status) }.OfType<string>()),
        TrackingModule.SerialIcon);
}

/// <summary>
/// The tab "Serien &amp; Chargen" at an item the stock counts, with the movements that wait; also at one that is counted no more, as long as it is still set to numbers.
/// </summary>
internal sealed class ItemTrackingTab(IBizHost host, TrackingScope scope, TrackingSetupService setups) : IRecordTabs
{
    /// <summary>The key of the tab.</summary>
    public const string Key = "tracking.item";

    public string RecordType => TrackingModule.ItemType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!host.Actor.Has(TrackingRights.Read) || await scope.Items.FindAsync(record.Id, ct) is not { } item || await setups.GetAsync(record.Id, ct) is not { } setup
            || (!item.TracksStock && setup.Mode == TrackingMode.None))
        {
            return [];
        }

        return
        [
            new RecordTabDto(Key, Text.In(host.Actor.Language, "tracking.Tab.Item"), TrackingModule.SerialIcon, TrackingModule.ItemPage + "?id=" + record.Id.ToString("D"), setup.Open == 0 ? null : setup.Open),
        ];
    }
}

/// <summary>"L\u00e4uft bald ab" on "Heute" (K-18): the batches in stock whose best before date comes soon or is over. Nothing while no item has batches.</summary>
internal sealed class ExpiringTile(BatchService batches) : ITile
{
    public string Id => "tracking.expiring";

    public string? Permission => TrackingRights.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 172;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var summary = await batches.SummaryAsync(ct);
        if (summary.Tracked == 0)
        {
            return null;
        }

        var count = summary.Expired + summary.Expiring;
        return new TileDto(Id, TileKind.Kpi, context.Text("tracking.Tile.Expiring"))
        {
            Icon = TrackingModule.BatchIcon,
            Href = TrackingModule.ExpiringPage,
            Kpi = new KpiTile(context.Number(count), Note: count == 0 ? context.Text("tracking.Tile.Expiring.None")
                : summary.Expired > 0 ? context.Text("tracking.Tile.Expiring.Over", context.Number(summary.Expired)) : null) { RawValue = count },
        };
    }
}

/// <summary>"Zu erledigen": movements that wait for their numbers.</summary>
internal sealed class OpenTodoSource(AssignmentService assignments) : ITodoSource
{
    /// <summary>The kind of the point.</summary>
    public const string Kind = "tracking.open";

    public string Module => ModuleIds.Tracking;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var count = (await assignments.OpenAsync(ct: ct)).Total;
        if (count > 0)
        {
            await sink.RaiseAsync(
                new TodoSignal(Kind, Module, Kind, count == 1 ? "tracking.Todo.Open.One" : "tracking.Todo.Open")
                {
                    Args = [count.ToString(CultureInfo.InvariantCulture)],
                    ActionKey = "tracking.Todo.Open.Action",
                    ActionHref = TrackingModule.OpenPage,
                    Icon = TrackingModule.SerialIcon,
                    Severity = TodoSeverity.Warn,
                    Permission = TrackingRights.Write,
                },
                ct);
        }

        await sink.ResolveMissingAsync(Module, Kind, count > 0 ? [Kind] : [], ct);
    }
}

/// <summary>
/// The rhythm of the module (K-05), once an hour per company as its system: the journal is followed to its end, should an event have got lost, and people are told once
/// for each batch that its best before date comes soon.
/// </summary>
internal sealed class TrackingJob(JournalFollower follower, BatchService batches) : IModuleJob
{
    public static readonly TimeSpan Every = TimeSpan.FromHours(1);

    public async Task RunAsync(CancellationToken ct)
    {
        await follower.CatchUpAllAsync(ct);
        await batches.NotifyExpiringAsync(ct);
    }
}
