using MatBiz.Contracts.Modules;

namespace MatBiz.Contracts.Rights;

/// <summary>A right of the catalogue of a company, in the language of the one who asks.</summary>
/// <param name="Key">The key (<c>module.right</c>).</param>
/// <param name="Label">Its label.</param>
/// <param name="Hint">Its hint; null for none.</param>
/// <param name="Level">The smallest default role that has it.</param>
public sealed record RightDto(string Key, string Label, string? Hint, RightLevel Level);

/// <summary>The rights of one module (or of the kernel) in the catalogue of a company.</summary>
/// <param name="ModuleId">The module (<c>kernel</c> for the kernel).</param>
/// <param name="ModuleName">Its name.</param>
/// <param name="Rights">Its rights, in the order it declared them.</param>
public sealed record RightGroupDto(string ModuleId, string ModuleName, IReadOnlyList<RightDto> Rights);

/// <summary>A role of a company.</summary>
/// <param name="Id">Its id outside the database.</param>
/// <param name="Key">Its key, unique in the company (<c>viewer</c>, <c>staff</c>, <c>manager</c> for the default roles).</param>
/// <param name="Name">Its name.</param>
/// <param name="Description">What it is for; null for nothing.</param>
/// <param name="Level">The level of a default role; null for a role of the company's own.</param>
/// <param name="IsStandard">A default role: it has every right up to its level, except the differences; it cannot be deleted.</param>
/// <param name="SortOrder">Its place in lists.</param>
/// <param name="MemberCount">How many persons have it.</param>
/// <param name="Rights">The rights it has now (the catalogue of the company, those of modules that are off left out).</param>
/// <param name="Revision">The revision (a change of its rights raises it too).</param>
public sealed record RoleDto(
    Guid Id,
    string Key,
    string Name,
    string? Description,
    RightLevel? Level,
    bool IsStandard,
    int SortOrder,
    int MemberCount,
    IReadOnlyList<string> Rights,
    long Revision);

/// <summary>A role as a list names it.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Key">Its key.</param>
/// <param name="Name">Its name.</param>
public sealed record RoleRefDto(Guid Id, string Key, string Name);

/// <summary>What is saved of a role (its rights: <see cref="RoleRightsInput"/>).</summary>
public sealed record RoleInput
{
    /// <summary>The role to change; null for a new one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The key; empty makes one from the name (new roles only; a default role keeps its key).</summary>
    public string? Key { get; init; }

    /// <summary>The name (required, at most 100 characters).</summary>
    public string? Name { get; init; }

    /// <summary>What it is for (at most 500 characters).</summary>
    public string? Description { get; init; }
}

/// <summary>The rights a role shall have from now on (of the catalogue of the company; rights of modules that are off stay as they are).</summary>
/// <param name="Rights">The keys.</param>
public sealed record RoleRightsInput(IReadOnlyList<string> Rights);

/// <summary>The matrix of rights and roles of a company (<c>/Company/Rights</c>).</summary>
/// <param name="Roles">The columns: every role, by its order.</param>
/// <param name="Groups">The rows: the rights by module.</param>
public sealed record RightMatrixDto(IReadOnlyList<RoleDto> Roles, IReadOnlyList<RightMatrixGroupDto> Groups);

/// <summary>The rows of one module in the matrix.</summary>
/// <param name="ModuleId">The module.</param>
/// <param name="ModuleName">Its name.</param>
/// <param name="Rows">One row per right.</param>
public sealed record RightMatrixGroupDto(string ModuleId, string ModuleName, IReadOnlyList<RightMatrixRowDto> Rows);

/// <summary>A right and what every role says about it.</summary>
/// <param name="Right">The right.</param>
/// <param name="Cells">One cell per role, in the order of <see cref="RightMatrixDto.Roles"/>.</param>
public sealed record RightMatrixRowDto(RightDto Right, IReadOnlyList<RightMatrixCellDto> Cells);

/// <summary>Whether a role has a right.</summary>
/// <param name="RoleId">The role.</param>
/// <param name="Granted">Whether it has it.</param>
/// <param name="IsDefault">Whether that is the default (always true for a role of the company's own: it has no default).</param>
public sealed record RightMatrixCellDto(Guid RoleId, bool Granted, bool IsDefault);

/// <summary>The events of roles, persons and keys (K-04).</summary>
public static class RightEvents
{
    /// <summary>A role was created or changed, its rights included: <see cref="RoleEvent"/>.</summary>
    public const string RoleSaved = "kernel.role.saved";

    /// <summary>A role was deleted: <see cref="RoleEvent"/>.</summary>
    public const string RoleDeleted = "kernel.role.deleted";

    /// <summary>The roles of a person in the company changed: <see cref="PersonRolesEvent"/>.</summary>
    public const string PersonRolesChanged = "kernel.person.roles-changed";

    /// <summary>A key of another program was created: <see cref="ApiKeyEvent"/>.</summary>
    public const string ApiKeyCreated = "kernel.apikey.created";

    /// <summary>A key of another program was revoked: <see cref="ApiKeyEvent"/>.</summary>
    public const string ApiKeyRevoked = "kernel.apikey.revoked";

    /// <summary>The version of the payloads.</summary>
    public const int Version = 1;
}

/// <summary>The payload of the events of a role.</summary>
/// <param name="Id">The role.</param>
/// <param name="Key">Its key.</param>
/// <param name="Name">Its name.</param>
/// <param name="Rights">The rights it has now (empty when deleted).</param>
public sealed record RoleEvent(Guid Id, string Key, string Name, IReadOnlyList<string> Rights);

/// <summary>The payload of <see cref="RightEvents.PersonRolesChanged"/>.</summary>
/// <param name="PersonId">The person.</param>
/// <param name="Roles">The keys of the roles it has now in the company.</param>
public sealed record PersonRolesEvent(long PersonId, IReadOnlyList<string> Roles);

/// <summary>The payload of the events of a key (never the key itself).</summary>
/// <param name="Id">The key.</param>
/// <param name="Name">Its name.</param>
/// <param name="Prefix">Its beginning.</param>
/// <param name="Rights">Its rights.</param>
public sealed record ApiKeyEvent(Guid Id, string Name, string Prefix, IReadOnlyList<string> Rights);

/// <summary>A key of another program (never the key itself; only its beginning).</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Prefix">Its first twelve characters, to tell keys apart.</param>
/// <param name="Rights">Its rights.</param>
/// <param name="CreateDate">When it was created (UTC).</param>
/// <param name="ExpiresDate">When it stops working (UTC); null for never.</param>
/// <param name="RevokedDate">When it was revoked (UTC); null while it is not.</param>
/// <param name="LastUsedDate">When it was last used (UTC, to the minute); null for never.</param>
/// <param name="IsActive">Neither revoked nor expired.</param>
public sealed record ApiKeyDto(
    Guid Id,
    string Name,
    string Prefix,
    IReadOnlyList<string> Rights,
    DateTime CreateDate,
    DateTime? ExpiresDate,
    DateTime? RevokedDate,
    DateTime? LastUsedDate,
    bool IsActive);

/// <summary>A new key of another program.</summary>
/// <param name="Name">Its name (required, at most 100 characters).</param>
/// <param name="Rights">Its rights: at most those of the one who creates it.</param>
/// <param name="ExpiresDate">When it stops working (UTC); null for never.</param>
public sealed record ApiKeyInput(string? Name, IReadOnlyList<string>? Rights, DateTime? ExpiresDate = null);

/// <summary>A key just created: the only time the key itself is there.</summary>
/// <param name="Key">The key as lists show it.</param>
/// <param name="Secret">The key itself (<c>mbk_…</c>); shown once, never stored.</param>
public sealed record ApiKeyCreatedDto(ApiKeyDto Key, string Secret);
