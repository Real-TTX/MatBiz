using System.Collections.Concurrent;
using System.Text.Json;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Sample;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Records;

/// <summary>
/// The app of the tests of K-13: two test modules with a kind of record and a source each (<c>findone.thing</c> with a reading right,
/// <c>findtwo.part</c> without one), whose records live in memory per company (<see cref="RecordStore"/>); both add a tab and an action to the
/// notes of the sample module (<c>sample.note</c>), and the tab of <c>findone</c> is a page of this test project
/// (<c>Areas/findone/Pages/Tab.cshtml</c>). <see cref="RecordProbe"/> makes a source or a contribution fail. <see cref="RecordsApi"/> is mounted
/// under <c>/api/apps/v1</c> (K-16 mounts it in the product).
/// </summary>
public sealed class RecordsFactory : BizFactory
{
    public RecordsFactory()
        : base(services =>
        {
            // registered in the opposite order of their places: the order of the contributions comes from the modules, not from here
            services.AddBizModule(new FindTwoModule());
            services.AddBizModule(new FindOneModule());
            services.AddSingleton<RecordStore>();
            services.AddSingleton<RecordProbe>();
            services.AddSingleton<IStartupFilter, RecordsApiEndpoints>();

            // the page of the tab of findone lives in this assembly
            services.AddRazorPages().AddApplicationPart(typeof(RecordsFactory).Assembly);
        })
    {
    }

    /// <summary>A company of its own for a test.</summary>
    public static long NewCompany() => Random.Shared.NextInt64(1_000_000, long.MaxValue / 2);

    /// <summary>The records in memory.</summary>
    public RecordStore Store => Services.GetRequiredService<RecordStore>();

    /// <summary>What fails.</summary>
    public RecordProbe Probe => Services.GetRequiredService<RecordProbe>();

    /// <summary>Switches <paramref name="module"/> in <paramref name="company"/> off, runs <paramref name="action"/>, and on again.</summary>
    public async Task WhileOffAsync(long company, string module, Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var admin = TestActors.Admin(company);
        await AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(module));
        try
        {
            await action();
        }
        finally
        {
            await AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(module, false));
        }
    }

    /// <summary>Mounts <see cref="RecordsApi"/> under <c>/api/apps/v1</c> in front of the app's own pipeline.</summary>
    private sealed class RecordsApiEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.MapWhen(
                c => c.Request.Path.StartsWithSegments("/api/apps/v1/search", StringComparison.Ordinal)
                     || c.Request.Path.StartsWithSegments("/api/apps/v1/records", StringComparison.Ordinal),
                branch =>
                {
                    branch.UseRouting();
                    branch.UseEndpoints(e => RecordsApi.Map(e.MapGroup("/api/apps/v1")));
                });
            next(app);
        };
    }
}

/// <summary>The first test module: things, readable with <see cref="Read"/>; a tab and an action on the notes of the sample.</summary>
public sealed class FindOneModule : BizModule
{
    public const string ModuleKey = "findone";

    public const string Type = "findone.thing";

    public const string Read = "findone.things.read";

    public const string TabKey = "findone.extra";

    public override string Id => ModuleKey;

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 10;

    public override void Describe(ModuleBuilder module) => module
        .Right(Read, "findone.Right.Read", RightLevel.Viewer)
        .RecordType(Type, "findone.Thing", "box", "/findone/Things?id={id}", Read)
        .RecordSource<ThingSource>()
        .RecordTabs<OneTabs>()
        .RecordActions<OneActions>()
        .LineExtension<SerialExtension>();
}

/// <summary>The second test module: parts, readable by every member; a tab and an action on the notes of the sample.</summary>
public sealed class FindTwoModule : BizModule
{
    public const string ModuleKey = "findtwo";

    public const string Type = "findtwo.part";

    public override string Id => ModuleKey;

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 20;

    public override void Describe(ModuleBuilder module) => module
        .RecordType(Type, "findtwo.Part", "layers", "/findtwo/Parts/{id}")
        .RecordSource<PartSource>()
        .RecordTabs<TwoTabs>()
        .RecordActions<TwoActions>()
        .LineExtension<RemarkExtension>()
        .CustomFields(Type, "findtwo.Part");
}

/// <summary>The records of the test modules, per company and kind.</summary>
public sealed class RecordStore
{
    private readonly ConcurrentDictionary<(long Company, string Type), ConcurrentBag<RecordSummaryDto>> _records = new();

    /// <summary>Adds a record to <paramref name="company"/> and returns its reference.</summary>
    public RecordRef Add(long company, string type, string title, string? subtitle = null)
    {
        var record = new RecordRef(type, Guid.NewGuid());
        _records.GetOrAdd((company, type), _ => []).Add(new RecordSummaryDto(record, title, subtitle));
        return record;
    }

    /// <summary>The records of <paramref name="company"/> of <paramref name="type"/>.</summary>
    public IEnumerable<RecordSummaryDto> Of(long? company, string type) =>
        company is { } c && _records.TryGetValue((c, type), out var bag) ? bag : [];
}

/// <summary>What the test modules are told to do.</summary>
public sealed class RecordProbe
{
    /// <summary>The kinds whose source throws.</summary>
    public ConcurrentDictionary<string, bool> FailingSources { get; } = new(StringComparer.Ordinal);

    /// <summary>The modules whose tabs and actions throw.</summary>
    public ConcurrentDictionary<string, bool> FailingContributions { get; } = new(StringComparer.Ordinal);

    /// <summary>How often a source was asked to search, by kind.</summary>
    public ConcurrentDictionary<string, int> Searches { get; } = new(StringComparer.Ordinal);
}

/// <summary>A source over <see cref="RecordStore"/> as a module writes one: its company, its right.</summary>
public abstract class StoreSource(IBizHost host, RecordStore store, RecordProbe probe, string type, string? right) : IRecordSource
{
    public string RecordType => type;

    public Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) =>
        Task.FromResult(right is not null && !host.Actor.Has(right) ? null : store.Of(host.Actor.CompanyId, type).FirstOrDefault(r => r.Record.Id == id));

    public Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        probe.Searches.AddOrUpdate(type, 1, (_, n) => n + 1);
        if (probe.FailingSources.ContainsKey(type))
        {
            throw new InvalidOperationException("The source of " + type + " is broken.");
        }

        IReadOnlyList<RecordSummaryDto> hits = right is not null && !host.Actor.Has(right)
            ? []
            : [.. store.Of(host.Actor.CompanyId, type).Where(r => r.Title.Contains(text, StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.Title, StringComparer.Ordinal).Take(max)];
        return Task.FromResult(hits);
    }
}

/// <summary>The source of <c>findone.thing</c>.</summary>
public sealed class ThingSource(IBizHost host, RecordStore store, RecordProbe probe) : StoreSource(host, store, probe, FindOneModule.Type, FindOneModule.Read);

/// <summary>The source of <c>findtwo.part</c>.</summary>
public sealed class PartSource(IBizHost host, RecordStore store, RecordProbe probe) : StoreSource(host, store, probe, FindTwoModule.Type, null);

/// <summary>The tab of findone on a note: a page of this test project; only with its right.</summary>
public sealed class OneTabs(IBizHost host, RecordProbe probe) : IRecordTabs
{
    public string RecordType => SampleModule.NoteType;

    public Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        Fail(probe, FindOneModule.ModuleKey);
        IReadOnlyList<RecordTabDto> tabs = host.Actor.Has(FindOneModule.Read)
            ? [new RecordTabDto(FindOneModule.TabKey, "Dinge", "box", "/findone/Tab?id=" + record.Id, 3)]
            : [];
        return Task.FromResult(tabs);
    }

    internal static void Fail(RecordProbe probe, string module)
    {
        if (probe.FailingContributions.ContainsKey(module))
        {
            throw new InvalidOperationException("The contribution of " + module + " is broken.");
        }
    }
}

/// <summary>The action of findone on a note: a form that posts, with a question first.</summary>
public sealed class OneActions(IBizHost host, RecordProbe probe) : IRecordActions
{
    public string RecordType => SampleModule.NoteType;

    public Task<IReadOnlyList<RecordActionDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        OneTabs.Fail(probe, FindOneModule.ModuleKey);
        IReadOnlyList<RecordActionDto> actions = host.Actor.Has(FindOneModule.Read)
            ? [new RecordActionDto("findone.copy", "Als Ding kopieren", "copy", "/findone/Copy?id=" + record.Id, IsPost: true, ConfirmText: "Wirklich kopieren?", Tone: RecordTone.Primary)]
            : [];
        return Task.FromResult(actions);
    }
}

/// <summary>The tab of findtwo on a note.</summary>
public sealed class TwoTabs(RecordProbe probe) : IRecordTabs
{
    public string RecordType => SampleModule.NoteType;

    public Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        OneTabs.Fail(probe, FindTwoModule.ModuleKey);
        return Task.FromResult<IReadOnlyList<RecordTabDto>>([new RecordTabDto("findtwo.parts", "Teile", "layers", "/findtwo/Parts?note=" + record.Id)]);
    }
}

/// <summary>The action of findtwo on a note: a link.</summary>
public sealed class TwoActions(RecordProbe probe) : IRecordActions
{
    public string RecordType => SampleModule.NoteType;

    public Task<IReadOnlyList<RecordActionDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        OneTabs.Fail(probe, FindTwoModule.ModuleKey);
        return Task.FromResult<IReadOnlyList<RecordActionDto>>([new RecordActionDto("findtwo.part", "Teil anlegen", "plus", "/findtwo/Parts/New?note=" + record.Id)]);
    }
}

/// <summary>
/// The serial number of findone (<c>findone.serial</c>) on lines that move goods: a draft may come without it, finalising needs it; it is
/// kept trimmed as <c>{ "serial": "…" }</c>.
/// </summary>
public sealed class SerialExtension : ILineExtension
{
    public string Id => "findone.serial";

    public bool AppliesTo(LineScope scope) => scope.MovesGoods;

    public Task<IReadOnlyList<LineFieldDto>> FieldsAsync(LineContext line, JsonElement? data, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<LineFieldDto>>([new LineFieldDto("serial", "Seriennummer", LineFieldType.Text, Serial(data), [], Required: true)]);

    public Task<LineExtensionResult> ValidateAsync(LineContext line, JsonElement? data, LineStage stage, CancellationToken ct)
    {
        var serial = Serial(data)?.Trim();
        if (string.IsNullOrEmpty(serial))
        {
            return Task.FromResult(stage == LineStage.Commit ? LineExtensionResult.Fail("serial", "findone.Error.SerialMissing") : LineExtensionResult.Ok(null));
        }

        return Task.FromResult(LineExtensionResult.Ok(JsonSerializer.SerializeToElement(new { serial })));
    }

    public Task<string?> PrintTextAsync(LineContext line, JsonElement? data, CancellationToken ct) =>
        Task.FromResult(Serial(data) is { } serial ? "SN " + serial : null);

    private static string? Serial(JsonElement? data) =>
        data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("serial", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
}

/// <summary>A remark of findtwo (<c>findtwo.remark</c>) on the lines of invoices: at most ten characters.</summary>
public sealed class RemarkExtension : ILineExtension
{
    public string Id => "findtwo.remark";

    public bool AppliesTo(LineScope scope) => scope.DocumentType == "sales.invoice";

    public Task<IReadOnlyList<LineFieldDto>> FieldsAsync(LineContext line, JsonElement? data, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<LineFieldDto>>([new LineFieldDto("text", "Bemerkung", LineFieldType.Text, null, [])]);

    public Task<LineExtensionResult> ValidateAsync(LineContext line, JsonElement? data, LineStage stage, CancellationToken ct)
    {
        var text = data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("text", out var t) ? t.GetString() ?? string.Empty : string.Empty;
        return Task.FromResult(text.Length > 10
            ? LineExtensionResult.Fail("text", "findtwo.Error.TooLong", "10")
            : LineExtensionResult.Ok(data));
    }

    public Task<string?> PrintTextAsync(LineContext line, JsonElement? data, CancellationToken ct) => Task.FromResult<string?>(null);
}
