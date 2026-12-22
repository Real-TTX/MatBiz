using System.Text.Json;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Notifications;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Notifications;

/// <summary>
/// Turns every event into notifications (port of generation 2, a handler of the kernel for <c>*</c>): for each person of the company who
/// subscribed to its type, and for the person a point of "Zu erledigen" was given to (<c>kernel.todo.created</c> and <c>kernel.todo.changed</c>
/// with an <c>assigneePersonId</c>; once per point and person). Nobody is told about what they did themselves, nobody about a module they may
/// not read, nobody about an event of a module that is off in the company, and an event delivered twice tells nobody twice. The title is the
/// event's description in the catalogue (a text key, read in each person's language), the second line the <c>name</c>, <c>title</c> or
/// <c>number</c> of the payload. A subscriber is told about a task (<c>kernel.todo</c>)
/// only when it sees that task. Afterwards the read notifications of the persons told that are older than <see cref="NotificationOptions.KeepDays"/> go.
/// </summary>
internal sealed class NotificationDispatcher(
    IBizHost host,
    KernelDbContext db,
    IEventCatalog catalog,
    IModules modules,
    IAccounts accounts,
    IPeopleReader people,
    IRightsResolver rights,
    Todos.TodoService todos,
    NotificationOptions options) : IEventHandler
{
    /// <summary>The title of a notification about a point given to the person.</summary>
    public const string AssignedTitleKey = "notifications.Assigned";

    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var actor = host.Actor;
        if (actor.CompanyId is not { } company)
        {
            return;
        }

        // the catalogue of the company has the events of the kernel and of the modules that are on: an event it lacks tells nobody
        var definition = catalog.Events.FirstOrDefault(e => e.Type == envelope.Type && e.Version == envelope.Version)
            ?? catalog.Events.FirstOrDefault(e => e.Type == envelope.Type);
        if (definition is null)
        {
            return;
        }

        var data = envelope.Data.ValueKind == JsonValueKind.Object ? envelope.Data : default;
        var recordType = RecordTypeOf(envelope.Type);
        var recordId = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
            && id.TryGetGuid(out var guid) ? guid : (Guid?)null;
        var kind = recordType is null ? null : modules.AllContributions<RecordTypeDefinition>().FirstOrDefault(t => t.Type == recordType);
        var label = Text(data, "name") ?? Text(data, "title") ?? Text(data, "number");

        var recipients = new Dictionary<long, (string Reason, string TitleKey)>();
        foreach (var account in await db.Set<NotificationSubscription>().AsNoTracking().Where(s => s.EventType == envelope.Type).Select(s => s.AccountId).Distinct().ToListAsync(ct))
        {
            recipients[account] = (NotificationReasons.Subscription, definition.DescriptionKey);
        }

        if (envelope.Type is TodoEvents.Created or TodoEvents.Changed
            && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("assigneePersonId", out var a) && a.ValueKind == JsonValueKind.Number
            && a.TryGetInt64(out var assignee) && !await AlreadyToldAsync(assignee, recordId, ct))
        {
            recipients[assignee] = (NotificationReasons.Assigned, AssignedTitleKey);
        }

        if (actor.PersonId is { } self)
        {
            recipients.Remove(self);
        }

        if (recipients.Count == 0)
        {
            return;
        }

        var ids = recipients.Keys.ToList();
        var told = await db.Set<Notification>().AsNoTracking().Where(n => n.EventId == envelope.Id && ids.Contains(n.AccountId)).Select(n => n.AccountId).ToListAsync(ct);
        var persons = (await accounts.FindAsync(ids, ct)).Where(p => p.IsActive).ToDictionary(p => p.Id);
        var members = (await people.FindAsync(ids, ct)).Select(p => p.PersonId).ToHashSet();
        var catalogue = modules.RightsOf(company);
        var added = new List<long>();
        foreach (var (account, (reason, titleKey)) in recipients)
        {
            if (told.Contains(account) || !persons.TryGetValue(account, out var person) || (!person.IsAdmin && !members.Contains(account)))
            {
                continue;
            }

            if (reason == NotificationReasons.Subscription)
            {
                var granted = await rights.ResolveAsync(account, company, person.IsAdmin, ct);
                if (!NotificationRules.MayRead(definition.ModuleId, granted, person.IsAdmin, catalogue)
                    || (kind?.Right is { } right && !person.IsAdmin && !granted.Contains(right))
                    || (recordType == Todos.TodoService.RecordType && recordId is { } todo && !await todos.SeesAsync(todo, account, granted, person.IsAdmin, ct)))
                {
                    continue;
                }
            }

            db.Add(new Notification
            {
                AccountId = account,
                EventId = envelope.Id,
                EventType = Cut(envelope.Type, Notification.EventTypeLength),
                Module = definition.ModuleId,
                Reason = reason,
                TitleKey = titleKey,
                Body = label is null ? null : Cut(label, Notification.BodyLength),
                RecordType = recordId is null ? null : recordType,
                RecordId = recordId,
                Icon = kind?.Icon ?? "bell",
            });
            added.Add(account);
        }

        if (added.Count == 0)
        {
            return;
        }

        await db.SaveChangesAsync(ct);
        await CleanUpAsync(added, ct);
    }

    /// <summary>Removes the read notifications of <paramref name="accounts"/> older than <see cref="NotificationOptions.KeepDays"/> (for the persons just told, so the work stays small).</summary>
    internal async Task<int> CleanUpAsync(IReadOnlyCollection<long> accounts, CancellationToken ct)
    {
        var before = host.Clock.GetUtcNow().UtcDateTime.AddDays(-options.KeepDaysClamped);
        return await db.Set<Notification>().Where(n => accounts.Contains(n.AccountId) && n.ReadAt != null && n.ReadAt < before).ExecuteDeleteAsync(ct);
    }

    /// <summary>A point changed later tells the person it was given to only once (when it was given to them), not at every change.</summary>
    private Task<bool> AlreadyToldAsync(long account, Guid? todo, CancellationToken ct) =>
        db.Set<Notification>().AnyAsync(n => n.AccountId == account && n.Reason == NotificationReasons.Assigned && n.RecordId == todo, ct);

    /// <summary>The type of record of an event: its type without the last part (<c>contacts.contact</c> of <c>contacts.contact.created</c>).</summary>
    internal static string? RecordTypeOf(string eventType)
    {
        var last = eventType.LastIndexOf('.');
        return last > 0 ? eventType[..last] : null;
    }

    private static string? Text(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.GetString())
            ? p.GetString()
            : null;

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];
}
