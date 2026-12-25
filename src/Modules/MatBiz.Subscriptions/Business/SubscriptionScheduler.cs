using MatBiz.Kernel.Modules;

namespace MatBiz.Subscriptions.Business;

/// <summary>
/// The rhythm of the module (K-05): once a minute per company where it is on, as the system of that company: the invoices of the dates that came, the mails that
/// wait, then what comes in the next days.
/// </summary>
internal sealed class SubscriptionScheduler(SubscriptionRunner runner) : IModuleJob
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    public async Task RunAsync(CancellationToken ct)
    {
        await runner.RunDueAsync(ct);
        await runner.NotifyUpcomingAsync(ct);
    }
}
