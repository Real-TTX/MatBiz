using MatBiz.Contracts;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Domain.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Rights;

/// <summary>
/// The roles of the actor's company (K-04; port of generation 2's <c>PermissionService</c> from one role to roles per company): list, create,
/// change, delete, the matrix of rights and roles, the rights of one role and back to the default. Everything needs
/// <see cref="KernelRights.RolesManage"/> and a company. A default role has every right up to its level; a difference is a row, and a wish
/// that equals the default leaves none. Default roles and roles with members cannot be deleted.
/// </summary>
public sealed class RoleService
{
    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly IModules _modules;
    private readonly RightsCache _cache;

    internal RoleService(IBizHost host, KernelDbContext db, IModules modules, RightsCache cache)
    {
        _host = host;
        _db = db;
        _modules = modules;
        _cache = cache;
    }

    /// <summary>The roles of the company, by their order.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<RoleDto>> ListAsync(CancellationToken ct = default)
    {
        Require();
        var roles = await _db.Set<Role>().AsNoTracking().OrderBy(r => r.SortOrder).ThenBy(r => r.Name).ThenBy(r => r.Id).ToListAsync(ct);
        return await DtosAsync(roles, ct);
    }

    /// <summary>One role; null when there is none with this id.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<RoleDto?> GetAsync(Guid appId, CancellationToken ct = default)
    {
        Require();
        var role = await _db.Set<Role>().AsNoTracking().FirstOrDefaultAsync(r => r.AppId == appId, ct);
        return role is null ? null : (await DtosAsync([role], ct))[0];
    }

    /// <summary>
    /// Creates a role of the company's own (<see cref="RoleInput.Id"/> null; it starts without rights) or changes the name and description of a
    /// role, and publishes <see cref="RightEvents.RoleSaved"/>. The key of a new role is made from its name when none is given; a key stays.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>required</c>, <c>too_long</c>, <c>invalid</c>, <c>taken</c>.</exception>
    public async Task<RoleDto> SaveAsync(RoleInput input, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        Require();
        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            throw new BizException("required", "rights.Error.NameRequired") { Field = nameof(RoleInput.Name) };
        }

        if (name.Length > Role.NameLength)
        {
            throw new BizException("too_long", "rights.Error.TooLong", Role.NameLength) { Field = nameof(RoleInput.Name) };
        }

        var description = input.Description?.Trim();
        if (description?.Length > Role.DescriptionLength)
        {
            throw new BizException("too_long", "rights.Error.TooLong", Role.DescriptionLength) { Field = nameof(RoleInput.Description) };
        }

        var roles = await _db.Set<Role>().ToListAsync(ct);
        Role role;
        if (input.Id is { } id)
        {
            role = roles.FirstOrDefault(r => r.AppId == id) ?? throw NotFound();
            _db.ExpectRevision(role, revision);
        }
        else
        {
            var key = string.IsNullOrWhiteSpace(input.Key) ? Slug.From(name) : input.Key.Trim();
            if (!Slug.IsValid(key) || key.Length > Role.KeyLength)
            {
                throw new BizException("invalid", "rights.Error.Key") { Field = nameof(RoleInput.Key) };
            }

            if (roles.Any(r => r.Key == key))
            {
                if (!string.IsNullOrWhiteSpace(input.Key))
                {
                    throw new BizException("taken", "rights.Error.KeyTaken") { Field = nameof(RoleInput.Key) };
                }

                var n = 2;
                while (roles.Any(r => r.Key == Slug.Numbered(key, n)))
                {
                    n++;
                }

                key = Slug.Numbered(key, n);
            }

            role = new Role
            {
                AppId = Guid.CreateVersion7(),
                Key = key,
                SortOrder = Math.Max(100, roles.Count == 0 ? 0 : roles.Max(r => r.SortOrder)) + 10,
            };
            _db.Add(role);
        }

        role.Name = name;
        role.Description = string.IsNullOrEmpty(description) ? null : description;
        await SaveWithEventAsync(role, RightEvents.RoleSaved, ct);
        return (await DtosAsync([role], ct))[0];
    }

    /// <summary>Deletes a role of the company's own without members and publishes <see cref="RightEvents.RoleDeleted"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>role_standard</c>, <c>role_has_members</c>.</exception>
    public async Task DeleteAsync(Guid appId, long? revision = null, CancellationToken ct = default)
    {
        Require();
        var role = await _db.Set<Role>().FirstOrDefaultAsync(r => r.AppId == appId, ct) ?? throw NotFound();
        _db.ExpectRevision(role, revision);
        if (role.IsStandard)
        {
            throw new BizException("role_standard", "rights.Error.RoleStandard");
        }

        if (await _db.Set<RoleMember>().AnyAsync(m => m.RoleId == role.Id, ct))
        {
            throw new BizException("role_has_members", "rights.Error.RoleHasMembers");
        }

        _db.RemoveRange(await _db.Set<RoleRight>().Where(r => r.RoleId == role.Id).ToListAsync(ct));
        _db.Remove(role);
        _db.Publish(RightEvents.RoleDeleted, RightEvents.Version, new RoleEvent(role.AppId, role.Key, role.Name, []));
        await _db.SaveChangesAsync(ct);
        _cache.Clear();
    }

    /// <summary>The matrix: the rights of the company by module (rows) and every role (columns), with what is the default.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<RightMatrixDto> MatrixAsync(CancellationToken ct = default)
    {
        Require();
        var roles = await _db.Set<Role>().AsNoTracking().OrderBy(r => r.SortOrder).ThenBy(r => r.Name).ThenBy(r => r.Id).ToListAsync(ct);
        var rows = await _db.Set<RoleRight>().AsNoTracking().ToListAsync(ct);
        var dtos = await DtosAsync(roles, ct, rows);
        var language = _host.Actor.Language;
        var catalog = _modules.RightsOf(_host.Actor.CompanyId);
        var byRole = roles.ToDictionary(r => r.Id, r => RoleRules.Rows(rows.Where(x => x.RoleId == r.Id)));
        var groups = new RightCatalog(_modules, _host).For(_host.Actor.CompanyId);
        return new RightMatrixDto(
            dtos,
            [.. groups.Select(g => new RightMatrixGroupDto(g.ModuleId, g.ModuleName, [.. g.Rights.Select(right =>
            {
                var definition = catalog.First(c => c.Key == right.Key);
                return new RightMatrixRowDto(right, [.. roles.Select(role =>
                {
                    var standard = role.IsStandard ? role.Level : null;
                    var differs = byRole[role.Id].TryGetValue(right.Key, out var granted);
                    var isDefault = !role.IsStandard || !differs || granted == RoleRules.IsDefault(standard, definition);
                    return new RightMatrixCellDto(role.AppId, differs ? granted : RoleRules.IsDefault(standard, definition), isDefault);
                })]);
            })]))]);
    }

    /// <summary>
    /// Gives the role exactly <paramref name="rights"/> among the rights of the company (rights of modules that are off stay as they are) and
    /// publishes <see cref="RightEvents.RoleSaved"/>; for a default role only the differences are kept. Raises the revision of the role.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>unknown_right</c>.</exception>
    public async Task<RoleDto> SetRightsAsync(Guid appId, IReadOnlyCollection<string> rights, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rights);
        Require();
        var role = await _db.Set<Role>().FirstOrDefaultAsync(r => r.AppId == appId, ct) ?? throw NotFound();
        _db.ExpectRevision(role, revision);
        var catalog = _modules.RightsOf(_host.Actor.CompanyId);
        var wanted = rights.ToHashSet(StringComparer.Ordinal);
        if (wanted.FirstOrDefault(w => catalog.All(c => c.Key != w)) is { } unknown)
        {
            throw new BizException("unknown_right", "rights.Error.UnknownRight", unknown) { Field = nameof(RoleRightsInput.Rights) };
        }

        var rows = await _db.Set<RoleRight>().Where(r => r.RoleId == role.Id).ToListAsync(ct);
        var level = role.IsStandard ? role.Level : null;
        foreach (var right in catalog)
        {
            var want = wanted.Contains(right.Key);
            var row = rows.FirstOrDefault(r => r.Right == right.Key);
            if (want == RoleRules.IsDefault(level, right))
            {
                if (row is not null)
                {
                    _db.Remove(row);
                }
            }
            else if (row is null)
            {
                _db.Add(new RoleRight { RoleId = role.Id, Right = right.Key, IsGranted = want });
            }
            else
            {
                row.IsGranted = want;
            }
        }

        await TouchAndSaveAsync(role, ct);
        return (await DtosAsync([role], ct))[0];
    }

    /// <summary>Puts a default role back to its default: every difference goes. Publishes <see cref="RightEvents.RoleSaved"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>role_not_standard</c>.</exception>
    public async Task<RoleDto> ResetAsync(Guid appId, CancellationToken ct = default)
    {
        Require();
        var role = await _db.Set<Role>().FirstOrDefaultAsync(r => r.AppId == appId, ct) ?? throw NotFound();
        if (!role.IsStandard)
        {
            throw new BizException("role_not_standard", "rights.Error.RoleNotStandard");
        }

        _db.RemoveRange(await _db.Set<RoleRight>().Where(r => r.RoleId == role.Id).ToListAsync(ct));
        await TouchAndSaveAsync(role, ct);
        return (await DtosAsync([role], ct))[0];
    }

    /// <summary>The answer for a role that is not there.</summary>
    internal static BizException NotFound() => new("not_found", "rights.Error.RoleNotFound");

    private void Require()
    {
        var actor = _host.Actor;
        if (actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        actor.Demand(KernelRights.RolesManage);
    }

    // a change of the rights is a change of the role: its revision rises, the event and the audit name it
    private async Task TouchAndSaveAsync(Role role, CancellationToken ct)
    {
        _db.Entry(role).Property(r => r.UpdateDate).IsModified = true;
        await SaveWithEventAsync(role, RightEvents.RoleSaved, ct);
    }

    private async Task SaveWithEventAsync(Role role, string type, CancellationToken ct)
    {
        var rows = await _db.Set<RoleRight>().Where(r => r.RoleId == role.Id).ToListAsync(ct);
        var pending = _db.ChangeTracker.Entries<RoleRight>().Where(e => e.Entity.RoleId == role.Id && e.State == EntityState.Added).Select(e => e.Entity);
        var current = rows.Where(r => _db.Entry(r).State != EntityState.Deleted).Concat(pending).Distinct();
        var rights = RoleRules.RightsOf(role, current, _modules.RightsOf(_host.Actor.CompanyId));
        _db.Publish(type, RightEvents.Version, new RoleEvent(role.AppId, role.Key, role.Name, [.. rights.Order(StringComparer.Ordinal)]));
        await _db.SaveChangesAsync(ct);
        _cache.Clear();
    }

    private async Task<IReadOnlyList<RoleDto>> DtosAsync(IReadOnlyList<Role> roles, CancellationToken ct, IReadOnlyList<RoleRight>? allRows = null)
    {
        var ids = roles.Select(r => r.Id).ToList();
        var rows = allRows ?? await _db.Set<RoleRight>().AsNoTracking().Where(r => ids.Contains(r.RoleId)).ToListAsync(ct);
        var counts = await _db.Set<RoleMember>().AsNoTracking().Where(m => ids.Contains(m.RoleId))
            .GroupBy(m => m.RoleId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var catalog = _modules.RightsOf(_host.Actor.CompanyId);
        return [.. roles.Select(r => new RoleDto(
            r.AppId,
            r.Key,
            r.Name,
            r.Description,
            r.IsStandard ? r.Level : null,
            r.IsStandard,
            r.SortOrder,
            counts.GetValueOrDefault(r.Id),
            [.. RoleRules.RightsOf(r, rows.Where(x => x.RoleId == r.Id), catalog).Order(StringComparer.Ordinal)],
            r.Revision))];
    }
}
