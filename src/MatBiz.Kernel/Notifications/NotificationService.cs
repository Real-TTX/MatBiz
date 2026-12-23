using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Notifications;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Notifications;

/// <summary>
/// The notifications and subscriptions of the one who acts (<c>IBizHost.Actor</c>) in its company (K-17, port of generation 2): every person
/// sees only their own. A caller without a person (the system, a key of another program) has none: the lists are empty and a change is
/// <c>no_person</c>.
/// </summary>
public interface INotifications
{
    /// <summary>A page of the person's notifications: unread first, then newest first.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>no_person</c>.</exception>
    Task<PageResult<NotificationDto>> ListAsync(NotificationQuery query, CancellationToken ct = default);

    /// <summary>How many of the person's notifications are unread (0 without a person or company).</summary>
    Task<int> UnreadCountAsync(CancellationToken ct = default);

    /// <summary>Marks one of the person's notifications read and returns it; null when it is not one of theirs.</summary>
    Task<NotificationDto?> ReadAsync(Guid id, CancellationToken ct = default);

    /// <summary>Marks every unread notification of the person read; returns how many.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>no_person</c>.</exception>
    Task<int> ReadAllAsync(CancellationToken ct = default);

    /// <summary>The kinds of event the person may subscribe to: of the kernel and of the modules that are on and that the person may read, by module.</summary>
    Task<IReadOnlyList<SubscribableEventDto>> SubscribableAsync(CancellationToken ct = default);

    /// <summary>Sets the person's subscriptions to exactly <paramref name="types"/> (unknown or forbidden kinds are left out); returns what holds now.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>no_person</c>.</exception>
    Task<IReadOnlyList<string>> SetSubscriptionsAsync(IReadOnlyCollection<string> types, CancellationToken ct = default);
}

/// <summary>The rules both the service and the dispatcher keep.</summary>
internal static class NotificationRules
{
    /// <summary>
    /// Whether a person may read <paramref name="module"/>: an administrator always; else when the module declares no right in the company or the
    /// person has one of its rights (the kernel: one of <c>kernel.*</c>).
    /// </summary>
    public static bool MayRead(string module, IReadOnlySet<string> rights, bool isAdmin, IReadOnlyList<RightDefinition> catalog)
    {
        if (isAdmin)
        {
            return true;
        }

        var declared = catalog.Where(r => r.ModuleId == module).ToList();
        return declared.Count == 0 || declared.Any(r => rights.Contains(r.Key));
    }

    /// <summary>Whether a person may be told of <paramref name="definition"/>: they may read its module, and have the right its content needs (<see cref="EventDefinition.Right"/>).</summary>
    public static bool MayRead(EventDefinition definition, IReadOnlySet<string> rights, bool isAdmin, IReadOnlyList<RightDefinition> catalog) =>
        MayRead(definition.ModuleId, rights, isAdmin, catalog) && (isAdmin || definition.Right is not { } right || rights.Contains(right));

    /// <summary>The title of a notification in <paramref name="language"/>: its text without a closing full stop.</summary>
    public static string Title(string language, string key) => Text.In(language, key).TrimEnd('.');
}

/// <summary><see cref="INotifications"/> on <c>kernel.Notification</c> and <c>kernel.NotificationSubscription</c>.</summary>
internal sealed class NotificationService(IBizHost host, KernelDbContext db, IEventCatalog catalog, IModules modules) : INotifications
{
    public async Task<PageResult<NotificationDto>> ListAsync(NotificationQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var me = RequirePerson();
        var page = new PageQuery(query.Page, query.PageSize).Normalized();
        var mine = db.Set<Notification>().AsNoTracking().Where(n => n.AccountId == me);
        var total = await mine.CountAsync(ct);
        var rows = query.UnreadOnly ? mine.Where(n => n.ReadAt == null) : mine;
        var matching = query.UnreadOnly ? await rows.CountAsync(ct) : total;
        var items = await rows
            .OrderBy(n => n.ReadAt != null).ThenByDescending(n => n.CreateDate).ThenByDescending(n => n.Id)
            .Skip(page.Skip).Take(page.PageSize)
            .ToListAsync(ct);
        return new PageResult<NotificationDto>([.. items.Select(ToDto)], total, matching, page.Page, page.PageSize);
    }

    public async Task<int> UnreadCountAsync(CancellationToken ct = default)
    {
        var actor = host.Actor;
        if (actor.PersonId is not { } me || actor.CompanyId is null)
        {
            return 0;
        }

        return await db.Set<Notification>().CountAsync(n => n.AccountId == me && n.ReadAt == null, ct);
    }

    public async Task<NotificationDto?> ReadAsync(Guid id, CancellationToken ct = default)
    {
        var actor = host.Actor;
        if (actor.PersonId is not { } me || actor.CompanyId is null)
        {
            return null;
        }

        var notification = await db.Set<Notification>().FirstOrDefaultAsync(n => n.AppId == id && n.AccountId == me, ct);
        if (notification is not null && notification.ReadAt is null)
        {
            notification.ReadAt = host.Clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }

        return notification is null ? null : ToDto(notification);
    }

    public async Task<int> ReadAllAsync(CancellationToken ct = default)
    {
        var me = RequirePerson();
        var now = host.Clock.GetUtcNow().UtcDateTime;
        var unread = await db.Set<Notification>().Where(n => n.AccountId == me && n.ReadAt == null).ToListAsync(ct);
        foreach (var notification in unread)
        {
            notification.ReadAt = now;
        }

        await db.SaveChangesAsync(ct);
        return unread.Count;
    }

    public async Task<IReadOnlyList<SubscribableEventDto>> SubscribableAsync(CancellationToken ct = default)
    {
        var actor = host.Actor;
        if (actor.PersonId is not { } me || actor.CompanyId is not { } company)
        {
            return [];
        }

        var mine = await db.Set<NotificationSubscription>().AsNoTracking().Where(s => s.AccountId == me).Select(s => s.EventType).ToListAsync(ct);
        var rights = modules.RightsOf(company);
        var language = actor.Language;
        return [.. catalog.Events
            .Where(e => NotificationRules.MayRead(e, actor.Rights, actor.IsAdmin, rights))
            .GroupBy(e => e.Type, StringComparer.Ordinal)
            .Select(g => g.MaxBy(e => e.Version)!)
            .OrderBy(e => e.ModuleId == KernelManifest.ModuleId)
            .ThenBy(e => e.ModuleId, StringComparer.Ordinal)
            .ThenBy(e => e.Type, StringComparer.Ordinal)
            .Select(e => new SubscribableEventDto(
                e.Type,
                Text.In(language, e.DescriptionKey),
                e.ModuleId,
                Text.In(language, e.ModuleId + ".Module.Name"),
                mine.Contains(e.Type, StringComparer.Ordinal)))];
    }

    public async Task<IReadOnlyList<string>> SetSubscriptionsAsync(IReadOnlyCollection<string> types, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(types);
        var me = RequirePerson();
        var allowed = (await SubscribableAsync(ct)).Select(e => e.Type).ToHashSet(StringComparer.Ordinal);
        var wanted = types.Where(t => t is not null && allowed.Contains(t)).ToHashSet(StringComparer.Ordinal);
        var current = await db.Set<NotificationSubscription>().Where(s => s.AccountId == me).ToListAsync(ct);
        db.RemoveRange(current.Where(s => !wanted.Contains(s.EventType)));
        foreach (var type in wanted.Where(t => current.All(s => s.EventType != t)))
        {
            db.Add(new NotificationSubscription { AccountId = me, EventType = type });
        }

        await db.SaveChangesAsync(ct);
        return [.. wanted.Order(StringComparer.Ordinal)];
    }

    private NotificationDto ToDto(Notification n) => new(
        n.AppId,
        NotificationRules.Title(host.Actor.Language, n.TitleKey),
        n.Body,
        n.Reason,
        n.EventType,
        n.Module,
        n.RecordType is { } type && n.RecordId is { } id ? new RecordRef(type, id) : null,
        n.Icon,
        n.ReadAt is not null,
        new DateTimeOffset(DateTime.SpecifyKind(n.CreateDate, DateTimeKind.Utc)),
        n.ReadAt is { } read ? new DateTimeOffset(DateTime.SpecifyKind(read, DateTimeKind.Utc)) : null);

    private long RequirePerson()
    {
        var actor = host.Actor;
        if (actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        return actor.PersonId ?? throw new BizException("no_person", "notifications.Error.NoPerson");
    }
}
