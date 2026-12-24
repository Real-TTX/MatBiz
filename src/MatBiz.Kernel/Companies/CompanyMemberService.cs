using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Companies;

/// <summary>
/// Which person works in which company (K-02; the persons are accounts of K-03, here only their numbers). An administrator of the installation
/// works in every company without a membership. A person who just became a member gets every <see cref="ICompanyMemberStep"/> (K-04: the
/// default role).
/// </summary>
public sealed class CompanyMemberService
{
    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly IEnumerable<ICompanyMemberStep> _steps;

    internal CompanyMemberService(IBizHost host, KernelDbContext db, IEnumerable<ICompanyMemberStep> steps)
    {
        _host = host;
        _db = db;
        _steps = steps;
    }

    /// <summary>
    /// The companies a person can choose, by name: the active ones it is a member of, every active one for an administrator. Only the person
    /// itself or an administrator may ask.
    /// </summary>
    /// <param name="personId">The person.</param>
    /// <param name="isAdmin">Whether the person is an administrator of the installation.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<CompanyChoiceDto>> ChoicesAsync(long personId, bool isAdmin = false, CancellationToken ct = default)
    {
        var actor = _host.Actor;
        if (actor.PersonId != personId && !actor.IsAdmin)
        {
            throw CompanyService.Forbidden();
        }

        var companies = _db.Set<Company>().AsNoTracking().Where(c => c.IsActive);
        if (!isAdmin)
        {
            var mine = _db.Set<CompanyMember>().Where(m => m.PersonId == personId).Select(m => m.CompanyId);
            companies = companies.Where(c => mine.Contains(c.Id));
        }

        var rows = await companies.OrderBy(c => c.Name).ThenBy(c => c.Id).Select(c => new { c.Id, c.AppId, c.Name, c.Slug }).ToListAsync(ct);
        return [.. rows.Select(c => new CompanyChoiceDto(c.AppId, c.Name, c.Slug, c.Id == actor.CompanyId))];
    }

    /// <summary>The members of a company, by person: for an administrator, or in the actor's own company with <see cref="KernelRights.CompanyManage"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<CompanyMemberDto>> MembersAsync(Guid companyAppId, CancellationToken ct = default)
    {
        var companyId = await CompanyForMembersAsync(companyAppId, ct);
        var members = await _db.Set<CompanyMember>().AsNoTracking().Where(m => m.CompanyId == companyId).OrderBy(m => m.PersonId).ToListAsync(ct);
        return [.. members.Select(m => new CompanyMemberDto(m.PersonId, m.LastUsedDate))];
    }

    /// <summary>Sets who works in a company: the persons of <paramref name="personIds"/> and nobody else (same rights as <see cref="MembersAsync"/>).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task SetMembersAsync(Guid companyAppId, IReadOnlyCollection<long> personIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(personIds);
        var companyId = await CompanyForMembersAsync(companyAppId, ct);
        var wanted = personIds.ToHashSet();
        var current = await _db.Set<CompanyMember>().Where(m => m.CompanyId == companyId).ToListAsync(ct);
        var removed = current.Where(m => !wanted.Contains(m.PersonId)).ToList();
        _db.RemoveRange(removed);
        var added = wanted.Where(p => current.All(m => m.PersonId != p)).Order().ToList();
        foreach (var personId in added)
        {
            _db.Add(new CompanyMember { CompanyId = companyId, PersonId = personId });
        }

        await _db.SaveChangesAsync(ct);
        foreach (var member in removed)
        {
            await LeftAsync(companyId, member.PersonId, ct);
        }

        foreach (var personId in added)
        {
            await JoinedAsync(companyId, personId, ct);
        }
    }

    /// <summary>Sets the companies of a person (the same choice from the side of the person); only an administrator.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c> (a company that does not exist).</exception>
    public async Task SetCompaniesAsync(long personId, IReadOnlyCollection<Guid> companyAppIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(companyAppIds);
        if (!_host.Actor.IsAdmin)
        {
            throw CompanyService.Forbidden();
        }

        var appIds = companyAppIds.ToHashSet();
        var wanted = await _db.Set<Company>().AsNoTracking().Where(c => appIds.Contains(c.AppId)).Select(c => c.Id).ToListAsync(ct);
        if (wanted.Count != appIds.Count)
        {
            throw CompanyService.NotFound();
        }

        var current = await _db.Set<CompanyMember>().Where(m => m.PersonId == personId).ToListAsync(ct);
        var removed = current.Where(m => !wanted.Contains(m.CompanyId)).ToList();
        _db.RemoveRange(removed);
        var added = wanted.Where(c => current.All(m => m.CompanyId != c)).Order().ToList();
        foreach (var companyId in added)
        {
            _db.Add(new CompanyMember { CompanyId = companyId, PersonId = personId });
        }

        await _db.SaveChangesAsync(ct);
        foreach (var member in removed)
        {
            await LeftAsync(member.CompanyId, personId, ct);
        }

        foreach (var companyId in added)
        {
            await JoinedAsync(companyId, personId, ct);
        }
    }

    /// <summary>
    /// Notes that the person chose the company now (the resolver takes the latest when nothing else is asked for); nothing without a membership. It
    /// is no change of the membership: no revision, no line in the history of the company, none in the change log.
    /// </summary>
    public async Task TouchAsync(long personId, long companyId, CancellationToken ct = default)
    {
        var now = _host.Clock.GetUtcNow().UtcDateTime;
        await _db.Set<CompanyMember>()
            .Where(m => m.PersonId == personId && m.CompanyId == companyId)
            .ExecuteUpdateAsync(m => m.SetProperty(x => x.LastUsedDate, now), ct);
    }

    /// <summary>
    /// The rule for a person who comes new from MatIdentity (ARCHITECTURE 5.4, applied by C-02): with exactly one active company it becomes a
    /// member there (and gets the default role through <see cref="ICompanyMemberStep"/>); with several it becomes a member nowhere and sees a
    /// hint that an administrator has to assign it. A person that is a member somewhere already is not new: nothing changes. Only the
    /// system or an administrator calls it.
    /// </summary>
    /// <returns>The company the person joined; null when it joined none.</returns>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<CompanyChoiceDto?> JoinNewPersonAsync(long personId, CancellationToken ct = default)
    {
        if (!_host.Actor.IsAdmin)
        {
            throw CompanyService.Forbidden();
        }

        if (await _db.Set<CompanyMember>().AnyAsync(m => m.PersonId == personId, ct))
        {
            return null;
        }

        var active = await _db.Set<Company>().AsNoTracking().Where(c => c.IsActive).Take(2).ToListAsync(ct);
        if (active.Count != 1)
        {
            return null;
        }

        var company = active[0];
        _db.Add(new CompanyMember { CompanyId = company.Id, PersonId = personId });
        await _db.SaveChangesAsync(ct);
        await JoinedAsync(company.Id, personId, ct);
        return new CompanyChoiceDto(company.AppId, company.Name, company.Slug, company.Id == _host.Actor.CompanyId);
    }

    /// <summary>
    /// Makes <paramref name="personId"/> a member of the actor's company and runs every <see cref="ICompanyMemberStep"/> (for the persons of a
    /// company, K-04, whose service checks the right); false when it is one already.
    /// </summary>
    internal async Task<bool> AddToCurrentAsync(long personId, CancellationToken ct)
    {
        var companyId = _host.Actor.CompanyId ?? throw CompanyService.NoCompany();
        if (await _db.Set<CompanyMember>().AnyAsync(m => m.CompanyId == companyId && m.PersonId == personId, ct))
        {
            return false;
        }

        _db.Add(new CompanyMember { CompanyId = companyId, PersonId = personId });
        await _db.SaveChangesAsync(ct);
        await JoinedAsync(companyId, personId, ct);
        return true;
    }

    /// <summary>Ends the membership of <paramref name="personId"/> in the actor's company and runs <see cref="ICompanyMemberStep.LeftAsync"/>; false when there was none.</summary>
    internal async Task<bool> RemoveFromCurrentAsync(long personId, CancellationToken ct)
    {
        var companyId = _host.Actor.CompanyId ?? throw CompanyService.NoCompany();
        var member = await _db.Set<CompanyMember>().FirstOrDefaultAsync(m => m.CompanyId == companyId && m.PersonId == personId, ct);
        if (member is null)
        {
            return false;
        }

        _db.Remove(member);
        await _db.SaveChangesAsync(ct);
        await LeftAsync(companyId, personId, ct);
        return true;
    }

    /// <summary>The members of the actor's company (their persons).</summary>
    internal async Task<IReadOnlyList<long>> CurrentMembersAsync(CancellationToken ct)
    {
        var companyId = _host.Actor.CompanyId ?? -1;
        return await _db.Set<CompanyMember>().AsNoTracking().Where(m => m.CompanyId == companyId).Select(m => m.PersonId).ToListAsync(ct);
    }

    private async Task LeftAsync(long companyId, long personId, CancellationToken ct)
    {
        foreach (var step in _steps.OrderBy(s => s.Order))
        {
            using (_host.RunAs(_host.Actor with { CompanyId = companyId }))
            {
                await step.LeftAsync(companyId, personId, ct);
            }
        }
    }

    private async Task JoinedAsync(long companyId, long personId, CancellationToken ct)
    {
        foreach (var step in _steps.OrderBy(s => s.Order))
        {
            using (_host.RunAs(_host.Actor with { CompanyId = companyId }))
            {
                await step.JoinedAsync(companyId, personId, ct);
            }
        }
    }

    /// <summary>The key of the company whose members the actor may see and set.</summary>
    private async Task<long> CompanyForMembersAsync(Guid companyAppId, CancellationToken ct)
    {
        var actor = _host.Actor;
        var id = await _db.Set<Company>().AsNoTracking().Where(c => c.AppId == companyAppId).Select(c => (long?)c.Id).FirstOrDefaultAsync(ct);
        if (actor.IsAdmin)
        {
            return id ?? throw CompanyService.NotFound();
        }

        return id is { } own && own == actor.CompanyId && actor.Has(KernelRights.CompanyManage) ? own : throw CompanyService.Forbidden();
    }
}
