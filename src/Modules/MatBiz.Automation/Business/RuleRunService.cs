using MatBiz.Automation.Data;
using MatBiz.Automation.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Automation.Business;

/// <summary>
/// The protocol of the runs of the company: newest first, by rule and state; a failed run can be run again by hand ("Erneut ausführen"), which
/// does only the steps that are missing. Runs are no audit and no change log; reading needs <see cref="AutomationModule.Read"/>, a retry
/// <see cref="AutomationModule.Manage"/>.
/// </summary>
public sealed class RuleRunService
{
    private readonly IBizHost _host;
    private readonly AutomationDbContext _db;
    private readonly RuleEngine _engine;
    private readonly ICompanyReader _companies;

    // the context is internal, so the constructor is too: the module registers a factory
    internal RuleRunService(IBizHost host, AutomationDbContext db, RuleEngine engine, ICompanyReader companies)
    {
        _host = host;
        _db = db;
        _engine = engine;
        _companies = companies;
    }

    /// <summary>A page of the runs (without their steps), newest first.</summary>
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

        var all = _db.RuleRun.AsNoTracking();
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
        return new PageResult<RuleRunDto>([.. items.Select(r => ToDto(r, rules, withSteps: false))], total, matching, page.Page, page.PageSize);
    }

    /// <summary>One run with its steps; null when there is none in the company.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<RuleRunDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Read);
        if (_host.Actor.CompanyId is null)
        {
            return null;
        }

        var run = await _db.RuleRun.AsNoTracking().Include(r => r.Steps).FirstOrDefaultAsync(r => r.AppId == id, ct);
        return run is null ? null : ToDto(run, await RulesOfAsync([run], ct), withSteps: true);
    }

    /// <summary>
    /// Runs a failed run again now, as the rule is now: the steps that are done stay done, the rest run in order. A step that fails again leaves
    /// the run failed (the answer shows why).
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>not_failed</c>, <c>rule_deleted</c>.</exception>
    public async Task<RuleRunDto> RetryAsync(Guid id, CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Manage);
        if (_host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        var run = await _db.RuleRun.AsNoTracking().FirstOrDefaultAsync(r => r.AppId == id, ct)
                  ?? throw new BizException("not_found", "automation.Error.RunNotFound");
        if (run.Status != RuleRunStatus.Failed)
        {
            throw new BizException("not_failed", "automation.Error.NotFailed");
        }

        if (!await _db.Rule.AnyAsync(r => r.Id == run.RuleId, ct))
        {
            throw new BizException("rule_deleted", "automation.Error.RuleDeleted");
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

    /// <summary>The rules of the company, the deleted ones too (a run keeps its rule).</summary>
    private IQueryable<Rule> Rules() => _db.Rule.AsNoTracking().IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]);

    private async Task<Dictionary<long, Rule>> RulesOfAsync(IReadOnlyList<RuleRun> runs, CancellationToken ct)
    {
        var ids = runs.Select(r => r.RuleId).Distinct().ToList();
        return await Rules().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
    }

    private RuleRunDto ToDto(RuleRun run, IReadOnlyDictionary<long, Rule> rules, bool withSteps)
    {
        var rule = rules.GetValueOrDefault(run.RuleId);
        var deleted = rule is null || rule.UpdateState == UpdateState.Deleted;
        var language = _host.Actor.Language;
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
            run.Status == RuleRunStatus.Failed && !deleted,
            withSteps
                ? [.. run.Steps.OrderBy(s => s.Position).Select(s => new RuleRunStepDto(
                    s.Position,
                    s.ActionId,
                    _engine.Action(s.ActionId) is { } action ? Text.In(language, action.LabelKey) : s.ActionId,
                    s.Status,
                    s.Result,
                    s.Error,
                    RuleData.Utc(s.UpdateDate)))]
                : []);
    }
}
