using System.Text.Json;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Data;
using MatBiz.Sdk.Events;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace MatBiz.Web.Platform;

/// <summary>
/// The audit log. Module contexts hand in what changed after every save (<see cref="IAuditSink"/>); pages and services write what happened
/// (<see cref="IAuditLog"/>: a sign-in, a setting, a plugin). Each write uses a context of its own, so it never becomes part of the caller's save.
/// </summary>
public sealed class AuditService(IDbContextFactory<PlatformDbContext> factory, IPlatformContext platform, TimeProvider clock, ILogger<AuditService> logger)
    : IAuditSink, IAuditLog
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public async Task WriteAsync(string source, IReadOnlyList<AuditRecord> records, CancellationToken ct)
    {
        var rows = records.Select(r => Row(source, r.Action, r.EntityType, r.EntityId, null, r.Changes.Count == 0 ? null : JsonSerializer.Serialize(r.Changes, Json)));
        await SaveAsync(rows, ct);
    }

    public Task WriteAsync(string action, string? entityType = null, long? entityId = null, string? summary = null, CancellationToken ct = default)
        => SaveAsync([Row("platform", action, entityType, entityId, summary, null)], ct);

    /// <summary>The same with an explicit source (a module, a plugin).</summary>
    public Task WriteFromAsync(string source, string action, string? entityType, long? entityId, string? summary, CancellationToken ct = default)
        => SaveAsync([Row(source, action, entityType, entityId, summary, null)], ct);

    private AuditLog Row(string source, string action, string? entityType, long? entityId, string? summary, string? changes) => new()
    {
        OccurredDate = clock.GetUtcNow().UtcDateTime,
        TenantId = platform.TenantId,
        UserId = platform.UserId,
        UserName = platform.UserName,
        Source = source,
        Action = action,
        EntityType = entityType,
        EntityId = entityId,
        Summary = summary is { Length: > 1000 } ? summary[..1000] : summary,
        Changes = changes,
        IpAddress = platform.IpAddress,
        CorrelationId = platform.CorrelationId,
    };

    private async Task SaveAsync(IEnumerable<AuditLog> rows, CancellationToken ct)
    {
        try
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            db.AuditLog.AddRange(rows);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The change itself is saved; a lost audit line must not turn it into an error for the person. It is in the log instead.
            logger.LogError(ex, "Writing the audit log failed");
        }
    }
}

/// <summary>Publishes events of the platform and of modules without a database of their own: they are stored in the outbox of the platform.</summary>
public sealed class PlatformEventPublisher(IDbContextFactory<PlatformDbContext> factory) : IEventPublisher
{
    public async Task PublishAsync(string type, int version, object payload, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        db.Publish(type, version, payload);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>The names of users for display, cached for a minute (a list with a hundred rows asks once).</summary>
public sealed class UserDirectory(IDbContextFactory<PlatformDbContext> factory, IMemoryCache cache, IPlatformContext platform) : IUserDirectory
{
    public async Task<IReadOnlyList<(long Id, string Name)>> MembersAsync(CancellationToken ct = default)
    {
        if (platform.TenantId is not { } tenant)
        {
            return [];
        }

        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await db.User.AsNoTracking()
            .Where(u => u.IsActive && (u.Role == MatBiz.Sdk.Security.PlatformRole.Admin || u.Memberships.Any(m => m.TenantId == tenant)))
            .OrderBy(u => u.DisplayName)
            .Select(u => new { u.Id, u.DisplayName })
            .ToListAsync(ct);
        return [.. rows.Select(r => (r.Id, r.DisplayName))];
    }

    public async Task<IReadOnlyDictionary<long, string>> NamesAsync(IEnumerable<long> userIds, CancellationToken ct = default)
    {
        var all = await cache.GetOrCreateAsync("user-names", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60);
            await using var db = await factory.CreateDbContextAsync(ct);
            return await db.User.IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        }) ?? [];

        return userIds.Distinct().Where(all.ContainsKey).ToDictionary(id => id, id => all[id]);
    }

    public void Invalidate() => cache.Remove("user-names");
}

/// <summary>The events of the platform in one place, so that every page publishes them the same way.</summary>
public static class PlatformEvents
{
    public static void TenantCreated(PlatformDbContext db, Tenant tenant)
        => db.Publish(PlatformCoreModule.Events.TenantCreated, 1, new PlatformCoreModule.TenantPayload(tenant.Id, tenant.Name, tenant.Slug));

    public static void UserCreated(PlatformDbContext db, User user)
        => db.Publish(PlatformCoreModule.Events.UserCreated, 1, new PlatformCoreModule.UserPayload(user.Id, user.DisplayName, user.Email, user.Role.ToString()));
}

/// <summary>The record pages of the modules that are on in the active tenant (<see cref="IRecordLinks"/>).</summary>
public sealed class RecordLinks(ModuleRegistry registry, IPlatformContext platform) : IRecordLinks
{
    public MatBiz.Sdk.Modules.RecordPageDefinition? Find(string? type)
        => registry.RecordPage(type) is { } page && registry.IsEnabled(page.ModuleId, platform.TenantId) ? page : null;
}

/// <summary>The rights of other people in the active tenant (<see cref="IPermissionDirectory"/>): the role's rights, the membership, the account being active.</summary>
public sealed class PermissionDirectory(IDbContextFactory<PlatformDbContext> factory, PermissionService permissions, ModuleRegistry registry, IPlatformContext platform)
    : IPermissionDirectory
{
    public async Task<bool> HasAsync(long userId, string permission, CancellationToken ct = default)
        => await RoleAsync(userId, ct) is { } role && (role == MatBiz.Sdk.Security.PlatformRole.Admin || permissions.RoleHas(role, permission));

    public async Task<bool> MaySeeEventsOfAsync(long userId, string moduleId, CancellationToken ct = default)
    {
        if (await RoleAsync(userId, ct) is not { } role)
        {
            return false;
        }

        return role == MatBiz.Sdk.Security.PlatformRole.Admin
            || registry.Permissions.Any(p => p.ModuleId == moduleId && p.Key.EndsWith(".read", StringComparison.Ordinal) && permissions.RoleHas(role, p.Key));
    }

    /// <summary>The role of an active user who works in the active tenant, else null.</summary>
    private async Task<MatBiz.Sdk.Security.PlatformRole?> RoleAsync(long userId, CancellationToken ct)
    {
        if (platform.TenantId is not { } tenant)
        {
            return null;
        }

        await using var db = await factory.CreateDbContextAsync(ct);
        var user = await db.User.AsNoTracking()
            .Where(u => u.Id == userId && u.IsActive && (u.Role == MatBiz.Sdk.Security.PlatformRole.Admin || u.Memberships.Any(m => m.TenantId == tenant)))
            .Select(u => new { u.Role })
            .FirstOrDefaultAsync(ct);
        return user?.Role;
    }
}

/// <summary>The modules that are on in the active tenant (<see cref="IModuleStatus"/>).</summary>
public sealed class ModuleStatus(ModuleRegistry registry, IPlatformContext platform) : IModuleStatus
{
    public bool IsEnabled(string moduleId) => registry.IsEnabled(moduleId, platform.TenantId);

    public string Name(string moduleId) => registry.Find(moduleId)?.Module.Name ?? moduleId;
}
