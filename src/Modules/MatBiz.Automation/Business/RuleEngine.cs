using MatBiz.Automation.Data;
using MatBiz.Automation.Models;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Automation;
using MatBiz.Kernel.Automation;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Security;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Automation.Business;

/// <summary>
/// How a rule runs for an event, shared by <see cref="RuleRunner"/> (every event), <see cref="RuleRunService.RetryAsync"/> ("Erneut ausführen")
/// and the dry run: one <see cref="RuleRun"/> per rule and event, made and finished under an advisory lock of PostgreSQL (two deliveries of the same
/// event at once wait for each other), the conditions, the brake, then the steps in order. A step that is done is never run again; a failed step
/// ends the run as <see cref="RuleRunStatus.Failed"/> and the next attempt starts there. The steps run as the system of the company under the name
/// of the rule, with the run's id as the correlation, so the events they set off start no rule.
/// </summary>
internal sealed class RuleEngine(
    IBizHost host,
    AutomationDbContext db,
    IEnumerable<IAutomationAction> actions,
    IModules modules,
    ISecretProtector protector,
    ICompanyReader companies,
    IRecordLinks links,
    IModuleSettings<AutomationModule> settings,
    ITodoSink todos)
{
    /// <summary>The window of the brake.</summary>
    public static readonly TimeSpan BrakeWindow = TimeSpan.FromHours(1);

    private readonly IReadOnlyList<IAutomationAction> _actions = [.. actions];

    /// <summary>
    /// The actions of the modules that are on in the actor's company, by id; the automation's own always (while it is off nothing reaches them,
    /// and its seeder writes rules for a company that switches it on later).
    /// </summary>
    public IReadOnlyList<IAutomationAction> Actions()
    {
        var company = host.Actor.CompanyId;
        return [.. _actions
            .Where(a => a.Module == ModuleIds.Automation || modules.Find(a.Module) is null || modules.IsOn(a.Module, company))
            .DistinctBy(a => a.Id, StringComparer.Ordinal)];
    }

    /// <summary>The action <paramref name="id"/> of a module that is on; null for none.</summary>
    public IAutomationAction? Action(string id) => Actions().FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.Ordinal));

    /// <summary>The record an event is about, when its kind is known and its module is on.</summary>
    public RecordRef? RecordOf(EventEnvelope envelope) => RuleData.RecordOf(envelope) is { } record && links.TypeOf(record.Type) is not null ? record : null;

    /// <summary>Whether no rule may react to <paramref name="envelope"/>: an event without a company, of the automation itself, or set off by a run.</summary>
    public static bool IsOwn(EventEnvelope envelope) =>
        envelope.CompanyId is null
        || string.Equals(envelope.Source, ModuleIds.Automation, StringComparison.Ordinal)
        || envelope.Type.StartsWith(ModuleIds.Automation + ".", StringComparison.Ordinal)
        || (envelope.CorrelationId?.StartsWith(RuleData.CorrelationPrefix, StringComparison.Ordinal) ?? false);

    /// <summary>
    /// Runs every active rule of the actor's company that waits for the type of <paramref name="envelope"/>. A rule that fails does not stop
    /// the others; at the end the failures are thrown together, so the delivery tries again (only what is missing).
    /// </summary>
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (IsOwn(envelope))
        {
            return;
        }

        var rules = await db.Rule.AsNoTracking().Where(r => r.IsActive && r.EventType == envelope.Type).Select(r => r.Id).ToListAsync(ct);
        if (rules.Count == 0)
        {
            return;
        }

        var company = await companies.CurrentAsync(ct);
        var errors = new List<string>();
        foreach (var rule in rules)
        {
            try
            {
                await RunAsync(rule, envelope, company, byHand: false, ct);
            }
            catch (AutomationRunException ex)
            {
                errors.Add(ex.Message);
            }
        }

        if (errors.Count > 0)
        {
            throw new AutomationRunException(string.Join(" | ", errors));
        }
    }

    /// <summary>
    /// Runs rule <paramref name="ruleId"/> for <paramref name="envelope"/> once: makes its run (or takes the one there is) and does what is
    /// missing. An inactive rule makes no new run, and only <paramref name="byHand"/> goes on with a failed run of a rule that was switched off.
    /// </summary>
    /// <returns>The run; null when the rule is gone or inactive and had none.</returns>
    /// <exception cref="AutomationRunException">A step failed (the run is stored as failed).</exception>
    public async Task<RuleRun?> RunAsync(long ruleId, EventEnvelope envelope, CompanyDto company, bool byHand, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0})", [RuleData.LockKey(ruleId, envelope.Id)], ct);
        var rule = await db.Rule.FirstOrDefaultAsync(r => r.Id == ruleId, ct);
        if (rule is null)
        {
            return null;
        }

        var now = host.Clock.GetUtcNow().UtcDateTime;
        var run = await db.RuleRun.Include(r => r.Steps).FirstOrDefaultAsync(r => r.RuleId == ruleId && r.EventId == envelope.Id, ct);
        if (run is not null)
        {
            if (run.Status is RuleRunStatus.Done or RuleRunStatus.Skipped || (!byHand && !rule.IsActive))
            {
                await tx.CommitAsync(ct);
                return run;
            }

            run.Attempts++;
        }
        else
        {
            if (!rule.IsActive)
            {
                await tx.CommitAsync(ct);
                return null;
            }

            run = await StartAsync(rule, envelope, company, now, ct);
            if (run.Status == RuleRunStatus.Skipped)
            {
                await tx.CommitAsync(ct);
                if (rule.PausedReason is not null && !rule.IsActive)
                {
                    await ReportPausedAsync(rule, ct);
                }

                return run;
            }
        }

        var wasFailed = run.Status == RuleRunStatus.Failed;
        var failure = await StepsAsync(rule, run, envelope, company, ct);
        now = host.Clock.GetUtcNow().UtcDateTime;
        if (failure is null)
        {
            run.Status = RuleRunStatus.Done;
            run.FinishedDate = now;
            run.Error = null;
        }
        else
        {
            run.Status = RuleRunStatus.Failed;
            run.FinishedDate = null;
            run.Error = RuleData.Cut(failure, Rule.ErrorLength);
            if (!wasFailed)
            {
                db.Publish(AutomationEvents.Failed, AutomationEvents.Version, new RuleFailedEvent(rule.AppId, rule.Name, run.AppId, envelope.Id, envelope.Type, run.Error ?? string.Empty));
            }
        }

        await db.SaveChangesAsync(ct);

        // the state of the runs, not a change of the rule: no revision, no audit, no change log
        var error = run.Error;
        await db.Rule.Where(r => r.Id == rule.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.LastError, error), ct);
        await tx.CommitAsync(ct);
        return failure is null ? run : throw new AutomationRunException($"{rule.Name}: {failure}");
    }

    /// <summary>What every action of <paramref name="actions"/> would do for <paramref name="envelope"/>, without doing it.</summary>
    public async Task<IReadOnlyList<DryRunStepDto>> DescribeAsync(Guid ruleId, string ruleName, IReadOnlyList<ActionDto> actions, EventEnvelope envelope, RuleFields fields, CompanyDto company, CancellationToken ct)
    {
        var language = host.Actor.Language;
        var steps = new List<DryRunStepDto>();
        var record = RecordOf(envelope);
        for (var i = 0; i < actions.Count; i++)
        {
            var definition = actions[i];
            var action = Action(definition.Id);
            if (action is null)
            {
                steps.Add(new DryRunStepDto(i + 1, definition.Id, definition.Id, Text.In(language, "automation.Error.ActionUnknown", definition.Id)));
                continue;
            }

            var context = new AutomationContext(ruleId, ruleName, envelope, fields, definition.Parameters, RuleData.StepKey(ruleId, envelope.Id, i + 1), record, company.Language, company.TimeZone);
            steps.Add(new DryRunStepDto(i + 1, action.Id, Text.In(language, action.LabelKey), await action.DescribeAsync(context, ct)));
        }

        return steps;
    }

    /// <summary>A new run: skipped when the conditions do not hold or the brake stops the rule; else counted and stored, ready for its steps.</summary>
    private async Task<RuleRun> StartAsync(Rule rule, EventEnvelope envelope, CompanyDto company, DateTime now, CancellationToken ct)
    {
        var record = RecordOf(envelope);
        var run = new RuleRun
        {
            AppId = Guid.CreateVersion7(),
            RuleId = rule.Id,
            EventId = envelope.Id,
            EventType = envelope.Type,
            RecordType = record?.Type,
            RecordId = record?.Id,
            Status = RuleRunStatus.Running,
            Attempts = 1,
            StartedDate = now,
            Envelope = envelope.ToJson(),
        };
        db.RuleRun.Add(run);

        var fields = RuleFields.Of(envelope.Type, envelope.Data, company.Language);
        if (!RuleCondition.All(RuleData.ToDomain(RuleData.Conditions(rule)), fields))
        {
            Finish(run, RuleRunStatus.Skipped, now, null);
            await db.SaveChangesAsync(ct);
            return run;
        }

        // the brake: a rule that acted more often in the last hour than allowed is switched off and reported
        var limit = settings.GetInt(AutomationModule.MaxRunsPerHour, AutomationModule.DefaultMaxRunsPerHour);
        var since = now - BrakeWindow;
        var recent = await db.RuleRun.CountAsync(r => r.RuleId == rule.Id && r.StartedDate > since && r.Status != RuleRunStatus.Skipped, ct);
        if (recent >= limit)
        {
            var reason = RuleData.Cut(Text.In(company.Language, "automation.Paused.TooManyRuns", limit), Rule.ReasonLength)!;
            rule.IsActive = false;
            rule.PausedReason = reason;
            Finish(run, RuleRunStatus.Skipped, now, reason);
            db.Publish(AutomationEvents.Paused, AutomationEvents.Version, new RulePausedEvent(rule.AppId, rule.Name, reason, limit));
            await db.SaveChangesAsync(ct);
            return run;
        }

        await db.SaveChangesAsync(ct);
        await db.Rule.Where(r => r.Id == rule.Id).ExecuteUpdateAsync(
            s => s.SetProperty(r => r.RunCount, r => r.RunCount + 1).SetProperty(r => r.LastRunDate, now),
            ct);
        return run;
    }

    /// <summary>Runs the steps of <paramref name="run"/> that are not done, in order; the error of the first that fails, or null.</summary>
    private async Task<string?> StepsAsync(Rule rule, RuleRun run, EventEnvelope envelope, CompanyDto company, CancellationToken ct)
    {
        var definitions = RuleData.Actions(rule);
        var secrets = RuleData.Secrets(rule, protector);
        var fields = RuleFields.Of(envelope.Type, envelope.Data, company.Language);
        var record = RecordOf(envelope);
        var available = Actions();
        var actor = BizActor.System(host.Actor.CompanyId) with
        {
            DisplayName = RuleData.Cut(Text.In(company.Language, "automation.Actor", rule.Name), 200)!,
            Language = company.Language,
            TimeZone = company.TimeZone,
            CorrelationId = RuleData.CorrelationPrefix + run.AppId.ToString("N"),
        };

        using var scope = host.RunAs(actor);
        for (var i = 0; i < definitions.Count; i++)
        {
            var position = i + 1;
            var definition = definitions[i];
            var step = run.Steps.FirstOrDefault(s => s.Position == position);
            if (step is { Status: RuleRunStepStatus.Done })
            {
                continue;
            }

            if (step is null)
            {
                step = new RuleRunStep { RuleRunId = run.Id, Position = position, ActionId = definition.Id };
                run.Steps.Add(step);
            }

            step.ActionId = definition.Id;
            string? error;
            try
            {
                var action = available.FirstOrDefault(a => string.Equals(a.Id, definition.Id, StringComparison.Ordinal))
                             ?? throw new InvalidOperationException(Text.In(company.Language, "automation.Error.ActionUnknown", definition.Id));
                var context = new AutomationContext(
                    rule.AppId, rule.Name, envelope, fields, definition.Parameters, RuleData.StepKey(rule.AppId, envelope.Id, position), record,
                    company.Language, company.TimeZone, definition.Key is { } key ? secrets.GetValueOrDefault(key) : null);
                var result = await action.ExecuteAsync(context, ct);
                step.Status = RuleRunStepStatus.Done;
                step.Result = RuleData.Cut(result, RuleRunStep.ResultLength);
                step.Error = null;
                error = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                error = ex is Contracts.BizException biz ? Text.In(company.Language, biz.TextKey, [.. biz.Args]) : ex.Message;
                step.Status = RuleRunStepStatus.Failed;
                step.Error = RuleData.Cut(error, Rule.ErrorLength);
            }

            // each step as it ends: an attempt that stops later keeps what is done
            await db.SaveChangesAsync(ct);
            if (error is not null)
            {
                return $"{position}. {definition.Id}: {error}";
            }
        }

        return null;
    }

    /// <summary>Tells everybody who may manage the rules that MatBiz switched one off: a point of "Zu erledigen" with the right to manage.</summary>
    private async Task ReportPausedAsync(Rule rule, CancellationToken ct)
    {
        // as the automation: the events of the point start no rule
        using var scope = host.RunAs(host.Actor with { CorrelationId = RuleData.CorrelationPrefix + "paused:" + rule.AppId.ToString("N") });
        await todos.RaiseAsync(
            new TodoSignal(PausedKey(rule.AppId), ModuleIds.Automation, "rule.paused", "automation.Todo.Paused")
            {
                Args = [rule.Name],
                ActionKey = "automation.Todo.Paused.Open",
                ActionHref = "/automation/Edit?id=" + rule.AppId.ToString("D"),
                Icon = "alert",
                Severity = Contracts.Todos.TodoSeverity.Warn,
                Permission = AutomationModule.Manage,
            },
            ct);
    }

    /// <summary>The key of the point that reports a paused rule.</summary>
    public static string PausedKey(Guid rule) => "automation.paused:" + rule.ToString("D");

    private static void Finish(RuleRun run, RuleRunStatus status, DateTime now, string? error)
    {
        run.Status = status;
        run.FinishedDate = now;
        run.Error = error;
    }
}

/// <summary>A step of a rule failed: the run is stored as failed; the delivery of the event tries again.</summary>
public sealed class AutomationRunException : Exception
{
    public AutomationRunException()
    {
    }

    public AutomationRunException(string message)
        : base(message)
    {
    }

    public AutomationRunException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
