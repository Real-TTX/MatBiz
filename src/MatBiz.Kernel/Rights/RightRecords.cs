using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Rights;

/// <summary>
/// A role of a company, table <c>kernel.Role</c> (K-04). A default role (<see cref="IsStandard"/>, <see cref="Level"/> set) has every right
/// up to its level and the differences of <see cref="RoleRight"/>; a role of the company's own has exactly the rights of its rows.
/// </summary>
internal sealed class Role : CompanyEntity
{
    public const int KeyLength = 60;

    public const int NameLength = 100;

    public const int DescriptionLength = 500;

    /// <summary>Unique in the company among the roles that are not deleted.</summary>
    public string Key { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>The level of a default role; null for a role of the company's own.</summary>
    public RightLevel? Level { get; set; }

    public bool IsStandard { get; set; }

    public int SortOrder { get; set; }
}

/// <summary>A right of a role, table <c>kernel.RoleRight</c>: for a default role only where it differs from the default.</summary>
internal sealed class RoleRight : CompanyEntity
{
    /// <summary>The role (<c>Role.Id</c>).</summary>
    public long RoleId { get; set; }

    /// <summary>The right (<c>module.right</c>).</summary>
    public string Right { get; set; } = string.Empty;

    /// <summary>Given (true) or taken (false; only a default role has such rows).</summary>
    public bool IsGranted { get; set; }
}

/// <summary>That a person has a role, table <c>kernel.RoleMember</c>; the person is an account of the host (a number without a foreign key).</summary>
internal sealed class RoleMember : CompanyEntity
{
    /// <summary>The role (<c>Role.Id</c>).</summary>
    public long RoleId { get; set; }

    /// <summary>The person.</summary>
    public long PersonId { get; set; }
}

/// <summary>
/// A key of another program, table <c>kernel.ApiKey</c> (port of generation 2): only the SHA-256 of the key and its beginning are kept. A key is
/// never deleted, only revoked. Clients never sync keys, so it stays out of the change log; its last use is written without the audit.
/// </summary>
internal sealed class ApiKey : CompanyEntity, INotInChangeLog
{
    public const int NameLength = 100;

    public const int PrefixLength = 12;

    public string Name { get; set; } = string.Empty;

    /// <summary>The first <see cref="PrefixLength"/> characters of the key.</summary>
    public string Prefix { get; set; } = string.Empty;

    /// <summary>The SHA-256 of the key, lower case hex.</summary>
    [NoAudit]
    public string KeyHash { get; set; } = string.Empty;

    /// <summary>The rights as a JSON array of keys.</summary>
    public string Rights { get; set; } = "[]";

    public DateTime? ExpiresDate { get; set; }

    public DateTime? RevokedDate { get; set; }

    public DateTime? LastUsedDate { get; set; }
}

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.Key }).IsUnique().HasFilter("\"UpdateState\" <> 0");
        builder.Property(x => x.Key).HasMaxLength(Role.KeyLength);
        builder.Property(x => x.Name).HasMaxLength(Role.NameLength);
        builder.Property(x => x.Description).HasMaxLength(Role.DescriptionLength);
    }
}

internal sealed class RoleRightConfiguration : IEntityTypeConfiguration<RoleRight>
{
    public void Configure(EntityTypeBuilder<RoleRight> builder)
    {
        builder.HasIndex(x => new { x.RoleId, x.Right }).IsUnique().HasFilter("\"UpdateState\" <> 0");
        builder.Property(x => x.Right).HasMaxLength(Contracts.Rights.RightKey.MaxLength);
    }
}

internal sealed class RoleMemberConfiguration : IEntityTypeConfiguration<RoleMember>
{
    public void Configure(EntityTypeBuilder<RoleMember> builder)
    {
        builder.HasIndex(x => new { x.RoleId, x.PersonId }).IsUnique().HasFilter("\"UpdateState\" <> 0");
        builder.HasIndex(x => new { x.CompanyId, x.PersonId });
    }
}

internal sealed class ApiKeyConfiguration : IEntityTypeConfiguration<ApiKey>
{
    public void Configure(EntityTypeBuilder<ApiKey> builder)
    {
        builder.HasIndex(x => x.KeyHash).IsUnique();
        builder.Property(x => x.Name).HasMaxLength(ApiKey.NameLength);
        builder.Property(x => x.Prefix).HasMaxLength(ApiKey.PrefixLength);
        builder.Property(x => x.KeyHash).HasMaxLength(64);
        builder.Property(x => x.Rights).HasColumnType("jsonb");
    }
}
