using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Editions;

/// <summary>
/// The industries of the actor's company (K-06, ARCHITECTURE 4.5). Applying one is a proposal: it switches on and creates, it never switches
/// off and never deletes; what the company set itself stays, what the industry before set and nobody changed gives way. The sections run in the order of <see cref="EditionRules.Sections"/>, each by its
/// <see cref="IEditionStep"/>; a section without a step is "not applied yet". A step that fails leaves the ones before it done and is named
/// in the result. Then the row <c>kernel.CompanyEdition</c> names the industry (its terms and its order of the areas hold from then on) and the
/// audit log gets <c>edition.applied</c>. Applying twice changes nothing.
/// <para>
/// Reading needs a company; applying needs <see cref="KernelRights.ModulesManage"/> (the system of a company has it: K-22 applies the
/// industry of a new company that way). Who applies may create the value lists, fields, settings and number patterns of the industry for that
/// moment, without the rights for them.
/// </para>
/// </summary>
public sealed class EditionService
{
    /// <summary>The action of the audit log.</summary>
    public const string AppliedAction = "edition.applied";

    private static readonly string[] ApplyRights =
        [KernelRights.ModulesManage, KernelRights.LookupsManage, KernelRights.FieldsManage, KernelRights.SettingsManage, KernelRights.NumbersManage];

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly EditionCatalog _catalog;
    private readonly EditionState _state;
    private readonly EditionRun _run;
    private readonly IModules _modules;
    private readonly ModuleSwitchService _switches;
    private readonly IEnumerable<IEditionStep> _steps;
    private readonly IAuditLog _audit;
    private readonly ILogger<EditionService> _logger;

    internal EditionService(
        IBizHost host,
        KernelDbContext db,
        EditionCatalog catalog,
        EditionState state,
        EditionRun run,
        IModules modules,
        ModuleSwitchService switches,
        IEnumerable<IEditionStep> steps,
        IAuditLog audit,
        ILogger<EditionService> logger)
    {
        _host = host;
        _db = db;
        _catalog = catalog;
        _state = state;
        _run = run;
        _modules = modules;
        _switches = switches;
        _steps = steps;
        _audit = audit;
        _logger = logger;
    }

    /// <summary>Every industry of the installation, by order, the company's marked.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public async Task<IReadOnlyList<EditionDto>> ListAsync(CancellationToken ct = default)
    {
        var company = RequireCompany();
        var current = await _state.EditionOfAsync(company, ct);
        var language = _host.Actor.Language;
        return [.. _catalog.All.Select(e => new EditionDto(e.Id, Text.In(language, e.NameKey), Text.In(language, e.TextKey), e.Icon, e.Order, e.Version, e.Id == current))];
    }

    /// <summary>The industry the company chose; null when it chose none yet.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public async Task<CompanyEditionDto?> CurrentAsync(CancellationToken ct = default)
    {
        RequireCompany();
        var row = await _db.Set<CompanyEdition>().AsNoTracking().FirstOrDefaultAsync(ct);
        if (row is null)
        {
            return null;
        }

        var file = _catalog.Find(row.EditionId);
        var own = row.EditionId.Length == 0;
        var name = own ? Text.In(_host.Actor.Language, "editions.Own.Name") : file is null ? row.EditionId : Text.In(_host.Actor.Language, file.NameKey);
        return new CompanyEditionDto(row.EditionId, name, row.EditionVersion, row.AppliedDate, own, own || file is not null);
    }

    /// <summary>
    /// What applying <paramref name="id"/> (null or empty: own choice) would do, section by section, in the order it is applied; nothing is
    /// changed.
    /// </summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>edition_unknown</c> (at <c>edition</c>).</exception>
    public async Task<EditionPreviewDto> PreviewAsync(string? id, CancellationToken ct = default)
    {
        var company = RequireCompany();
        await PrepareRunAsync(company, id, ct);
        var language = _host.Actor.Language;
        if (string.IsNullOrEmpty(id))
        {
            var changes = OwnChoicePlan(company);
            return new EditionPreviewDto(
                string.Empty,
                Text.In(language, "editions.Own.Name"),
                Text.In(language, "editions.Own.Text"),
                "layers",
                _run.Current == string.Empty,
                [new EditionSectionDto(EditionRules.Modules, SectionTitle(EditionRules.Modules), true, changes)]);
        }

        var edition = Require(id);
        var sections = new List<EditionSectionDto>();
        foreach (var (name, section) in Ordered(edition))
        {
            var step = Step(name);
            var changes = step is null ? [] : await step.PreviewAsync(section, ct);
            sections.Add(new EditionSectionDto(name, SectionTitle(name), step is not null, changes));
        }

        return new EditionPreviewDto(edition.Id, Text.In(language, edition.NameKey), Text.In(language, edition.TextKey), edition.Icon, _run.Current == edition.Id, sections);
    }

    /// <summary>
    /// Applies <paramref name="id"/> to the actor's company (null or empty: own choice, <see cref="ClearAsync"/>): switches on and creates,
    /// never switches off or deletes; then the company's industry is <paramref name="id"/>.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>edition_unknown</c> (at <c>edition</c>).</exception>
    public async Task<EditionResultDto> ApplyAsync(string? id, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(id))
        {
            return await ClearAsync(ct);
        }

        var company = RequireRight();
        var edition = Require(id);
        var done = new List<EditionChangeDto>();
        var problems = new List<EditionProblemDto>();
        using (Elevate())
        {
            await PrepareRunAsync(company, id, ct);
            foreach (var (name, section) in Ordered(edition))
            {
                if (Step(name) is not { } step)
                {
                    continue;
                }

                try
                {
                    // the plan of the moment, then the step: a step reads the section again itself
                    var plan = await step.PreviewAsync(section, ct);
                    await step.ApplyAsync(section, ct);
                    done.AddRange(plan.Where(c => c.Kind is EditionChangeKind.SwitchOn or EditionChangeKind.Create or EditionChangeKind.Set));
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    problems.AddRange(ProblemsOf(name, ex));
                }
            }

            await RememberAsync(company, edition.Id, edition.Version, ct);
        }

        await _audit.WriteAsync(AppliedAction, summary: $"{edition.Id} {edition.Version}" + (problems.Count > 0 ? $" ({problems.Count} problem(s))" : string.Empty), ct: ct);
        _logger.LogInformation("Edition {Edition} {Version} applied in company {Company} with {Problems} problem(s)", edition.Id, edition.Version, company, problems.Count);
        return new EditionResultDto(edition.Id, edition.Version, done, problems);
    }

    /// <summary>
    /// "Own choice": switches on every core module (with what it requires) and takes the terms and the order of the areas of an industry
    /// back. Modules, fields, values and settings stay as they are.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<EditionResultDto> ClearAsync(CancellationToken ct = default)
    {
        var company = RequireRight();
        var done = new List<EditionChangeDto>();
        var problems = new List<EditionProblemDto>();
        using (Elevate())
        {
            await PrepareRunAsync(company, null, ct);
            foreach (var change in OwnChoicePlan(company).Where(c => c.Kind == EditionChangeKind.SwitchOn))
            {
                try
                {
                    await _switches.EnableAsync(change.Key, withRequirements: true, ct);
                    done.Add(change);
                }
                catch (BizException ex)
                {
                    problems.Add(new EditionProblemDto(EditionRules.Modules, change.Key, Text.In(_host.Actor.Language, ex.TextKey, [.. ex.Args])));
                }
            }

            await RememberAsync(company, string.Empty, 0, ct);
        }

        await _audit.WriteAsync(AppliedAction, summary: "own choice" + (problems.Count > 0 ? $" ({problems.Count} problem(s))" : string.Empty), ct: ct);
        return new EditionResultDto(string.Empty, 0, done, problems);
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    /// <summary>The sections of <paramref name="edition"/> in the order they are applied; <c>modules</c> always (it lists the unused core modules).</summary>
    private static IEnumerable<(string Name, JsonElement Section)> Ordered(EditionFile edition)
    {
        foreach (var name in EditionRules.Sections)
        {
            if (edition.Section(name) is { } section)
            {
                yield return (name, section);
            }
            else if (name == EditionRules.Modules)
            {
                yield return (name, default);
            }
        }
    }

    /// <summary>Own choice: every core module, those required first; <c>Skip</c> when it is on.</summary>
    private List<EditionChangeDto> OwnChoicePlan(long company)
    {
        var language = _host.Actor.Language;
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        var open = new Stack<string>(_modules.All.Where(m => m.Tier == ModuleTier.Core).Select(m => m.Id));
        while (open.TryPop(out var id))
        {
            if (_modules.Find(id) is { } module && wanted.Add(id))
            {
                foreach (var required in module.Requires)
                {
                    open.Push(required);
                }
            }
        }

        return
        [
            .. _modules.All.Where(m => wanted.Contains(m.Id)).Select(m => new EditionChangeDto(
                EditionRules.Modules,
                _modules.IsOn(m.Id, company) ? EditionChangeKind.Skip : EditionChangeKind.SwitchOn,
                m.Id,
                Text.In(language, m.Module.NameKey))),
        ];
    }

    private IEditionStep? Step(string section) => _steps.LastOrDefault(s => s.Section == section);

    private async Task PrepareRunAsync(long company, string? target, CancellationToken ct)
    {
        _run.Target = _catalog.Find(target);
        _run.Language = await EditionRun.LanguageOfAsync(_db, company, ct);
        _run.Current = await _state.EditionOfAsync(company, ct);
        _run.WillBeOn.Clear();
        _run.WillBeOn.UnionWith(_modules.On(company).Select(m => m.Id));
    }

    /// <summary>Writes the row of the company when the industry or its version changed, and keeps it for the terms and the menu.</summary>
    private async Task RememberAsync(long company, string editionId, int version, CancellationToken ct)
    {
        var row = await _db.Set<CompanyEdition>().FirstOrDefaultAsync(ct);
        if (row is null)
        {
            row = new CompanyEdition();
            _db.Add(row);
        }
        else if (row.EditionId == editionId && row.EditionVersion == version)
        {
            _state.Set(company, editionId);
            return;
        }

        row.EditionId = editionId;
        row.EditionVersion = version;
        row.AppliedDate = _host.Clock.GetUtcNow().UtcDateTime;
        row.AppliedById = _host.Actor.PersonId;
        await _db.SaveChangesAsync(ct);
        _state.Set(company, editionId);
    }

    /// <summary>Who applies may create what the industry brings: the rights of the steps for the time of the call.</summary>
    private IDisposable Elevate()
    {
        var actor = _host.Actor;
        var rights = new HashSet<string>(actor.Rights, StringComparer.Ordinal);
        rights.UnionWith(ApplyRights);
        return _host.RunAs(actor with { Rights = rights });
    }

    private IEnumerable<EditionProblemDto> ProblemsOf(string section, Exception ex)
    {
        switch (ex)
        {
            case EditionStepException step:
                return step.Problems;
            case BizException biz:
                return [new EditionProblemDto(section, null, Text.In(_host.Actor.Language, biz.TextKey, [.. biz.Args]))];
            default:
                _logger.LogError(ex, "The section {Section} of an edition failed", section);
                return [new EditionProblemDto(section, null, ex.Message)];
        }
    }

    private string SectionTitle(string section) => Text.In(_host.Actor.Language, "editions.Section." + section);

    private EditionFile Require(string id) =>
        _catalog.Find(id) ?? throw new BizException("edition_unknown", "editions.Error.Unknown", id) { Field = "edition" };

    private long RequireCompany() =>
        _host.Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    private long RequireRight()
    {
        var company = RequireCompany();
        if (!_host.Actor.Has(KernelRights.ModulesManage))
        {
            throw new BizException("forbidden", "editions.Error.Forbidden");
        }

        return company;
    }
}
