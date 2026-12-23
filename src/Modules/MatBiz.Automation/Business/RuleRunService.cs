using MatBiz.Automation.Data;
using MatBiz.Automation.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Automation.Business;

/// <summary>
/// The protocol of the runs of the company: newest first, by rule and state, only runs of events the person may read (the module's right and
/// the right of its kind of record) and that are triggers (never <c>kernel.todo.*</c>); a failed run can be run again by hand ("Erneut ausführen"), which finishes the actions it started with.
/// Runs are no audit and no change log; reading needs <see cref="AutomationModule.Read"/>, a retry <see cref="AutomationModule.Manage"/>.
/// </summary>
public sealed class RuleRunService
{
    private readonly IBizHost _host;
    private readonly AutomationDbContext _db;
    private readonly RuleEngine _engine;
    private readonly ICompanyReader _companies;
    private readonly IEventCatalog _catalog;
    private readonly IWebhookQueue _webhooks;

    // the context is internal, so the constructor is too: the module registers a factory
    internal RuleRunService(IBizHost host, AutomationDbContext db, RuleEngine engine, ICompanyReader companies, IEventCatalog catalog, IWebhookQueue webhooks)
    {
        _host = host;
        _db = db;
        _engine = engine;
        _companies = companies;
        _catalog = catalog;
        _webhooks = webhooks;
    }

    /// <summary>A page of the runs (without their steps) of events the person may read, newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<RuleRunDto>> ListAsync(RunQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        _host.Actor.Demand(AutomationModule.Read);
        var page = new PageQuery(query.Page, query.PageSize).Normalized();
        if (_host.Actor.CompanyId is null)
        {
            return new PageResult<RuleRunDto>([], 0, 0, 1, page.PageSize);
        }

        var readable = Readable();
        var all = _db.RuleRun.AsNoTracking().Where(r => readable.Contains(r.EventType));
        var total = await all.CountAsync(ct);
        var rows = all;
        if (query.RuleId is { } ruleId)
        {
            var id = await Rules().Where(r => r.AppId == ruleId).Select(r => (long?)r.Id).FirstOrDefaultAsync(ct) ?? -1;
            rows = rows.Where(r => r.RuleId == id);
        }

        if (query.Status is { } status)
        {
            rows = rows.Where(r => r.Status == status);
        }

        var matching = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(r => r.StartedDate).ThenByDescending(r => r.Id).Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        var rules = await RulesOfAsync(items, ct);
        return new PageResult<RuleRunDto>([.. items.Select(r => ToDto(r, rules, withSteps: false, deliveries: null))], total, matching, page.Page, page.PageSize);
    }

    /// <summary>One run with its steps (and how the calls of its webhooks stand); null when there is none in the company or the person may not read its event.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<RuleRunDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Read);
        if (_host.Actor.CompanyId is null)
        {
            return null;
        }

        var run = await _db.RuleRun.AsNoTracking().Include(r => r.Steps).FirstOrDefaultAsync(r => r.AppId == id, ct);
        if (run is null || !Shown(run.EventType))
        {
            return null;
        }

        var deliveries = run.Steps
            .Where(s => s.ActionId == WebhookAction.ActionId && Guid.TryParse(s.Result, out _))
            .Select(s => Guid.Parse(s.Result!))
            .ToList();
        return ToDto(run, await RulesOfAsync([run], ct), withSteps: true, deliveries.Count == 0 ? null : await _webhooks.FindAsync(deliveries, ct));
    }

    /// <summary>
    /// Runs a failed run again now: the steps that are done stay done, the rest of the actions it started with run in order. A step that fails
    /// again leaves the run failed (the answer shows why).
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c> (also: the event is gone after <c>automation.keepRunsDays</c>), <c>not_failed</c>,
    /// <c>rule_deleted</c>.
    /// </exception>
    public async Task<RuleRunDto> RetryAsync(Guid id, CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Manage);
        if (_host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        var run = await _db.RuleRun.AsNoTracking().FirstOrDefaultAsync(r => r.AppId == id, ct);
        if (run is null || !Shown(run.EventType))
        {
            throw new BizException("not_found", "automation.Error.RunNotFound");
        }

        if (run.Status != RuleRunStatus.Failed)
        {
            throw new BizException("not_failed", "automation.Error.NotFailed");
        }

        if (!await _db.Rule.AnyAsync(r => r.Id == run.RuleId, ct))
        {
            throw new BizException("rule_deleted", "automation.Error.RuleDeleted");
        }

        if (run.Envelope is null)
        {
            throw new BizException("not_found", "automation.Error.EventGone");
        }

        // the run acts as the system: whoever starts it again must be allowed what its actions do
        foreach (var definition in RuleData.Actions(run.Actions))
        {
            if (_engine.Action(definition.Id) is { } action && action.RequiredRights(definition.Parameters).FirstOrDefault(r => !_host.Actor.Has(r)) is not null)
            {
                throw new BizException(BizActor.ForbiddenCode, "automation.Error.ActionForbidden", Text.In(_host.Actor.Language, action.LabelKey));
            }
        }

        var company = await _companies.CurrentAsync(ct);
        try
        {
            await _engine.RunAsync(run.RuleId, EventEnvelope.FromJson(run.Envelope), company, byHand: true, ct);
        }
        catch (AutomationRunException)
        {
            // the run is stored as failed again, with the reason
        }

        return await FindAsync(id, ct) ?? throw new BizException("not_found", "automation.Error.RunNotFound");
    }

    /// <summary>The types of event the person may read (those of the modules that are on) that are triggers.</summary>
    private List<string> Readable() =>
        [.. _catalog.Events.Select(e => e.Type).Distinct(StringComparer.Ordinal).Where(Shown)];

    /// <summary>Whether runs of <paramref name="type"/> are shown: a trigger the person may read.</summary>
    private bool Shown(string type) => RuleData.IsTrigger(type) && _catalog.MayRead(type);

    /// <summary>The rules of the company, the deleted ones too (a run keeps its rule).</summary>
    private IQueryable<Rule> Rules() => _db.Rule.AsNoTracking().IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]);

    private async Task<Dictionary<long, Rule>> RulesOfAsync(IReadOnlyList<RuleRun> runs, CancellationToken ct)
    {
        var ids = runs.Select(r => r.RuleId).Distinct().ToList();
        return await Rules().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
    }

    private RuleRunDto ToDto(RuleRun run, IReadOnlyDictionary<long, Rule> rules, bool withSteps, IReadOnlyDictionary<Guid, WebhookDeliveryDto>? deliveries)
    {
        var rule = rules.GetValueOrDefault(run.RuleId);
        var deleted = rule is null || rule.UpdateState == UpdateState.Deleted;
        var language = _host.Actor.Language;
        var label = _catalog.Events.Where(e => e.Type == run.EventType).MaxBy(e => e.Version) is { } definition
            ? (TextCatalog.Find(definition.ModuleId + ".Module.Name", language) ?? definition.ModuleId) + ": " + Text.In(language, definition.DescriptionKey)
            : run.EventType;
        return new RuleRunDto(
            run.AppId,
            rule?.AppId ?? Guid.Empty,
            rule?.Name ?? string.Empty,
            run.EventId,
            run.EventType,
            run.RecordType is { } type && run.RecordId is { } recordId ? new RecordRef(type, recordId) : null,
            run.Status,
            run.Attempts,
            RuleData.Utc(run.StartedDate),
            run.FinishedDate is { } finished ? RuleData.Utc(finished) : null,
            run.Error,
            run.Status == RuleRunStatus.Failed && !deleted && run.Envelope is not null,
            withSteps
                ? [.. run.Steps.OrderBy(s => s.Position).Select(s => new RuleRunStepDto(
                    s.Position,
                    s.ActionId,
                    _engine.Action(s.ActionId) is { } action ? Text.In(language, action.LabelKey) : s.ActionId,
                    s.Status,
                    s.Result,
                    s.Error,
                    RuleData.Utc(s.UpdateDate),
                    s.ActionId == WebhookAction.ActionId && Guid.TryParse(s.Result, out var delivery) ? deliveries?.GetValueOrDefault(delivery) : null))]
                : [],
            label);
    }
}
