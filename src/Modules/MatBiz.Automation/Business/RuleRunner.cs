using MatBiz.Automation.Data;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Events;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Automation.Business;

/// <summary>
/// The handler of every event (<c>On&lt;RuleRunner&gt;("*")</c>, port of generation 2's <c>WorkflowRunner</c>): each active rule of the
/// company that waits for the type of the event runs once (<see cref="RuleEngine"/>). Events of the automation itself and events a run set off
/// start nothing. The kernel delivers nothing while the module is off in the company, and switching it on catches nothing up.
/// </summary>
/// <param name="services">The services of the delivery's scope (the engine works on the module's internal context).</param>
public sealed class RuleRunner(IServiceProvider services) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return services.GetRequiredService<RuleEngine>().HandleAsync(envelope, ct);
    }
}

/// <summary>
/// Removes the finished runs (done or skipped) of the company that are older than <c>automation.keepRunsDays</c>, with their steps; failed runs
/// stay until they are done. Runs as a job of the module in each company where it is on.
/// </summary>
/// <param name="services">The services of the job's scope.</param>
public sealed class RunCleanup(IServiceProvider services) : IModuleJob
{
    public async Task RunAsync(CancellationToken ct)
    {
        var host = services.GetRequiredService<IBizHost>();
        var db = services.GetRequiredService<AutomationDbContext>();
        var days = services.GetRequiredService<IModuleSettings<AutomationModule>>().GetInt(AutomationModule.KeepRunsDays, AutomationModule.DefaultKeepRunsDays);
        var before = host.Clock.GetUtcNow().UtcDateTime.AddDays(-Math.Max(1, days));
        var old = db.RuleRun.Where(r => (r.Status == RuleRunStatus.Done || r.Status == RuleRunStatus.Skipped) && r.FinishedDate != null && r.FinishedDate < before);
        await db.RuleRunStep.Where(s => old.Any(r => r.Id == s.RuleRunId)).ExecuteDeleteAsync(ct);
        await old.ExecuteDeleteAsync(ct);
    }
}
