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
/// <see cref="DeliveryState.Failed"/> after the sixth attempt. Each company's deliveries are sent as the system of that company, the companies
/// of a pass side by side, so a receiver that does not answer holds up no other company; within a company a target that failed in a pass gets
/// no further attempt in that pass. Only the status of an answer is read, never its body. A delivery a module queued for a target of its own
/// (<see cref="IWebhookQueue"/>) carries its address and secret and the header <c>Idempotency-Key</c>.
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
    /// Sends up to <see cref="BatchSize"/> due deliveries (at most <see cref="PerCompany"/> of a company), oldest first per company, the companies
    /// side by side; returns how many were taken (the tests call it directly).
    /// </summary>
    public async Task<int> SendDueAsync(CancellationToken ct = default)
    {
        await _pass.WaitAsync(ct);
        try
        {
            var plan = new List<(long Company, List<long> Ids)>();
            var left = BatchSize;
            foreach (var company in await CompaniesAsync(ct))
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

    /// <summary>The ids of the due deliveries of <paramref name="companyId"/>, oldest first.</summary>
    private async Task<List<long>> DueAsync(long companyId, int limit, CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        using var actor = scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId));
        var now = _clock.GetUtcNow().UtcDateTime;
        return await scope.ServiceProvider.GetRequiredService<KernelDbContext>().Set<WebhookDelivery>().AsNoTracking()
            .Where(d => d.State == DeliveryState.Pending && (d.NextAttemptDate == null || d.NextAttemptDate <= now))
            .OrderBy(d => d.Id)
            .Take(limit)
            .Select(d => d.Id)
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
        var secrets = services.GetRequiredService<ISecretProtector>();
        var outcomes = new Dictionary<long, Outcome>();
        var failedTargets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var delivery in due)
        {
            // a target that failed in this pass waits for the next one: a dead receiver costs a pass one time limit, not one per delivery
            var target = delivery.SubscriptionId?.ToString(CultureInfo.InvariantCulture) ?? delivery.Url ?? string.Empty;
            if (failedTargets.Contains(target))
            {
                continue;
            }

            var hook = delivery.SubscriptionId is { } hookId ? hooks.GetValueOrDefault(hookId) : null;
            var outcome = await SendAsync(delivery, hook, secrets, ct);
            if (outcome is { Reset: false })
            {
                failedTargets.Add(target);
            }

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
            _logger.LogWarning("Webhook {Hook} gave up on {Event} {Id}: {Error}", hook?.AppId.ToString() ?? delivery.Origin, delivery.EventType, delivery.EventId, error);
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
