using System.Globalization;
using System.Reflection;
using System.Text;
using MatBiz.Contracts.Events;
using MatBiz.Domain.Events;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Events;

/// <summary>
/// Sends the queued webhook deliveries (port of generation 2): a <c>POST</c> with the envelope as JSON and the headers <c>X-MatBiz-Event</c>,
/// <c>X-MatBiz-Delivery</c>, <c>X-MatBiz-Timestamp</c> and <c>X-MatBiz-Signature</c> (<see cref="WebhookSignature"/>), through the HTTP
/// client <see cref="ClientName"/> (10 seconds, no redirects). A failed delivery is tried again after 1, 5, 30 minutes, 2 and 12 hours and is
/// <see cref="DeliveryState.Failed"/> after the sixth attempt. Each company's deliveries are sent as the system of that company.
/// </summary>
public sealed class WebhookSender : BackgroundService
{
    /// <summary>The name of the HTTP client.</summary>
    public const string ClientName = "webhooks";

    /// <summary>How many due deliveries a pass sends.</summary>
    public const int BatchSize = 20;

    /// <summary>The time limit of one delivery.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>The pauses after the first, second … fifth failed attempt; the sixth failure gives up.</summary>
    public static readonly IReadOnlyList<TimeSpan> Pauses =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(12)];

    private readonly IServiceScopeFactory _scopes;
    private readonly IHttpClientFactory _clients;
    private readonly TimeProvider _clock;
    private readonly ILogger<WebhookSender> _logger;
    private readonly SemaphoreSlim _pass = new(1, 1);

    public WebhookSender(IServiceScopeFactory scopes, IHttpClientFactory clients, TimeProvider clock, ILogger<WebhookSender> logger)
    {
        _scopes = scopes;
        _clients = clients;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>The <c>User-Agent</c> of every delivery: <c>MatBiz-Webhooks/&lt;version&gt;</c>.</summary>
    public static string UserAgent { get; } = "MatBiz-Webhooks/" +
        (typeof(WebhookSender).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
         ?? typeof(WebhookSender).Assembly.GetName().Version?.ToString()
         ?? "0");

    /// <summary>Sends up to <see cref="BatchSize"/> due deliveries, oldest first per company; returns how many were tried (the tests call it directly).</summary>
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

                left -= await SendDueAsync(company, left, ct);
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
            await Task.Delay(TimeSpan.FromSeconds(5), _clock, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                var sent = 0;
                try
                {
                    sent = await SendDueAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "The webhook sender failed; it tries again at the next tick");
                }

                await Task.Delay(sent > 0 ? TimeSpan.FromMilliseconds(200) : TimeSpan.FromSeconds(3), _clock, stoppingToken);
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

    private async Task<int> SendDueAsync(long companyId, int limit, CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        using var actor = services.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId));
        var db = services.GetRequiredService<KernelDbContext>();
        var now = _clock.GetUtcNow().UtcDateTime;
        var due = await db.Set<WebhookDelivery>()
            .Where(d => d.State == DeliveryState.Pending && (d.NextAttemptDate == null || d.NextAttemptDate <= now))
            .OrderBy(d => d.Id)
            .Take(limit)
            .ToListAsync(ct);
        if (due.Count == 0)
        {
            return 0;
        }

        // a deleted webhook too: its deliveries end as failed
        var ids = due.Select(d => d.SubscriptionId).Distinct().ToList();
        var hooks = await db.Set<WebhookSubscription>().AsNoTracking()
            .IgnoreQueryFilters([BizDbContext.SoftDeleteFilter])
            .Where(w => ids.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, ct);
        var secrets = services.GetRequiredService<ISecretProtector>();
        var outcomes = new Dictionary<long, Outcome>();
        foreach (var delivery in due)
        {
            var hook = hooks.GetValueOrDefault(delivery.SubscriptionId);
            var outcome = await SendAsync(delivery, hook, secrets, ct);
            if (hook is not null && outcome is not null)
            {
                outcomes[hook.Id] = outcomes.TryGetValue(hook.Id, out var before) ? before.Then(outcome) : outcome;
            }
        }

        await db.SaveChangesAsync(ct);

        // the state of the transport, not a change of the webhook: no revision, no audit, no change log
        foreach (var (id, outcome) in outcomes)
        {
            await db.Set<WebhookSubscription>().Where(w => w.Id == id).ExecuteUpdateAsync(
                s => s.SetProperty(w => w.LastDeliveryDate, outcome.At)
                    .SetProperty(w => w.LastStatusCode, outcome.StatusCode)
                    .SetProperty(w => w.FailedInRow, w => outcome.Reset ? outcome.Failures : w.FailedInRow + outcome.Failures),
                ct);
        }

        return due.Count;
    }

    /// <summary>One attempt; what it means for the webhook (null when it was not tried).</summary>
    private async Task<Outcome?> SendAsync(WebhookDelivery delivery, WebhookSubscription? hook, ISecretProtector secrets, CancellationToken ct)
    {
        if (hook is null || hook.UpdateState == UpdateState.Deleted || !hook.IsActive)
        {
            delivery.State = DeliveryState.Failed;
            delivery.NextAttemptDate = null;
            delivery.LastError = "The webhook was deleted or switched off.";
            return null;
        }

        delivery.Attempts++;
        var timestamp = _clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Post, hook.Url)
        {
            Content = new StringContent(delivery.Payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("X-MatBiz-Event", delivery.EventType);
        request.Headers.TryAddWithoutValidation("X-MatBiz-Delivery", delivery.EventId.ToString());
        request.Headers.TryAddWithoutValidation("X-MatBiz-Timestamp", timestamp);
        request.Headers.TryAddWithoutValidation("X-MatBiz-Signature", WebhookSignature.Sign(secrets.Unprotect(hook.SecretProtected) ?? string.Empty, timestamp, delivery.Payload));

        int? status = null;
        string error;
        try
        {
            using var response = await _clients.CreateClient(ClientName).SendAsync(request, ct);
            status = (int)response.StatusCode;
            delivery.LastStatusCode = status;
            if (response.IsSuccessStatusCode)
            {
                delivery.State = DeliveryState.Delivered;
                delivery.DeliveredDate = _clock.GetUtcNow().UtcDateTime;
                delivery.NextAttemptDate = null;
                delivery.LastError = null;
                return new Outcome(delivery.DeliveredDate.Value, status, Reset: true, Failures: 0);
            }

            error = "HTTP " + status.Value.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException && !ct.IsCancellationRequested)
        {
            error = ex.Message;
        }

        delivery.LastError = error.Length > WebhookDelivery.ErrorLength ? error[..WebhookDelivery.ErrorLength] : error;
        if (delivery.Attempts > Pauses.Count)
        {
            delivery.State = DeliveryState.Failed;
            delivery.NextAttemptDate = null;
            _logger.LogWarning("Webhook {Hook} gave up on {Event} {Id}: {Error}", hook.AppId, delivery.EventType, delivery.EventId, error);
        }
        else
        {
            delivery.NextAttemptDate = _clock.GetUtcNow().UtcDateTime + Pauses[delivery.Attempts - 1];
        }

        return new Outcome(_clock.GetUtcNow().UtcDateTime, status, Reset: false, Failures: 1);
    }

    /// <summary>What the attempts of a pass mean for their webhook: the last answer and the failures in a row.</summary>
    private sealed record Outcome(DateTime At, int? StatusCode, bool Reset, int Failures)
    {
        /// <summary>This outcome followed by <paramref name="next"/>.</summary>
        public Outcome Then(Outcome next) => next.Reset ? next : next with { Reset = Reset, Failures = Failures + next.Failures };
    }
}
