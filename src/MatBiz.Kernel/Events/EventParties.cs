using System.Collections.Concurrent;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Events;

/// <summary>
/// Turns the keys of an outbox row (company and person as bigint, what <c>RunAs</c> needs) into the ids outside the database that the
/// envelope carries: the company from <c>kernel.Company</c>, the person through <see cref="IAccounts"/> (K-03). A cache for the life of the
/// application keeps them (an id never changes); a key without a row stays null.
/// </summary>
internal sealed class EventParties : Hosting.IDatabaseCache
{
    private readonly ConcurrentDictionary<long, Guid> _companies = new();
    private readonly ConcurrentDictionary<long, Guid> _persons = new();

    /// <summary>Forgets every id (a restore replaced the database, K-19: a key may now name another row).</summary>
    public void Clear()
    {
        _companies.Clear();
        _persons.Clear();
    }

    /// <summary>The ids of <paramref name="companyId"/> and <paramref name="personId"/>; <paramref name="services"/> is the scope of the caller.</summary>
    public async Task<(Guid? Company, Guid? Person)> ResolveAsync(
        KernelDbContext db, IServiceProvider services, long? companyId, long? personId, CancellationToken ct)
    {
        Guid? company = null;
        if (companyId is { } id)
        {
            if (_companies.TryGetValue(id, out var known))
            {
                company = known;
            }
            else if (await db.Set<Company>().AsNoTracking().Where(c => c.Id == id).Select(c => (Guid?)c.AppId).FirstOrDefaultAsync(ct) is { } appId)
            {
                company = _companies[id] = appId;
            }
        }

        Guid? person = null;
        if (personId is { } key)
        {
            if (_persons.TryGetValue(key, out var known))
            {
                person = known;
            }
            else if (services.GetService<IAccounts>() is { } accounts
                     && (await accounts.FindAsync([key], ct)).FirstOrDefault(p => p.Id == key) is { } found)
            {
                person = _persons[key] = found.AppId;
            }
        }

        return (company, person);
    }
}
