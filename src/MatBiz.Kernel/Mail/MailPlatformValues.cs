using MatBiz.Contracts.Mail;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Mail;

/// <summary>
/// The mail for the platform (C-01): the tile <c>failedMails</c> (mails given up, over every company, not counting test mails) and <c>degraded</c> while a mail was given up within
/// <see cref="Recent"/> (an old failure nobody sent again does not keep the installation degraded for ever).
/// </summary>
internal sealed class MailPlatformValues(IBizHost host, KernelDbContext db) : IPlatformStateSource, IPlatformHealthSource
{
    /// <summary>A mail given up this long ago or less makes MatBiz <c>degraded</c>.</summary>
    public static readonly TimeSpan Recent = TimeSpan.FromDays(1);

    public string Module => string.Empty;

    public async Task<IReadOnlyList<PlatformValue>> ReadAsync(CancellationToken ct = default)
    {
        var (failed, _) = await CountAsync(ct);
        return [new("failedMails", "platform.Value.FailedMails", PlatformValueKinds.Number, "mail", (long)failed, WarnAbove: 0)];
    }

    public async Task<IReadOnlyList<PlatformProblem>> CheckAsync(CancellationToken ct = default)
    {
        var (_, recent) = await CountAsync(ct);
        return recent > 0 ? [new PlatformProblem("mail", "platform.Health.MailsFailed", recent)] : [];
    }

    /// <summary>The mails given up in every company, and those of them given up within <see cref="Recent"/>.</summary>
    private async Task<(int Failed, int Recent)> CountAsync(CancellationToken ct)
    {
        var since = host.Clock.GetUtcNow().UtcDateTime - Recent;
        int failed = 0, recent = 0;
        foreach (var company in await db.Set<Company>().AsNoTracking().OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(ct))
        {
            using (host.RunAs(BizActor.System(company)))
            {
                // A failed test mail is a check of the settings, answered on the spot on the mail page; it is no mail given up.
                var rows = db.Set<MailDelivery>().AsNoTracking()
                    .Where(d => d.State == MailDeliveryState.Failed && d.TemplateKey != MailService.TestTemplate);
                failed += await rows.CountAsync(ct);
                recent += await rows.CountAsync(d => d.LastAttemptAt >= since, ct);
            }
        }

        return (failed, recent);
    }
}
