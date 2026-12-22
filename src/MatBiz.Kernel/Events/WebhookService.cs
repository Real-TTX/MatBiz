using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Domain.Events;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Security;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Events;

/// <summary>
/// The webhooks of the actor's company (port of the pages of generation 2): create, change, renew the secret, send a test, delete, and the
/// last deliveries. The secret is made here, stored protected and handed out only by <see cref="SaveAsync"/> for a new webhook and by
/// <see cref="RenewSecretAsync"/>. The address is checked for its scheme only (<c>http</c>, <c>https</c>): neighbour apps live in the own
/// network; the sender's 10 seconds and no redirects limit the harm. Needs <see cref="KernelRights.WebhooksManage"/> and a company.
/// </summary>
public sealed class WebhookService
{
    /// <summary>The message of a test event.</summary>
    public const string TestMessage = "This is a test from MatBiz.";

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly ISecretProtector _secrets;
    private readonly IEventCatalog _catalog;
    private readonly EventParties _parties;
    private readonly IServiceProvider _services;

    // the context is internal, so the constructor is too: the kernel registers a factory
    internal WebhookService(IBizHost host, KernelDbContext db, ISecretProtector secrets, IEventCatalog catalog, EventParties parties, IServiceProvider services)
    {
        _host = host;
        _db = db;
        _secrets = secrets;
        _catalog = catalog;
        _parties = parties;
        _services = services;
    }

    /// <summary>The webhooks of the company, by name.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<WebhookDto>> ListAsync(CancellationToken ct = default)
    {
        Require();
        var hooks = await _db.Set<WebhookSubscription>().AsNoTracking().OrderBy(w => w.Name).ThenBy(w => w.Id).ToListAsync(ct);
        return [.. hooks.Select(ToDto)];
    }

    /// <summary>One webhook of the company; null when there is none with this id.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<WebhookDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        Require();
        var hook = await _db.Set<WebhookSubscription>().AsNoTracking().FirstOrDefaultAsync(w => w.AppId == id, ct);
        return hook is null ? null : ToDto(hook);
    }

    /// <summary>Creates (<see cref="WebhookInput.Id"/> null, with a new secret) or changes a webhook.</summary>
    /// <returns>The webhook, and its secret when it was created.</returns>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>; at a field: <c>required</c>, <c>too_long</c>, <c>invalid</c>
    /// (an address that is not absolute <c>http</c>/<c>https</c>, an unknown type of event).
    /// </exception>
    public async Task<WebhookSavedDto> SaveAsync(WebhookInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        Require();
        var name = input.Name?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            throw new BizException("required", "events.Error.NameRequired") { Field = nameof(WebhookInput.Name) };
        }

        if (name.Length > WebhookSubscription.NameLength)
        {
            throw new BizException("too_long", "events.Error.NameTooLong", WebhookSubscription.NameLength) { Field = nameof(WebhookInput.Name) };
        }

        var url = input.Url?.Trim();
        if (string.IsNullOrEmpty(url))
        {
            throw new BizException("required", "events.Error.UrlRequired") { Field = nameof(WebhookInput.Url) };
        }

        if (url.Length > WebhookSubscription.UrlLength
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || string.IsNullOrEmpty(uri.Host))
        {
            throw new BizException("invalid", "events.Error.UrlInvalid") { Field = nameof(WebhookInput.Url) };
        }

        var known = _catalog.Events.Select(e => e.Type).ToHashSet(StringComparer.Ordinal);
        var types = (input.EventTypes ?? []).Select(t => t?.Trim() ?? string.Empty).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (types.FirstOrDefault(t => !known.Contains(t)) is { } unknown)
        {
            throw new BizException("invalid", "events.Error.EventUnknown", unknown) { Field = nameof(WebhookInput.EventTypes) };
        }

        string? secret = null;
        WebhookSubscription hook;
        if (input.Id is { } id)
        {
            hook = await _db.Set<WebhookSubscription>().FirstOrDefaultAsync(w => w.AppId == id, ct) ?? throw NotFound();
            _db.ExpectRevision(hook, input.Revision);
        }
        else
        {
            secret = WebhookSignature.NewSecret();
            hook = new WebhookSubscription { SecretProtected = _secrets.Protect(secret) };
            _db.Add(hook);
        }

        hook.Name = name;
        hook.Url = url;
        hook.EventTypes = types;
        if (input.IsActive && !hook.IsActive)
        {
            hook.FailedInRow = 0;
        }

        hook.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
        return new WebhookSavedDto(ToDto(hook), secret);
    }

    /// <summary>A new secret for the webhook; the old one stops working at once.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<WebhookSecretDto> RenewSecretAsync(Guid id, CancellationToken ct = default)
    {
        Require();
        var hook = await _db.Set<WebhookSubscription>().FirstOrDefaultAsync(w => w.AppId == id, ct) ?? throw NotFound();
        var secret = WebhookSignature.NewSecret();
        hook.SecretProtected = _secrets.Protect(secret);
        await _db.SaveChangesAsync(ct);
        return new WebhookSecretDto(ToDto(hook), secret);
    }

    /// <summary>
    /// Queues the event <see cref="WebhookEvents.Test"/> for this webhook only (no handler, no other webhook): the sender delivers it within
    /// seconds, <see cref="DeliveriesAsync"/> shows the answer.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<WebhookDeliveryDto> SendTestAsync(Guid id, CancellationToken ct = default)
    {
        Require();
        var actor = _host.Actor;
        var hook = await _db.Set<WebhookSubscription>().AsNoTracking().FirstOrDefaultAsync(w => w.AppId == id, ct) ?? throw NotFound();
        var (company, person) = await _parties.ResolveAsync(_db, _services, actor.CompanyId, actor.PersonId, ct);
        var data = JsonSerializer.SerializeToElement(new WebhookTestEvent(TestMessage, hook.Name), BizJson.Options);
        var envelope = new EventEnvelope(
            Guid.CreateVersion7(),
            WebhookEvents.Test,
            WebhookEvents.Version,
            _host.Clock.GetUtcNow().UtcDateTime,
            company,
            person,
            KernelManifest.ModuleId,
            actor.CorrelationId is { Length: > 0 } correlation ? correlation : null,
            data);
        var delivery = new WebhookDelivery { SubscriptionId = hook.Id, EventId = envelope.Id, EventType = envelope.Type, Payload = envelope.ToJson() };
        _db.Add(delivery);
        await _db.SaveChangesAsync(ct);
        return ToDto(delivery);
    }

    /// <summary>Deletes the webhook (softly); its pending deliveries end as failed.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        Require();
        var hook = await _db.Set<WebhookSubscription>().FirstOrDefaultAsync(w => w.AppId == id, ct) ?? throw NotFound();
        _db.ExpectRevision(hook, revision);
        _db.Remove(hook);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The deliveries of the webhook, newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<PageResult<WebhookDeliveryDto>> DeliveriesAsync(Guid id, PageQuery? query = null, CancellationToken ct = default)
    {
        Require();
        var page = (query ?? new PageQuery()).Normalized();
        var hookId = await _db.Set<WebhookSubscription>().AsNoTracking().Where(w => w.AppId == id).Select(w => (long?)w.Id).FirstOrDefaultAsync(ct)
                     ?? throw NotFound();
        var rows = _db.Set<WebhookDelivery>().AsNoTracking().Where(d => d.SubscriptionId == hookId);
        var total = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(d => d.Id).Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        return new PageResult<WebhookDeliveryDto>([.. items.Select(ToDto)], total, total, page.Page, page.PageSize);
    }

    private void Require()
    {
        var actor = _host.Actor;
        if (actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        if (!actor.Has(KernelRights.WebhooksManage))
        {
            throw new BizException("forbidden", "events.Error.Forbidden");
        }
    }

    private static BizException NotFound() => new("not_found", "events.Error.WebhookNotFound");

    private static DateTimeOffset? Utc(DateTime? value) => value is { } v ? new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Utc)) : null;

    private static WebhookDto ToDto(WebhookSubscription hook) => new(
        hook.AppId,
        hook.Name,
        hook.Url,
        [.. hook.EventTypes],
        hook.IsActive,
        Utc(hook.LastDeliveryDate),
        hook.LastStatusCode,
        hook.FailedInRow,
        hook.Revision);

    internal static WebhookDeliveryDto ToDto(WebhookDelivery delivery) => new(
        delivery.EventId,
        delivery.EventType,
        delivery.State,
        delivery.Attempts,
        Utc(delivery.NextAttemptDate),
        Utc(delivery.DeliveredDate),
        delivery.LastStatusCode,
        delivery.LastError,
        Utc(delivery.CreateDate)!.Value);
}
