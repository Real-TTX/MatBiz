using System.Collections.Concurrent;
using MatBiz.Sdk.Security;
using MatBiz.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace MatBiz.Web.Services.Auth;

/// <summary>What a request needs to know about a session: is it still valid, who is behind it, and in which tenant the person works.</summary>
public sealed record SessionSnapshot(
    long UserId,
    string DisplayName,
    string Email,
    PlatformRole Role,
    string Theme,
    bool HasTotp,
    long? TenantId,
    string? TenantName);

/// <summary>
/// The cookie carries only the token of a <see cref="Data.Entities.UserSession"/>; every request checks that the row is still valid. The check is cached
/// for a few seconds so that a page with many requests does not ask the database every time. Ending a session or changing a user calls
/// <see cref="InvalidateUser"/>, which makes every cached answer for that user stale at once.
/// </summary>
public sealed class SessionCache(IMemoryCache cache, TimeProvider clock)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(15);

    private readonly ConcurrentDictionary<long, long> _epochs = new();

    private long _all;

    private sealed record Entry(SessionSnapshot? Snapshot, long Epoch, long All);

    public void InvalidateUser(long userId) => _epochs.AddOrUpdate(userId, 1, (_, old) => old + 1);

    /// <summary>Makes every cached answer stale: after a restore, or when a tenant was switched off.</summary>
    public void InvalidateAll() => Interlocked.Increment(ref _all);

    public async Task<SessionSnapshot?> GetAsync(Guid token, PlatformDbContext db, CancellationToken ct)
    {
        if (cache.TryGetValue(token, out Entry? entry) && entry is not null)
        {
            if (entry.All == Interlocked.Read(ref _all) && (entry.Snapshot is null || _epochs.GetValueOrDefault(entry.Snapshot.UserId) == entry.Epoch))
            {
                return entry.Snapshot;
            }
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var row = await db.UserSession.AsNoTracking()
            .Where(s => s.Token == token && s.RevokedDate == null && s.ExpiresDate > now && s.User!.IsActive)
            .Select(s => new
            {
                s.UserId,
                s.ActiveTenantId,
                s.User!.DisplayName,
                s.User.Email,
                s.User.Role,
                s.User.Theme,
                s.User.DefaultTenantId,
                HasTotp = s.User.Totp != null && s.User.Totp.IsConfirmed,
            })
            .FirstOrDefaultAsync(ct);

        SessionSnapshot? snapshot = null;
        if (row is not null)
        {
            var tenant = await TenantAccess.ResolveAsync(db, row.UserId, row.Role, row.ActiveTenantId ?? row.DefaultTenantId, ct);
            snapshot = new SessionSnapshot(row.UserId, row.DisplayName, row.Email, row.Role, row.Theme, row.HasTotp, tenant?.Id, tenant?.Name);
        }

        var epoch = snapshot is null ? 0 : _epochs.GetValueOrDefault(snapshot.UserId);
        cache.Set(token, new Entry(snapshot, epoch, Interlocked.Read(ref _all)), Lifetime);
        return snapshot;
    }
}

/// <summary>Which tenants a person may work in: administrators in every active tenant, everybody else in the tenants they are a member of.</summary>
public static class TenantAccess
{
    public sealed record TenantChoice(long Id, string Name);

    public static IQueryable<Data.Entities.Tenant> Allowed(PlatformDbContext db, long userId, PlatformRole role)
        => role == PlatformRole.Admin
            ? db.Tenant.Where(t => t.IsActive)
            : db.Tenant.Where(t => t.IsActive && t.Members.Any(m => m.UserId == userId));

    public static async Task<IReadOnlyList<TenantChoice>> ListAsync(PlatformDbContext db, long userId, PlatformRole role, CancellationToken ct)
        => await Allowed(db, userId, role).OrderBy(t => t.Name).Select(t => new TenantChoice(t.Id, t.Name)).ToListAsync(ct);

    /// <summary>The wished tenant when the person may work in it, else the first one they may, else none.</summary>
    public static async Task<TenantChoice?> ResolveAsync(PlatformDbContext db, long userId, PlatformRole role, long? wished, CancellationToken ct)
    {
        var allowed = Allowed(db, userId, role);
        if (wished is { } id)
        {
            var hit = await allowed.Where(t => t.Id == id).Select(t => new TenantChoice(t.Id, t.Name)).FirstOrDefaultAsync(ct);
            if (hit is not null)
            {
                return hit;
            }
        }

        return await allowed.OrderBy(t => t.Id).Select(t => new TenantChoice(t.Id, t.Name)).FirstOrDefaultAsync(ct);
    }
}
