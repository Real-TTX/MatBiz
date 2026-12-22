using MatBiz.Contracts.Events;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Events;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The events and webhooks in the client API (K-07), relative to the group <c>/api/apps/v1</c> that K-16 mounts with its key check: the same
/// services as the pages. The secret of a webhook is in an answer only right after <c>POST webhooks</c> and <c>POST webhooks/{id}/secret</c>.
/// </summary>
public static class EventsApi
{
    /// <summary>
    /// Maps <c>GET events</c> (the catalogue of the company with its counters), <c>GET/POST webhooks</c>, <c>GET/PUT/DELETE webhooks/{id}</c>,
    /// <c>POST webhooks/{id}/secret</c>, <c>POST webhooks/{id}/test</c> and <c>GET webhooks/{id}/deliveries</c>.
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/events", (IEventCatalog catalog, EventLogService log, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            var summary = await log.SummaryAsync(ct);
            return Results.Ok(new EventsAnswer(summary, catalog.Describe()));
        }));

        api.MapGet("/webhooks", (WebhookService webhooks, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await webhooks.ListAsync(ct))));

        api.MapPost("/webhooks", (WebhookInput input, WebhookService webhooks, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            var saved = await webhooks.SaveAsync(input with { Id = null, Revision = null }, ct);
            return Results.Created($"webhooks/{saved.Webhook.Id}", new WebhookSecretDto(saved.Webhook, saved.Secret!));
        }));

        api.MapGet("/webhooks/{id:guid}", (Guid id, WebhookService webhooks, CancellationToken ct) => CompanyApi.Run(async () =>
            await webhooks.GetAsync(id, ct) is { } hook ? Results.Ok(hook) : Results.NotFound()));

        api.MapPut("/webhooks/{id:guid}", (Guid id, WebhookInput input, long? revision, WebhookService webhooks, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok((await webhooks.SaveAsync(input with { Id = id, Revision = revision ?? input.Revision }, ct)).Webhook)));

        api.MapDelete("/webhooks/{id:guid}", (Guid id, long? revision, WebhookService webhooks, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await webhooks.DeleteAsync(id, revision, ct);
            return Results.NoContent();
        }));

        api.MapPost("/webhooks/{id:guid}/secret", (Guid id, WebhookService webhooks, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await webhooks.RenewSecretAsync(id, ct))));

        api.MapPost("/webhooks/{id:guid}/test", (Guid id, WebhookService webhooks, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Accepted(value: await webhooks.SendTestAsync(id, ct))));

        api.MapGet("/webhooks/{id:guid}/deliveries", (Guid id, int? page, int? pageSize, WebhookService webhooks, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await webhooks.DeliveriesAsync(id, new PageQuery(page ?? 1, pageSize ?? PageQuery.DefaultPageSize), ct))));

        return api;
    }

    /// <summary>The answer of <c>GET events</c>: the counters and the catalogue of the modules that are on.</summary>
    /// <param name="Summary">What waits, what was given up, which deliveries failed.</param>
    /// <param name="Events">The events with their fields.</param>
    public sealed record EventsAnswer(EventSummaryDto Summary, IReadOnlyList<EventContractDto> Events);
}
