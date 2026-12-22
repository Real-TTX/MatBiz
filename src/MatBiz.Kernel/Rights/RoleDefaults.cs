using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Rights;

/// <summary>
/// The default roles of a company (K-04): "Lesen", "Mitarbeit" and "Leitung" with every new company (<see cref="ICompanySetupStep"/>) and at
/// the start for every company that lacks one (<see cref="RoleStartup"/>), named in the language of the company. A person who becomes a member
/// gets <see cref="RoleRules.MemberRole"/> when it has no role there yet; a person who leaves loses its roles there.
/// </summary>
public sealed class RoleDefaults : ICompanySetupStep, ICompanyMemberStep
{
    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly RightsCache _cache;

    internal RoleDefaults(IBizHost host, KernelDbContext db, RightsCache cache)
    {
        _host = host;
        _db = db;
        _cache = cache;
    }

    /// <summary>Before the modules (500): a module's <c>OnEnabledAsync</c> may need the roles.</summary>
    public int Order => 100;

    /// <summary>Lays out the default roles of the new company.</summary>
    public Task RunAsync(long companyId, CancellationToken ct) => EnsureAsync(companyId, ct);

    /// <summary>Adds the default roles <paramref name="companyId"/> lacks; acts in the company of the actor, which must be <paramref name="companyId"/>.</summary>
    /// <returns>Whether a role was added.</returns>
    public async Task<bool> EnsureAsync(long companyId, CancellationToken ct = default)
    {
        Same(companyId);
        var keys = await _db.Set<Role>().AsNoTracking().Select(r => r.Key).ToListAsync(ct);
        var missing = RoleRules.Standard.Where(s => !keys.Contains(s.Key)).ToList();
        if (missing.Count == 0)
        {
            return false;
        }

        var language = await _db.Set<Company>().AsNoTracking().Where(c => c.Id == companyId).Select(c => c.Language).FirstOrDefaultAsync(ct)
                       ?? BizActor.DefaultLanguage;
        foreach (var standard in missing)
        {
            _db.Add(new Role
            {
                AppId = Guid.CreateVersion7(),
                Key = standard.Key,
                Name = Text.In(language, standard.NameKey),
                Description = Text.In(language, standard.DescriptionKey),
                Level = standard.Level,
                IsStandard = true,
                SortOrder = standard.SortOrder,
            });
        }

        await _db.SaveChangesAsync(ct);
        _cache.Clear();
        return true;
    }

    /// <summary>The new member gets <see cref="RoleRules.MemberRole"/> when it has no role in the company yet.</summary>
    public async Task JoinedAsync(long companyId, long personId, CancellationToken ct)
    {
        await EnsureAsync(companyId, ct);
        if (await _db.Set<RoleMember>().AnyAsync(m => m.PersonId == personId, ct))
        {
            return;
        }

        var role = await _db.Set<Role>().FirstAsync(r => r.Key == RoleRules.MemberRole, ct);
        _db.Add(new RoleMember { RoleId = role.Id, PersonId = personId });
        _db.Publish(RightEvents.PersonRolesChanged, RightEvents.Version, new PersonRolesEvent(personId, [role.Key]));
        await _db.SaveChangesAsync(ct);
        _cache.Forget(personId);
    }

    /// <summary>The person loses every role it had in the company.</summary>
    public async Task LeftAsync(long companyId, long personId, CancellationToken ct)
    {
        Same(companyId);
        var rows = await _db.Set<RoleMember>().Where(m => m.PersonId == personId).ToListAsync(ct);
        if (rows.Count > 0)
        {
            _db.RemoveRange(rows);
            _db.Publish(RightEvents.PersonRolesChanged, RightEvents.Version, new PersonRolesEvent(personId, []));
            await _db.SaveChangesAsync(ct);
        }

        _cache.Forget(personId);
    }

    private void Same(long companyId)
    {
        if (_host.Actor.CompanyId != companyId)
        {
            throw new InvalidOperationException($"The roles of company {companyId} are laid out while acting in company {_host.Actor.CompanyId}.");
        }
    }
}

/// <summary>The pass over the roles at the start, after the migrations (the host calls <see cref="PrepareAsync"/>): every company gets the default roles it lacks.</summary>
public sealed class RoleStartup
{
    private readonly IServiceScopeFactory _scopes;

    internal RoleStartup(IServiceScopeFactory scopes) => _scopes = scopes;

    /// <summary>Adds the missing default roles in every company, each as the system of that company.</summary>
    public async Task PrepareAsync(CancellationToken ct = default)
    {
        List<long> companies;
        await using (var scope = _scopes.CreateAsyncScope())
        {
            using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
            {
                companies = await scope.ServiceProvider.GetRequiredService<KernelDbContext>().Set<Company>().AsNoTracking()
                    .OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(ct);
            }
        }

        foreach (var id in companies)
        {
            await using var scope = _scopes.CreateAsyncScope();
            using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(id)))
            {
                await scope.ServiceProvider.GetRequiredService<RoleDefaults>().EnsureAsync(id, ct);
            }
        }
    }
}
