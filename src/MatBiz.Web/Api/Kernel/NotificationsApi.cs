using MatBiz.Contracts.Notifications;
using MatBiz.Kernel.Notifications;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The notifications in the client API (K-17), relative to the group <c>/api/apps/v1</c> that K-16 mounts: always those of the person who
/// calls. A key of another program belongs to no person: it gets <c>422 no_person</c> (the subscriptions: an empty list).
/// </summary>
public static class NotificationsApi
{
    /// <summary>
    /// Maps <c>GET notifications?unread=</c>, <c>POST notifications/{id}/read</c>, <c>POST notifications/read-all</c> and
    /// <c>GET</c>/<c>PUT notifications/subscriptions</c>.
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/notifications", (bool? unread, int? page, int? pageSize, INotifications notifications, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await notifications.ListAsync(new NotificationQuery(unread is true, page ?? 1, pageSize ?? 50), ct))));

        api.MapPost("/notifications/{id:guid}/read", (Guid id, INotifications notifications, CancellationToken ct) => CompanyApi.Run(async () =>
            await notifications.ReadAsync(id, ct) is { } read ? Results.Ok(read) : Results.NotFound()));

        api.MapPost("/notifications/read-all", (INotifications notifications, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(new ReadAllAnswer(await notifications.ReadAllAsync(ct)))));

        api.MapGet("/notifications/subscriptions", (INotifications notifications, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await notifications.SubscribableAsync(ct))));

        api.MapPut("/notifications/subscriptions", (SubscriptionsInput input, INotifications notifications, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(new SubscriptionsAnswer(await notifications.SetSubscriptionsAsync([.. input.Types ?? []], ct)))));

        return api;
    }

    /// <summary>The answer of <c>POST notifications/read-all</c>.</summary>
    /// <param name="Read">How many were marked read.</param>
    public sealed record ReadAllAnswer(int Read);

    /// <summary>The answer of <c>PUT notifications/subscriptions</c>: the types that hold now.</summary>
    /// <param name="Types">The subscribed types.</param>
    public sealed record SubscriptionsAnswer(IReadOnlyList<string> Types);
}
