using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Platform;

/// <summary>
/// The rights of the roles. An administrator has every right, "Anonym" none (a share link shows one record without rights); a user has what the
/// modules declared as default for users, changed where an administrator changed it (<see cref="RolePermission"/>). The changes are kept in memory
/// and loaded again after every change, so a check never asks the database.
/// </summary>
public sealed class PermissionService(ModuleRegistry registry, IDbContextFactory<PlatformDbContext> factory)
{
    private volatile Dictionary<(PlatformRole, string), bool> _overrides = [];

    public sealed record PermissionRow(PermissionDefinition Definition, bool Granted, bool IsDefault, string ModuleName);

    public bool RoleHas(PlatformRole role, string permission)
    {
        switch (role)
        {
            case PlatformRole.Admin:
                return true;
            case PlatformRole.Anonymous:
                return false;
        }

        if (_overrides.TryGetValue((role, permission), out var granted))
        {
            return granted;
        }

        return registry.Permission(permission)?.DefaultRoles.Contains(role) == true;
    }

    public async Task ReloadAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await db.RolePermission.AsNoTracking().ToListAsync(ct);
        _overrides = rows.ToDictionary(r => (r.Role, r.Permission), r => r.IsGranted);
    }

    /// <summary>The rights of a role, grouped by module, with what is default and what an administrator changed.</summary>
    public IReadOnlyList<PermissionRow> Matrix(PlatformRole role)
        => [.. registry.Modules.SelectMany(m => m.Description.Permissions.Select(p => new PermissionRow(
            p,
            RoleHas(role, p.Key),
            !_overrides.ContainsKey((role, p.Key)),
            m.Module.Name)))];

    /// <summary>Gives or takes a right; when the wish equals the default of the module the change is removed, so the default applies again.</summary>
    public async Task SetAsync(PlatformRole role, string permission, bool granted, CancellationToken ct = default)
    {
        var definition = registry.Permission(permission) ?? throw new ArgumentException($"Das Recht {permission} gibt es nicht.", nameof(permission));
        if (role is PlatformRole.Admin or PlatformRole.Anonymous)
        {
            throw new ArgumentException("Nur die Rechte der Rolle Benutzer können geändert werden.", nameof(role));
        }

        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await db.RolePermission.FirstOrDefaultAsync(r => r.Role == role && r.Permission == permission, ct);
        var isDefault = definition.DefaultRoles.Contains(role) == granted;
        if (isDefault)
        {
            if (row is not null)
            {
                db.RolePermission.Remove(row);
            }
        }
        else if (row is null)
        {
            db.RolePermission.Add(new RolePermission { Role = role, Permission = permission, IsGranted = granted });
        }
        else
        {
            row.IsGranted = granted;
        }

        await db.SaveChangesAsync(ct);
        await ReloadAsync(ct);
    }
}
