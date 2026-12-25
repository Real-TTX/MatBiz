using System.Collections.Concurrent;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Rights;

/// <summary>
/// The rights a person has in a company, kept in memory (K-04): one answer per person, company and administrator flag, together with the modules that
/// were on when it was made (a switch makes it stale by itself). Every change of roles, members and accounts calls <see cref="Clear"/> or
/// <see cref="Forget"/>; an answer made while such a change happened is not kept.
/// </summary>
public sealed class RightsCache : IDatabaseCache
{
    private const int Most = 20_000;

    private readonly ConcurrentDictionary<(long Person, long Company, bool Admin), Entry> _entries = new();
    private long _version;

    /// <summary>Every answer is stale (roles of a company changed: rare enough to forget all).</summary>
    public void Clear()
    {
        Interlocked.Increment(ref _version);
        _entries.Clear();
    }

    /// <summary>Every answer about <paramref name="personId"/> is stale (its roles, its memberships or its account changed).</summary>
    public void Forget(long personId)
    {
        Interlocked.Increment(ref _version);
        foreach (var key in _entries.Keys.Where(k => k.Person == personId))
        {
            _entries.TryRemove(key, out _);
        }
    }

    /// <summary>The version now; read before the database is asked, so a change in between is not hidden.</summary>
    internal long Version => Interlocked.Read(ref _version);

    internal bool TryGet(long personId, long companyId, bool isAdmin, string modules, out IReadOnlySet<string> rights)
    {
        if (_entries.TryGetValue((personId, companyId, isAdmin), out var entry) && entry.Modules == modules)
        {
            rights = entry.Rights;
            return true;
        }

        rights = null!;
        return false;
    }

    internal void Set(long personId, long companyId, bool isAdmin, string modules, IReadOnlySet<string> rights, long version)
    {
        if (Version != version)
        {
            return;
        }

        if (_entries.Count >= Most)
        {
            _entries.Clear();
        }

        _entries[(personId, companyId, isAdmin)] = new Entry(modules, rights);
    }

    private sealed record Entry(string Modules, IReadOnlySet<string> Rights);
}

/// <summary>
/// <see cref="IRightsResolver"/> with the roles of the company (K-04): an administrator of the installation has every right of the catalogue; anyone
/// else the union of the rights of their roles in this company, cut with the catalogue (a right of a module that is off is not there), and
/// then for every right the answer of <see cref="IExternalAccess"/> (MatIdentity, when it decides), and what those rights bring along. The host asks once per request.
/// </summary>
internal sealed class RightsResolver(IBizHost host, KernelDbContext db, IModules modules, IExternalAccess external, RightsCache cache) : IRightsResolver
{
    private static readonly IReadOnlySet<string> None = new HashSet<string>(StringComparer.Ordinal);

    public async Task<IReadOnlySet<string>> ResolveAsync(long personId, long? companyId, bool isAdmin, CancellationToken ct = default)
    {
        if (companyId is not { } company)
        {
            return None;
        }

        var on = string.Join(',', modules.On(company).Select(m => m.Id));
        if (cache.TryGet(personId, company, isAdmin, on, out var cached))
        {
            return cached;
        }

        var version = cache.Version;
        var catalog = modules.RightsOf(company);
        IReadOnlySet<string> rights;
        if (isAdmin)
        {
            rights = catalog.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        }
        else
        {
            var own = await OwnRightsAsync(personId, company, ct);
            var result = new HashSet<string>(StringComparer.Ordinal);
            foreach (var right in catalog)
            {
                if (await external.HasAsync(personId, right.Key, own.Contains(right.Key), ct))
                {
                    result.Add(right.Key);
                }
            }

            rights = RoleRules.WithIncluded(result, catalog);
        }

        cache.Set(personId, company, isAdmin, on, rights, version);
        return rights;
    }

    /// <summary>The union of the rights of the person's roles in <paramref name="companyId"/>, cut with the catalogue there.</summary>
    internal async Task<IReadOnlySet<string>> OwnRightsAsync(long personId, long companyId, CancellationToken ct)
    {
        using var scope = host.Actor.CompanyId == companyId ? null : host.RunAs(BizActor.System(companyId));
        var roleIds = await db.Set<RoleMember>().AsNoTracking().Where(m => m.PersonId == personId).Select(m => m.RoleId).Distinct().ToListAsync(ct);
        if (roleIds.Count == 0)
        {
            return None;
        }

        var roles = await db.Set<Role>().AsNoTracking().Where(r => roleIds.Contains(r.Id)).ToListAsync(ct);
        var rows = await db.Set<RoleRight>().AsNoTracking().Where(r => roleIds.Contains(r.RoleId)).ToListAsync(ct);
        var catalog = modules.RightsOf(companyId);
        var union = new HashSet<string>(StringComparer.Ordinal);
        foreach (var role in roles)
        {
            union.UnionWith(RoleRules.RightsOf(role, rows.Where(r => r.RoleId == role.Id), catalog));
        }

        return union;
    }
}
