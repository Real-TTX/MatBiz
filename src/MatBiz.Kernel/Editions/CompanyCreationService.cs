using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Editions;

/// <summary>
/// Creating a company with its industry (K-22): a new company has no module on (<see cref="ModuleDefaults"/>) until the industry chosen here is
/// applied; "own choice" (no industry) switches on every core module. The setup (<c>/Account/Setup</c>), the page of a new company
/// (<c>/Settings/Companies/Edit</c>), the demo and the tests create companies this way.
/// <para>
/// Creating (<see cref="CompanyService.CreateAsync"/>, its own transaction, only an administrator) and applying are two steps: applying runs as
/// the system of the new company (the administrator need not be a member there) in a scope of its own, because the modules' <c>OnEnabledAsync</c>
/// use contexts of their own. When applying fails in part the company stays; the result names what did not work, and the page "Module" applies
/// again.
/// </para>
/// </summary>
public sealed class CompanyCreationService
{
    /// <summary>The field an unknown industry is refused at.</summary>
    public const string EditionField = "edition";

    /// <summary>The icon of "own choice" (as on the page "Module").</summary>
    public const string OwnChoiceIcon = "layers";

    private readonly IBizHost _host;
    private readonly CompanyService _companies;
    private readonly EditionCatalog _catalog;
    private readonly IModules _modules;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<CompanyCreationService> _logger;

    internal CompanyCreationService(
        IBizHost host,
        CompanyService companies,
        EditionCatalog catalog,
        IModules modules,
        IServiceScopeFactory scopes,
        ILogger<CompanyCreationService> logger)
    {
        _host = host;
        _companies = companies;
        _catalog = catalog;
        _modules = modules;
        _scopes = scopes;
        _logger = logger;
    }

    /// <summary>The industries to choose from, by order, and last "own choice" (empty id); each with the modules a new company gets.</summary>
    public Task<IReadOnlyList<EditionChoiceDto>> ChoicesAsync(CancellationToken ct = default)
    {
        var language = _host.Actor.Language;
        var choices = new List<EditionChoiceDto>();
        foreach (var edition in _catalog.All)
        {
            var modules = ModulesOf(edition.Modules.On);
            choices.Add(new EditionChoiceDto(edition.Id, Text.In(language, edition.NameKey), Text.In(language, edition.TextKey), edition.Icon, modules.Count, modules));
        }

        var core = ModulesOf(_modules.All.Where(m => m.Tier == ModuleTier.Core).Select(m => m.Id));
        choices.Add(new EditionChoiceDto(
            string.Empty, Text.In(language, "editions.Own.Name"), Text.In(language, "editions.Own.Text"), OwnChoiceIcon, core.Count, core));
        return Task.FromResult<IReadOnlyList<EditionChoiceDto>>(choices);
    }

    /// <summary>Refuses an industry the installation does not have; null or empty ("own choice") is always good.</summary>
    /// <exception cref="BizException"><c>edition_unknown</c> (at <c>edition</c>).</exception>
    public void Check(string? editionId)
    {
        if (!string.IsNullOrEmpty(editionId) && _catalog.Find(editionId) is null)
        {
            throw new BizException("edition_unknown", "editions.Error.Unknown", editionId) { Field = EditionField };
        }
    }

    /// <summary>
    /// Creates <paramref name="company"/> and applies <paramref name="editionId"/> to it (null or empty: "own choice", every core module). The
    /// industry is checked first: an unknown one makes no company.
    /// </summary>
    /// <exception cref="BizException"><c>edition_unknown</c> (at <c>edition</c>), or what <see cref="CompanyService.CreateAsync"/> refuses.</exception>
    public async Task<CompanyCreatedDto> CreateAsync(CompanyInput company, string? editionId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(company);
        Check(editionId);
        var made = await _companies.CreateAsync(company, ct);
        var id = await _companies.IdOfAsync(made.Id, ct) ?? throw new InvalidOperationException("The new company is gone.");
        var language = _host.Actor.Language;

        EditionResultDto result;
        await using (var scope = _scopes.CreateAsyncScope())
        {
            var host = scope.ServiceProvider.GetRequiredService<IBizHost>();
            using (host.RunAs(BizActor.System(id) with { Language = language }))
            {
                try
                {
                    result = await scope.ServiceProvider.GetRequiredService<EditionService>().ApplyAsync(editionId, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    // the company stays: the page "Module" shows the half state and applies again
                    _logger.LogError(ex, "The edition {Edition} could not be applied to the new company {Company}", editionId, id);
                    var message = ex is BizException biz ? Text.In(language, biz.TextKey, [.. biz.Args]) : ex.Message;
                    result = new EditionResultDto(editionId ?? string.Empty, 0, [], [new EditionProblemDto(EditionRules.Modules, null, message)]);
                }
            }
        }

        if (!result.Succeeded)
        {
            _logger.LogWarning(
                "Company {Company} created with edition {Edition}, {Problems} problem(s): {Messages}",
                id,
                editionId,
                result.Problems.Count,
                string.Join(" | ", result.Problems.Select(p => p.Message)));
        }

        return new CompanyCreatedDto(made.Id, result);
    }

    /// <summary>The names of <paramref name="ids"/> that are installed and of what they require, in the order of the register.</summary>
    private List<string> ModulesOf(IEnumerable<string> ids)
    {
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        var open = new Stack<string>(ids.Where(id => _modules.Find(id) is not null));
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

        var language = _host.Actor.Language;
        return [.. _modules.All.Where(m => wanted.Contains(m.Id)).Select(m => Text.In(language, m.Module.NameKey))];
    }
}
