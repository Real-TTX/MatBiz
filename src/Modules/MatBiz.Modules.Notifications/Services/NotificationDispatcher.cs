using System.Text.Json;
using MatBiz.Modules.Notifications.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Events;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Notifications.Services;

/// <summary>
/// Turns every event into notifications: for each person who subscribed to its type, and for the person a task was given to
/// (<c>tasks.task.created</c> / <c>tasks.task.updated</c> with an <c>assigneeUserId</c>, version 1). Nobody is told about what they did themselves,
/// nobody about a module they may not read, and an event delivered twice tells nobody twice.
/// </summary>
public sealed class NotificationDispatcher(NotificationsDbContext db, IEventCatalog catalog, IRecordLinks links, IPermissionDirectory rights, ISettings settings, TimeProvider clock)
    : IEventHandler
{
    private const string TaskCreated = "tasks.task.created";
    private const string TaskUpdated = "tasks.task.updated";

    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.TenantId is null || envelope.Source == NotificationsModule.ModuleId)
        {
            return;
        }

        var definition = catalog.Events.FirstOrDefault(e => e.Type == envelope.Type && e.Version == envelope.Version)
            ?? catalog.Events.FirstOrDefault(e => e.Type == envelope.Type);
        var moduleId = definition?.ModuleId ?? envelope.Source;
        var data = envelope.Data.ValueKind == JsonValueKind.Object ? envelope.Data : default;
        var recordType = RecordTypeOf(envelope.Type);
        long? recordId = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("id", out var id) && id.TryGetInt64(out var value) ? value : null;
        var label = Text(data, "name") ?? Text(data, "title") ?? Text(data, "number");
        var page = links.Find(recordType);
        var href = page is not null && recordId is { } rid && !envelope.Type.EndsWith(".deleted", StringComparison.Ordinal) ? page.Href(rid) : null;

        var recipients = new Dictionary<long, (string Reason, string Title)>();
        foreach (var userId in await db.NotificationSubscription.Where(s => s.EventType == envelope.Type).Select(s => s.UserId).Distinct().ToListAsync(ct))
        {
            recipients[userId] = ("subscription", Wording.Title(definition, envelope.Type));
        }

        if (envelope.Version == 1 && envelope.Type is TaskCreated or TaskUpdated
            && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("assigneeUserId", out var a) && a.TryGetInt64(out var assignee)
            && !await AlreadyToldAsync(assignee, recordId, ct))
        {
            recipients[assignee] = ("assigned", "Dir wurde eine Aufgabe zugewiesen");
        }

        foreach (var (userId, (reason, title)) in recipients)
        {
            if (userId == envelope.UserId
                || !await rights.HasAsync(userId, NotificationsModule.Permissions.Read, ct)
                || !await rights.MaySeeEventsOfAsync(userId, moduleId, ct)
                || await db.Notification.AnyAsync(n => n.UserId == userId && n.EventId == envelope.Id, ct))
            {
                continue;
            }

            db.Notification.Add(new Notification
            {
                UserId = userId,
                Title = Cut(title, 200),
                Body = label is null ? null : Cut((page?.Label is { } kind ? kind + ": " : "") + label, 500),
                Href = href,
                Icon = page?.Icon ?? "bell",
                Reason = reason,
                EventType = envelope.Type,
                EventId = envelope.Id,
                RecordType = recordType,
                RecordId = recordId,
            });
        }

        await db.SaveChangesAsync(ct);
        await CleanUpAsync(recipients.Keys, ct);
    }

    /// <summary>A task changed later tells its assignee only once (when it was given to them), not at every change.</summary>
    private Task<bool> AlreadyToldAsync(long userId, long? taskId, CancellationToken ct)
        => db.Notification.AnyAsync(n => n.UserId == userId && n.Reason == "assigned" && n.RecordType == "tasks.task" && n.RecordId == taskId, ct);

    /// <summary>Read notifications older than the setting go (for the people just told, so the work stays small).</summary>
    private async Task CleanUpAsync(IEnumerable<long> users, CancellationToken ct)
    {
        var ids = users.ToList();
        if (ids.Count == 0)
        {
            return;
        }

        var keep = settings.GetInt(NotificationsModule.ModuleId, NotificationsModule.Settings.KeepDays, 30);
        var before = clock.GetUtcNow().UtcDateTime.AddDays(-Math.Clamp(keep, 1, 365));
        await db.Notification.Where(n => ids.Contains(n.UserId) && n.ReadDate != null && n.ReadDate < before).ExecuteDeleteAsync(ct);
    }

    private static string? RecordTypeOf(string eventType)
    {
        var last = eventType.LastIndexOf('.');
        return last > 0 ? eventType[..last] : null;
    }

    private static string? Text(JsonElement data, string name)
        => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];
}
