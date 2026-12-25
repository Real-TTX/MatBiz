using MatBiz.Assistant.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Assistant.Business;

/// <summary>Removes the proposals of the company that are older than <c>assistant.keepDays</c>, decided or not.</summary>
internal sealed class ProposalCleanup(IBizHost host, AssistantDbContext db, IModuleSettings<AssistantModule> settings) : IModuleJob
{
    public Task RunAsync(CancellationToken ct)
    {
        var days = Math.Max(1, settings.GetInt(AssistantModule.KeepDaysKey, AssistantModule.DefaultKeepDays));
        var before = host.Clock.GetUtcNow().UtcDateTime.AddDays(-days);
        return db.Proposal.Where(p => p.CreateDate < before).ExecuteDeleteAsync(ct);
    }
}
