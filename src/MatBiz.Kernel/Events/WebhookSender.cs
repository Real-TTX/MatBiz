using System.Globalization;
using System.Reflection;
using System.Text;
using MatBiz.Contracts.Events;
using MatBiz.Domain.Events;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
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
/// <see cref="DeliveryState.Failed"/> after the sixth attempt. Fair for every company and every target: a pass takes of each company the oldest
/// due delivery of each target (a webhook, or the address of a module's target), leaves out a target while one of its deliveries waits for the
/// pause after a failure, and starts after the company it served last; the companies of a pass are sent side by side as the system of each, so
/// a receiver that does not answer holds up neither another company nor another target. Each result is stored as it comes. Only the status of an
/// answer is read, never its body. A delivery a module queued for a target of its own (<see cref="IWebhookQueue"/>) carries its address and
/// secret and the header <c>Idempotency-Key</c>; while the module is off in the company it is ended, and when it is given up the module's
/// <see cref="IWebhookOrigin"/> hears of it.
/// </summary>
public sealed class WebhookSender : BackgroundService
{
    /// <summary>The name of the HTTP client.</summary>
    public const string ClientName = "webhooks";

    /// <summary>How many due deliveries a pass sends.</summary>
    public const int BatchSize = 20;

    /// <summary>How many due deliveries of one company a pass takes.</summary>
    public const int PerCompany = 10;

    /// <summary>How many companies a pass sends for at the same time.</summary>
    public const int CompaniesAtOnce = 8;

    /// <summary>The most of an answer's body the client keeps (it reads only the status and the headers).</summary>
    public const int MaxAnswerBytes = 64 * 1024;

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

    // the company the last pass served last: the next pass starts after it (read and written inside _pass only)
    private long _after;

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

    /// <summary>
    /// Sends up to <see cref="BatchSize"/> due deliveries (at most <see cref="PerCompany"/> of a company, one per target), starting after the
    /// company served last, the companies side by side; returns how many were taken (the tests call it directly).
    /// </summary>
    public async Task<int> SendDueAsync(CancellationToken ct = default)
    {
        await _pass.WaitAsync(ct);
        try
        {
            var plan = new List<(long Company, List<long> Ids)>();
            var left = BatchSize;
            var companies = await CompaniesAsync(ct);
            foreach (var company in companies.Where(c => c > _after).Concat(companies.Where(c => c <= _after)))
            {
                if (left <= 0)
                {
                    break;
                }

                var ids = await DueAsync(company, Math.Min(left, PerCompany), ct);
                if (ids.Count > 0)
                {
                    plan.Add((company, ids));
                    left -= ids.Count;
                }
            }

            if (plan.Count > 0)
            {
                _after = plan[^1].Company;
            }

            // each company in a scope of its own and at the same time: a receiver that does not answer holds up no other company
            using var gate = new SemaphoreSlim(CompaniesAtOnce);
            await Task.WhenAll(plan.Select(async p =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    await SendAsync(p.Company, p.Ids, ct);
                }
                finally
                {
                    gate.Release();
                }
            }));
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

    /// <summary>
    /// The ids of the due deliveries of <paramref name="companyId"/>: the oldest of each target, oldest first, without the targets that wait for
    /// the pause after a failure (one of their deliveries is due later).
    /// </summary>
    private async Task<List<long>> DueAsync(long companyId, int limit, CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        using var actor = scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId));
        var now = _clock.GetUtcNow().UtcDateTime;
        var deliveries = scope.ServiceProvider.GetRequiredService<KernelDbContext>().Set<WebhookDelivery>().AsNoTracking();
        var resting = deliveries.Where(d => d.State == DeliveryState.Pending && d.Attempts > 0 && d.NextAttemptDate > now);
        return await deliveries
            .Where(d => d.State == DeliveryState.Pending && (d.NextAttemptDate == null || d.NextAttemptDate <= now)
                        && !resting.Any(r => r.SubscriptionId == d.SubscriptionId && r.Url == d.Url))
            .GroupBy(d => new { d.SubscriptionId, d.Url })
            .Select(g => g.Min(d => d.Id))
            .OrderBy(id => id)
            .Take(limit)
            .ToListAsync(ct);
    }

    private async Task SendAsync(long companyId, List<long> ids, CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        using var actor = services.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId));
        var db = services.GetRequiredService<KernelDbContext>();
        var due = await db.Set<WebhookDelivery>()
            .Where(d => ids.Contains(d.Id) && d.State == DeliveryState.Pending)
            .OrderBy(d => d.Id)
            .ToListAsync(ct);
        if (due.Count == 0)
        {
            return;
        }

        // a deleted webhook too: its deliveries end as failed
        var hookIds = due.Where(d => d.SubscriptionId != null).Select(d => d.SubscriptionId!.Value).Distinct().ToList();
        var hooks = await db.Set<WebhookSubscription>().AsNoTracking()
            .IgnoreQueryFilters([BizDbContext.SoftDeleteFilter])
            .Where(w => hookIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, ct);
        // the deliveries of a module that is off in the company end, all of them at once, with their envelope and secret
        var modules = services.GetRequiredService<IModules>();
        foreach (var origin in due.Where(d => d.SubscriptionId is null && d.Origin is not null).Select(d => d.Origin!).Distinct(StringComparer.Ordinal).ToList())
        {
            if (modules.Find(origin) is not null && !modules.IsOn(origin, companyId))
            {
                await WebhookQueue.EndAsync(db, origin, null, "The module is off.", _clock.GetUtcNow().UtcDateTime, CancellationToken.None);
                due.RemoveAll(d => d.SubscriptionId is null && d.Origin == origin);
            }
        }

        var secrets = services.GetRequiredService<ISecretProtector>();
        foreach (var delivery in due)
        {
            var hook = delivery.SubscriptionId is { } hookId ? hooks.GetValueOrDefault(hookId) : null;
            var outcome = await SendAsync(delivery, hook, secrets, ct);

            // each result as it comes: a stop in the middle forgets no call that was answered
            await db.SaveChangesAsync(CancellationToken.None);
            if (hook is not null && outcome is not null)
            {
                // the state of the transport, not a change of the webhook: no revision, no audit, no change log
                await db.Set<WebhookSubscription>().Where(w => w.Id == hook.Id).ExecuteUpdateAsync(
                    s => s.SetProperty(w => w.LastDeliveryDate, outcome.At)
                        .SetProperty(w => w.LastStatusCode, outcome.StatusCode)
                        .SetProperty(w => w.FailedInRow, w => outcome.Reset ? 0 : w.FailedInRow + 1),
                    CancellationToken.None);
            }

            if (delivery is { State: DeliveryState.Failed, SubscriptionId: null, Origin: { } origin, IdempotencyKey: { } key })
            {
                await GivenUpAsync(services, origin, key, delivery, ct);
            }
        }
    }

    /// <summary>Tells the module that queued <paramref name="delivery"/> that it was given up; a module that fails here is logged.</summary>
    private async Task GivenUpAsync(IServiceProvider services, string origin, string key, WebhookDelivery delivery, CancellationToken ct)
    {
        var listener = services.GetServices<IWebhookOrigin>().FirstOrDefault(o => string.Equals(o.Origin, origin, StringComparison.Ordinal));
        if (listener is null)
        {
            return;
        }

        try
        {
            await listener.GivenUpAsync(key, delivery.AppId, WebhookService.ToDto(delivery), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "The module {Origin} could not take the end of the webhook delivery {Key}", origin, key);
        }
    }

    /// <summary>One attempt; what it means for its target (null when it was not tried).</summary>
    private async Task<Outcome?> SendAsync(WebhookDelivery delivery, WebhookSubscription? hook, ISecretProtector secrets, CancellationToken ct)
    {
        var own = delivery.SubscriptionId is null;
        if (own ? string.IsNullOrEmpty(delivery.Url) : hook is null || hook.UpdateState == UpdateState.Deleted || !hook.IsActive)
        {
            delivery.State = DeliveryState.Failed;
            delivery.NextAttemptDate = null;
            delivery.LastError = "The webhook was deleted or switched off.";
            return null;
        }

        delivery.Attempts++;
        var url = own ? delivery.Url! : hook!.Url;
        var secret = secrets.Unprotect(own ? delivery.SecretProtected : hook!.SecretProtected) ?? string.Empty;
        var timestamp = _clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(delivery.Payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("X-MatBiz-Event", delivery.EventType);
        request.Headers.TryAddWithoutValidation("X-MatBiz-Delivery", delivery.EventId.ToString());
        request.Headers.TryAddWithoutValidation("X-MatBiz-Timestamp", timestamp);
        request.Headers.TryAddWithoutValidation("X-MatBiz-Signature", WebhookSignature.Sign(secret, timestamp, delivery.Payload));
        if (delivery.IdempotencyKey is { } key)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        }

        int? status = null;
        string error;
        try
        {
            // only the headers: the body of an answer is never read (a receiver that sends without end)
            using var response = await _clients.CreateClient(ClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            status = (int)response.StatusCode;
            delivery.LastStatusCode = status;
            if (response.IsSuccessStatusCode)
            {
                delivery.State = DeliveryState.Delivered;
                delivery.DeliveredDate = _clock.GetUtcNow().UtcDateTime;
                delivery.NextAttemptDate = null;
                delivery.LastError = null;
                return new Outcome(delivery.DeliveredDate.Value, status, Reset: true);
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
            _logger.LogWarning("Webhook {Hook} gave up on {Event} {Id}: {Error}", hook?.AppId.ToString() ?? delivery.Origin, delivery.EventType, delivery.EventId, error);
        }
        else
        {
            delivery.NextAttemptDate = _clock.GetUtcNow().UtcDateTime + Pauses[delivery.Attempts - 1];
        }

        return new Outcome(_clock.GetUtcNow().UtcDateTime, status, Reset: false);
    }

    /// <summary>What an attempt means for its webhook: the answer, and whether the failures in a row start again (else one more).</summary>
    private sealed record Outcome(DateTime At, int? StatusCode, bool Reset);
}
