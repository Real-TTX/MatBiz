using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Mail;

/// <summary>
/// Sends the queued mails (K-20): every 30 seconds up to <see cref="BatchSize"/> due ones, company by company as the system of that company
/// (<see cref="IBizHost.RunAs"/>), each over the way that holds there. A failure is tried again after 10 minutes and an hour, the third stays
/// failed (<see cref="MailService.SendDueAsync"/>). P-01 later brings a shared planner for work per company; until then this is a background
/// service of its own.
/// </summary>
public sealed class MailSender : BackgroundService
{
    /// <summary>How many due mails a pass sends.</summary>
    public const int BatchSize = 20;

    /// <summary>The pause between two passes.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _clock;
    private readonly ILogger<MailSender> _logger;
    private readonly SemaphoreSlim _pass = new(1, 1);

    public MailSender(IServiceScopeFactory scopes, TimeProvider clock, ILogger<MailSender> logger)
    {
        _scopes = scopes;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>Sends up to <see cref="BatchSize"/> due mails, oldest first per company; returns how many were tried (the tests call it directly).</summary>
    public async Task<int> SendDueAsync(CancellationToken ct = default)
    {
        await _pass.WaitAsync(ct);
        try
        {
            var left = BatchSize;
            foreach (var company in await CompaniesAsync(ct))
            {
                if (left <= 0)
                {
                    break;
                }

                await using var scope = _scopes.CreateAsyncScope();
                using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(company)))
                {
                    left -= await scope.ServiceProvider.GetRequiredService<MailService>().SendDueAsync(left, ct);
                }
            }

            return BatchSize - left;
        }
        finally
        {
            _pass.Release();
        }
    }

    public override void Dispose()
    {
        _pass.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), _clock, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await SendDueAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "The mail sender failed; it tries again at the next pass");
                }

                await Task.Delay(Interval, _clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // the application is stopping
        }
    }

    private async Task<List<long>> CompaniesAsync(CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
        {
            return await scope.ServiceProvider.GetRequiredService<KernelDbContext>().Set<Company>().AsNoTracking()
                .OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(ct);
        }
    }
}
