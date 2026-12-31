using System.Text.Json;
using MatBiz.Contracts.Editions;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Numbers;

/// <summary>
/// The step of an edition for its section <c>numbers</c>, an object range → pattern (<c>{ "invoicing.invoice": "RE-{YYYY}-{NNNN}" }</c>), in the
/// company of <c>IBizHost.Actor</c>. A pattern is set only where the company has none yet (another one stays, <c>Keep</c>, and the change says it) and only when
/// <c>NumberPattern.Problem</c> takes it; a range no installed module declares, or a pattern that cannot be used, is <c>Unavailable</c> and
/// left out. Applying twice changes nothing. K-06 runs it.
/// </summary>
internal sealed class NumberEditionStep : IEditionStep
{
    /// <summary>The section of the edition file.</summary>
    public const string SectionName = "numbers";

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly IModules _modules;

    public NumberEditionStep(IBizHost host, KernelDbContext db, IModules modules)
    {
        _host = host;
        _db = db;
        _modules = modules;
    }

    public string Section => SectionName;

    public async Task<IReadOnlyList<EditionChangeDto>> PreviewAsync(JsonElement section, CancellationToken ct)
    {
        return await PlanAsync(section, ct);
    }

    public async Task ApplyAsync(JsonElement section, CancellationToken ct)
    {
        var plan = await PlanAsync(section, ct);
        var added = false;
        foreach (var change in plan.Where(c => c.Kind == EditionChangeKind.Set))
        {
            _db.Add(new NumberRange { RangeKey = change.Key, Pattern = change.Value! });
            added = true;
        }

        if (added)
        {
            await _db.SaveChangesAsync(ct);
        }
    }

    private async Task<List<EditionChangeDto>> PlanAsync(JsonElement section, CancellationToken ct)
    {
        if (_host.Actor.CompanyId is null)
        {
            throw new MatBiz.Contracts.BizException("no_company", "kernel.Error.NoCompany");
        }

        var plan = new List<EditionChangeDto>();
        if (section.ValueKind != JsonValueKind.Object)
        {
            return plan;
        }

        var language = _host.Actor.Language;
        var ranges = _modules.AllContributions<NumberRangeDefinition>();
        var own = await _db.Set<NumberRange>().AsNoTracking().ToDictionaryAsync(r => r.RangeKey, r => r.Pattern, StringComparer.Ordinal, ct);
        foreach (var entry in section.EnumerateObject())
        {
            var pattern = entry.Value.ValueKind == JsonValueKind.String ? entry.Value.GetString()?.Trim() : null;
            var definition = ranges.FirstOrDefault(r => string.Equals(r.Key, entry.Name, StringComparison.Ordinal));
            var label = definition is null ? null : Text.In(language, definition.LabelKey);
            EditionChangeKind kind;
            if (definition is null || NumberRangeService.ProblemOf(pattern) is not null)
            {
                kind = EditionChangeKind.Unavailable;
            }
            else
            {
                // a key named twice is set once
                kind = own.TryAdd(definition.Key, pattern!) ? EditionChangeKind.Set : own[definition.Key] == pattern ? EditionChangeKind.Skip : EditionChangeKind.Keep;
                pattern = own[definition.Key];
            }

            plan.Add(new EditionChangeDto(SectionName, kind, entry.Name, label, pattern));
        }

        return plan;
    }
}
