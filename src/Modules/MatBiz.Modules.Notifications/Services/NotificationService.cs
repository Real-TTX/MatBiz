using MatBiz.Modules.Notifications.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Notifications.Services;

/// <summary>A kind of event somebody can subscribe to, by module.</summary>
public sealed record SubscribableEvent(string Type, string Description, string ModuleId, string ModuleName, bool Subscribed);

/// <summary>
/// The notifications and subscriptions of the signed-in person in the active tenant (an API key has no person: it gets nothing). Whoever reads
/// sees only their own.
/// </summary>
public sealed class NotificationService(NotificationsDbContext db, IPlatformContext platform, IEventCatalog catalog, IPermissionDirectory rights, TimeProvider clock)
{
    public long? Me => platform.UserId;

    public IQueryable<Notification> Mine() => db.Notification.AsNoTracking().Where(n => n.UserId == Me);

    public Task<int> UnreadCountAsync(CancellationToken ct = default) => db.Notification.CountAsync(n => n.UserId == Me && n.ReadDate == null, ct);

    /// <summary>Marks one notification read and returns where it points to (or null when it is not one of mine).</summary>
    public async Task<Notification?> ReadAsync(long id, CancellationToken ct = default)
    {
        var notification = await db.Notification.FirstOrDefaultAsync(n => n.Id == id && n.UserId == Me, ct);
        if (notification is not null && notification.ReadDate is null)
        {
            notification.ReadDate = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }

        return notification;
    }

    public async Task<int> ReadAllAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return await db.Notification.Where(n => n.UserId == Me && n.ReadDate == null).ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadDate, now), ct);
    }

    /// <summary>The kinds of event the person may subscribe to (those of the modules they may read; never the notifications themselves), by module.</summary>
    public async Task<List<SubscribableEvent>> SubscribableAsync(CancellationToken ct = default)
    {
        if (Me is not { } me)
        {
            return [];
        }

        var mine = await db.NotificationSubscription.AsNoTracking().Where(s => s.UserId == me).Select(s => s.EventType).ToListAsync(ct);
        var result = new List<SubscribableEvent>();
        foreach (var group in catalog.Events.Where(e => e.ModuleId != NotificationsModule.ModuleId).GroupBy(e => e.ModuleId))
        {
            if (!await rights.MaySeeEventsOfAsync(me, group.Key, ct))
            {
                continue;
            }

            result.AddRange(group.Select(e => new SubscribableEvent(e.Type, e.Description, e.ModuleId, catalog.ModuleName(e.ModuleId), mine.Contains(e.Type))));
        }

        return [.. result.DistinctBy(e => e.Type).OrderBy(e => e.ModuleId, StringComparer.Ordinal).ThenBy(e => e.Type, StringComparer.Ordinal)];
    }

    /// <summary>Sets the subscriptions of the person to exactly <paramref name="types"/> (unknown or forbidden kinds are left out).</summary>
    public async Task<IReadOnlyList<string>> SetSubscriptionsAsync(IEnumerable<string> types, CancellationToken ct = default)
    {
        if (Me is not { } me)
        {
            return [];
        }

        var allowed = (await SubscribableAsync(ct)).Select(e => e.Type).ToHashSet(StringComparer.Ordinal);
        var wanted = types.Where(allowed.Contains).ToHashSet(StringComparer.Ordinal);
        var current = await db.NotificationSubscription.Where(s => s.UserId == me).ToListAsync(ct);
        db.NotificationSubscription.RemoveRange(current.Where(s => !wanted.Contains(s.EventType)));
        foreach (var type in wanted.Where(t => current.All(s => s.EventType != t)))
        {
            db.NotificationSubscription.Add(new NotificationSubscription { UserId = me, EventType = type });
        }

        await db.SaveChangesAsync(ct);
        return [.. wanted.Order(StringComparer.Ordinal)];
    }
}

/// <summary>The count of unread notifications at the menu entry.</summary>
public sealed class UnreadBadge(NotificationService notifications) : IMenuBadge
{
    public string Href => NotificationsModule.Href;

    public async Task<NavBadge?> GetAsync(CancellationToken ct)
        => notifications.Me is null ? null : await notifications.UnreadCountAsync(ct) is var count and > 0 ? NavBadge.Count(count, label: "ungelesen") : null;
}

/// <summary>The tile of the dashboard: the unread notifications of the person.</summary>
public sealed class UnreadTile(NotificationService notifications) : IDashboardTile
{
    public string? Permission => NotificationsModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        if (notifications.Me is null)
        {
            return null;
        }

        var unread = await notifications.UnreadCountAsync(ct);
        return new DashboardTileValue("Ungelesene Benachrichtigungen", Fmt.Integer(unread), unread == 0 ? "alles gelesen" : "seit dem letzten Blick", "bell",
            NotificationsModule.Href, unread > 0 ? "accent" : null, Order: 3);
    }
}

/// <summary>The words of an event for a person: "Ein Kunde wurde angelegt." becomes the title, the name of the record the text.</summary>
public static class Wording
{
    public static string Title(EventDefinition? definition, string type) => definition?.Description.TrimEnd('.') ?? type;
}
