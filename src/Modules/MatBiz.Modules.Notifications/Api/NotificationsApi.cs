using MatBiz.Modules.Notifications.Data;
using MatBiz.Modules.Notifications.Services;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Notifications.Api;

/// <summary>A notification as the API shows it (version 1 of the contract: fields may be added, never renamed or removed).</summary>
public sealed record NotificationDto(long Id, string Title, string? Body, string? Href, string Reason, string EventType, string? RecordType, long? RecordId, bool IsRead, DateTime CreateDate)
{
    public static NotificationDto Of(Notification n) => new(n.Id, n.Title, n.Body, n.Href, n.Reason, n.EventType, n.RecordType, n.RecordId, n.ReadDate is not null,
        DateTime.SpecifyKind(n.CreateDate, DateTimeKind.Utc));
}

public sealed record NotificationPage(IReadOnlyList<NotificationDto> Items, int Unread);

public sealed record SubscriptionsInput(IReadOnlyList<string> EventTypes);

/// <summary>
/// The REST API of the notifications (below <c>/api/v1/notifications</c>): always those of the signed-in person. An API key belongs to no person;
/// it gets 400.
/// </summary>
public static class NotificationsApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/notifications", ListAsync)
            .RequirePermission(NotificationsModule.Permissions.Read)
            .WithName("notifications.notifications.list")
            .WithSummary("Die eigenen Benachrichtigungen, neueste zuerst (unread=true nur ungelesene).");

        api.MapPost("/notifications/{id:long}/read", ReadAsync)
            .RequirePermission(NotificationsModule.Permissions.Read)
            .WithName("notifications.notifications.read")
            .WithSummary("Eine Benachrichtigung als gelesen markieren.");

        api.MapPost("/notifications/read-all", ReadAllAsync)
            .RequirePermission(NotificationsModule.Permissions.Read)
            .WithName("notifications.notifications.readAll")
            .WithSummary("Alle eigenen Benachrichtigungen als gelesen markieren.");

        api.MapGet("/subscriptions", SubscriptionsAsync)
            .RequirePermission(NotificationsModule.Permissions.Read)
            .WithName("notifications.subscriptions.list")
            .WithSummary("Die Ereignisse, die man abonnieren kann, und welche abonniert sind.");

        api.MapPut("/subscriptions", SetSubscriptionsAsync)
            .RequirePermission(NotificationsModule.Permissions.Read)
            .WithName("notifications.subscriptions.set")
            .WithSummary("Die eigenen Abonnements festlegen (die Liste ersetzt die bisherige).");
    }

    private static async Task<Results<Ok<NotificationPage>, ProblemHttpResult>> ListAsync(NotificationService notifications, bool? unread, CancellationToken ct)
    {
        if (notifications.Me is null)
        {
            return NoPerson();
        }

        var query = notifications.Mine();
        if (unread is true)
        {
            query = query.Where(n => n.ReadDate == null);
        }

        var items = await query.OrderByDescending(n => n.CreateDate).ThenByDescending(n => n.Id).Take(100).ToListAsync(ct);
        return TypedResults.Ok(new NotificationPage([.. items.Select(NotificationDto.Of)], await notifications.UnreadCountAsync(ct)));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ReadAsync(long id, NotificationService notifications, CancellationToken ct)
    {
        if (notifications.Me is null)
        {
            return NoPerson();
        }

        return await notifications.ReadAsync(id, ct) is null
            ? TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Die Benachrichtigung wurde nicht gefunden.")
            : TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ReadAllAsync(NotificationService notifications, CancellationToken ct)
    {
        if (notifications.Me is null)
        {
            return NoPerson();
        }

        await notifications.ReadAllAsync(ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<List<SubscribableEvent>>, ProblemHttpResult>> SubscriptionsAsync(NotificationService notifications, CancellationToken ct)
        => notifications.Me is null ? NoPerson() : TypedResults.Ok(await notifications.SubscribableAsync(ct));

    private static async Task<Results<Ok<IReadOnlyList<string>>, ProblemHttpResult>> SetSubscriptionsAsync(SubscriptionsInput input, NotificationService notifications, CancellationToken ct)
        => notifications.Me is null ? NoPerson() : TypedResults.Ok(await notifications.SetSubscriptionsAsync(input.EventTypes ?? [], ct));

    private static ProblemHttpResult NoPerson()
        => TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Benachrichtigungen gehören einer Person; ein API-Schlüssel hat keine.");
}
