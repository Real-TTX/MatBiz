using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Rights;

/// <summary>
/// The persons of the actor's company (K-04): the membership (K-02), the account (<see cref="IAccounts"/>) and the roles together. A person is
/// added by the exact address of an existing account; the list of every account stays the administrator's (K-03). Who leaves the company loses
/// its roles there. Everything needs <see cref="KernelRights.RolesManage"/> and a company.
/// </summary>
public sealed class PeopleService
{
    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly IAccounts _accounts;
    private readonly CompanyMemberService _members;
    private readonly IRightsResolver _resolver;
    private readonly IExternalAccess _external;
    private readonly RightsCache _cache;

    internal PeopleService(
        IBizHost host,
        KernelDbContext db,
        IAccounts accounts,
        CompanyMemberService members,
        IRightsResolver resolver,
        IExternalAccess external,
        RightsCache cache)
    {
        _host = host;
        _db = db;
        _accounts = accounts;
        _members = members;
        _resolver = resolver;
        _external = external;
        _cache = cache;
    }

    /// <summary>A page of the members of the company with their roles, by name.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<CompanyPersonListItemDto>> ListAsync(PeopleQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        Require();
        var page = (query.Page ?? new PageQuery()).Normalized();
        var persons = await _accounts.FindAsync([.. await _members.CurrentMembersAsync(ct)], ct);
        var search = query.Search?.Trim();
        var matching = persons
            .Where(p => string.IsNullOrEmpty(search)
                        || p.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                        || p.Email.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Id)
            .ToList();
        var shown = matching.Skip(page.Skip).Take(page.PageSize).ToList();
        var roles = await RolesOfAsync([.. shown.Select(p => p.Id)], ct);
        var items = new List<CompanyPersonListItemDto>(shown.Count);
        foreach (var person in shown)
        {
            items.Add(new CompanyPersonListItemDto(
                person.Id, person.Name, person.Email, person.IsActive, person.IsAdmin, roles.GetValueOrDefault(person.Id) ?? [], await _external.IsDecidedAsync(person.Id, ct)));
        }

        return new PageResult<CompanyPersonListItemDto>(items, persons.Count, matching.Count, page.Page, page.PageSize);
    }

    /// <summary>A member of the company with its roles and the rights it has here now; null when it is no member.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<CompanyPersonDto?> GetAsync(long personId, CancellationToken ct = default)
    {
        Require();
        if (!(await _members.CurrentMembersAsync(ct)).Contains(personId) || (await _accounts.FindAsync([personId], ct)).FirstOrDefault() is not { } person)
        {
            return null;
        }

        return await DtoAsync(person, ct);
    }

    /// <summary>
    /// The roles of the one who acts in its company, by order (the account block of the shell, K-11): no right needed, it is the person's own;
    /// empty without a person or a company.
    /// </summary>
    public async Task<IReadOnlyList<RoleRefDto>> OwnRolesAsync(CancellationToken ct = default)
    {
        var actor = _host.Actor;
        if (actor.PersonId is not { } personId || actor.CompanyId is null)
        {
            return [];
        }

        return (await RolesOfAsync([personId], ct)).GetValueOrDefault(personId) ?? [];
    }

    /// <summary>
    /// Makes the account with exactly this address a member of the company: with <paramref name="roleIds"/>, or with the role a new member gets
    /// when there are none.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>required</c>, <c>no_account</c> (at <c>Email</c>), <c>already_member</c>, <c>not_found</c> (a role).</exception>
    public async Task<CompanyPersonDto> AddByEmailAsync(string? email, IReadOnlyCollection<Guid>? roleIds = null, CancellationToken ct = default)
    {
        Require();
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new BizException("required", "rights.Error.EmailRequired") { Field = "Email" };
        }

        var person = await _accounts.FindByEmailAsync(email, ct) ?? throw new BizException("no_account", "rights.Error.NoAccount") { Field = "Email" };
        var roles = roleIds is { Count: > 0 } ? await FindRolesAsync(roleIds, ct) : null;
        if (!await _members.AddToCurrentAsync(person.Id, ct))
        {
            throw new BizException("already_member", "rights.Error.AlreadyMember") { Field = "Email" };
        }

        if (roles is not null)
        {
            await ReplaceRolesAsync(person.Id, roles, ct);
        }

        return await DtoAsync(person, ct);
    }

    /// <summary>Gives a member of the company exactly the roles of <paramref name="roleIds"/> there and publishes <see cref="RightEvents.PersonRolesChanged"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c> (the person or a role).</exception>
    public async Task<CompanyPersonDto> SetRolesAsync(long personId, IReadOnlyCollection<Guid> roleIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roleIds);
        Require();
        if (!(await _members.CurrentMembersAsync(ct)).Contains(personId) || (await _accounts.FindAsync([personId], ct)).FirstOrDefault() is not { } person)
        {
            throw NotMember();
        }

        await ReplaceRolesAsync(personId, await FindRolesAsync(roleIds, ct), ct);
        return await DtoAsync(person, ct);
    }

    /// <summary>Ends the membership of a person in the company; its roles there go with it.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task RemoveAsync(long personId, CancellationToken ct = default)
    {
        Require();
        if (!await _members.RemoveFromCurrentAsync(personId, ct))
        {
            throw NotMember();
        }
    }

    private static BizException NotMember() => new("not_found", "rights.Error.PersonNotFound");

    private void Require()
    {
        var actor = _host.Actor;
        if (actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        actor.Demand(KernelRights.RolesManage);
    }

    private async Task<List<Role>> FindRolesAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken ct)
    {
        var wanted = roleIds.ToHashSet();
        var roles = await _db.Set<Role>().Where(r => wanted.Contains(r.AppId)).ToListAsync(ct);
        return roles.Count == wanted.Count ? roles : throw RoleService.NotFound();
    }

    private async Task ReplaceRolesAsync(long personId, IReadOnlyList<Role> roles, CancellationToken ct)
    {
        var rows = await _db.Set<RoleMember>().Where(m => m.PersonId == personId).ToListAsync(ct);
        var wanted = roles.Select(r => r.Id).ToHashSet();
        _db.RemoveRange(rows.Where(r => !wanted.Contains(r.RoleId)));
        foreach (var role in roles.Where(r => rows.All(x => x.RoleId != r.Id)))
        {
            _db.Add(new RoleMember { RoleId = role.Id, PersonId = personId });
        }

        _db.Publish(RightEvents.PersonRolesChanged, RightEvents.Version, new PersonRolesEvent(personId, [.. roles.Select(r => r.Key).Order(StringComparer.Ordinal)]));
        await _db.SaveChangesAsync(ct);
        _cache.Forget(personId);
    }

    private async Task<Dictionary<long, IReadOnlyList<RoleRefDto>>> RolesOfAsync(IReadOnlyCollection<long> personIds, CancellationToken ct)
    {
        var rows = await _db.Set<RoleMember>().AsNoTracking().Where(m => personIds.Contains(m.PersonId))
            .Join(_db.Set<Role>().AsNoTracking(), m => m.RoleId, r => r.Id, (m, r) => new { m.PersonId, r.AppId, r.Key, r.Name, r.SortOrder })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.PersonId).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<RoleRefDto>)[.. g.OrderBy(r => r.SortOrder).ThenBy(r => r.Name).Select(r => new RoleRefDto(r.AppId, r.Key, r.Name))]);
    }

    private async Task<CompanyPersonDto> DtoAsync(PersonDto person, CancellationToken ct)
    {
        var companyId = _host.Actor.CompanyId;
        var roles = await RolesOfAsync([person.Id], ct);
        var rights = await _resolver.ResolveAsync(person.Id, companyId, person.IsAdmin, ct);
        var decided = await _external.IsDecidedAsync(person.Id, ct);
        return new CompanyPersonDto(
            person.Id,
            person.Name,
            person.Email,
            person.IsActive,
            person.IsAdmin,
            roles.GetValueOrDefault(person.Id) ?? [],
            [.. rights.Order(StringComparer.Ordinal)],
            decided,
            decided ? _external.DecidedText(_host.Actor.Language) : null);
    }
}

/// <summary><see cref="IPeopleReader"/>: the members of the actor's company, for the modules (no right needed: names only).</summary>
internal sealed class PeopleReader(IAccounts accounts, CompanyMemberService members) : IPeopleReader
{
    public async Task<IReadOnlyList<PersonRefDto>> MembersAsync(CancellationToken ct = default)
    {
        var persons = await accounts.FindAsync([.. await members.CurrentMembersAsync(ct)], ct);
        return [.. persons.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Id).Select(ToDto)];
    }

    public async Task<IReadOnlyList<PersonRefDto>> FindAsync(IReadOnlyCollection<long> personIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(personIds);
        var mine = (await members.CurrentMembersAsync(ct)).ToHashSet();
        var wanted = personIds.Where(mine.Contains).ToList();
        return wanted.Count == 0 ? [] : [.. (await accounts.FindAsync(wanted, ct)).Select(ToDto)];
    }

    private static PersonRefDto ToDto(PersonDto person) => new(person.Id, person.Name, person.Email, person.IsActive);
}
