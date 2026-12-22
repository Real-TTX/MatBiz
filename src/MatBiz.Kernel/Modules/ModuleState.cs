using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Modules;

/// <summary>
/// Whether a module is on in a company, table <c>kernel.ModuleState</c>: one row per company and module, written by switching
/// (<see cref="ModuleSwitchService"/>) and by <see cref="ModuleDefaults"/>; a row is never deleted. Without a row a core module is on and an
/// extension off.
/// </summary>
internal sealed class ModuleState : CompanyEntity
{
    /// <summary>The longest id of a module.</summary>
    public const int ModuleIdLength = 40;

    public string ModuleId { get; set; } = string.Empty;

    public bool IsEnabled { get; set; }

    /// <summary>When it was last switched on (UTC); null when it never was.</summary>
    public DateTime? EnabledDate { get; set; }

    /// <summary>When it was last switched off (UTC).</summary>
    public DateTime? DisabledDate { get; set; }
}

internal sealed class ModuleStateConfiguration : IEntityTypeConfiguration<ModuleState>
{
    public void Configure(EntityTypeBuilder<ModuleState> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.ModuleId }).IsUnique();
        builder.Property(x => x.ModuleId).HasMaxLength(ModuleState.ModuleIdLength);
    }
}
