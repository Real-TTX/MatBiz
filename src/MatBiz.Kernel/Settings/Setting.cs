using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Settings;

/// <summary>
/// A stored value of a setting, table <c>kernel.Setting</c>: one row per company (none for the installation), module and key. A value that is
/// taken back keeps its row with <see cref="Value"/> null, so the revisions of a level only ever grow. Not a <see cref="CompanyEntity"/>: the
/// company may be empty, and the query filter of the companies does not apply; <see cref="SettingsStore"/> filters by hand. Never in the audit
/// log (a secret would land there) and never in the change log (clients do not sync settings): the service writes <c>settings.changed</c>
/// with the names of the keys instead.
/// </summary>
internal sealed class Setting : BizEntity, INotAudited, INotInChangeLog
{
    /// <summary>The longest id of a module.</summary>
    public const int ModuleIdLength = 40;

    /// <summary>The longest key.</summary>
    public const int KeyLength = 80;

    /// <summary>The company; null for the value of the installation.</summary>
    public long? CompanyId { get; set; }

    public string ModuleId { get; set; } = string.Empty;

    public string Key { get; set; } = string.Empty;

    /// <summary>The value; a secret encrypted (<see cref="Security.ISecretProtector"/>); null when there is none (any more).</summary>
    public string? Value { get; set; }

    public bool IsSecret { get; set; }
}

internal sealed class SettingConfiguration : IEntityTypeConfiguration<Setting>
{
    public void Configure(EntityTypeBuilder<Setting> builder)
    {
        // one row per level, module and key, also for the installation (a null company counts as one value)
        builder.HasIndex(x => new { x.CompanyId, x.ModuleId, x.Key }).IsUnique().AreNullsDistinct(false);
        builder.Property(x => x.ModuleId).HasMaxLength(Setting.ModuleIdLength);
        builder.Property(x => x.Key).HasMaxLength(Setting.KeyLength);
        builder.Property(x => x.Value).HasColumnType("text");
    }
}
