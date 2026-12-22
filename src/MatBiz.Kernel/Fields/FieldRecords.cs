using MatBiz.Contracts.Fields;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Fields;

/// <summary>
/// A value of a value list in a company, table <c>kernel.LookupEntry</c>: the lists of the modules (laid out from their defaults on first use)
/// and the company's own lists. Never deleted, only switched off: records keep its key.
/// </summary>
internal sealed class LookupEntry : CompanyEntity
{
    public const int ListKeyLength = 100;

    public const int KeyLength = 60;

    public const int LabelLength = 200;

    public const int ColorLength = 7;

    public string ListKey { get; set; } = string.Empty;

    public string Key { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public int SortOrder { get; set; }

    public bool Active { get; set; } = true;

    public string? Color { get; set; }
}

/// <summary>An own value list of a company (<c>custom.…</c>), table <c>kernel.LookupList</c>: its name; the lists of the modules have none here.</summary>
internal sealed class LookupList : CompanyEntity
{
    /// <summary>The prefix of the key of an own list.</summary>
    public const string OwnPrefix = "custom.";

    public string Key { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;
}

/// <summary>A custom field of a kind of record in a company, table <c>kernel.CustomField</c>. Key and kind are fixed once it exists.</summary>
internal sealed class CustomField : CompanyEntity
{
    public const int KeyLength = 60;

    public const int LabelLength = 200;

    public const int SectionLength = 100;

    public const int HintLength = 300;

    public string RecordType { get; set; } = string.Empty;

    public string Key { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public CustomFieldType Type { get; set; }

    public string? Section { get; set; }

    public int SortOrder { get; set; }

    public bool Required { get; set; }

    public string? LookupKey { get; set; }

    public string? ReferenceType { get; set; }

    public string? Hint { get; set; }

    public bool Active { get; set; } = true;
}

internal sealed class LookupEntryConfiguration : IEntityTypeConfiguration<LookupEntry>
{
    public void Configure(EntityTypeBuilder<LookupEntry> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.ListKey, x.Key }).IsUnique();
        builder.Property(x => x.ListKey).HasMaxLength(LookupEntry.ListKeyLength);
        builder.Property(x => x.Key).HasMaxLength(LookupEntry.KeyLength);
        builder.Property(x => x.Label).HasMaxLength(LookupEntry.LabelLength);
        builder.Property(x => x.Color).HasMaxLength(LookupEntry.ColorLength);
    }
}

internal sealed class LookupListConfiguration : IEntityTypeConfiguration<LookupList>
{
    public void Configure(EntityTypeBuilder<LookupList> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.Key }).IsUnique();
        builder.Property(x => x.Key).HasMaxLength(LookupEntry.ListKeyLength);
        builder.Property(x => x.Label).HasMaxLength(LookupEntry.LabelLength);
    }
}

internal sealed class CustomFieldConfiguration : IEntityTypeConfiguration<CustomField>
{
    public void Configure(EntityTypeBuilder<CustomField> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.RecordType, x.Key }).IsUnique();
        builder.Property(x => x.RecordType).HasMaxLength(AuditLog.TypeLength);
        builder.Property(x => x.Key).HasMaxLength(CustomField.KeyLength);
        builder.Property(x => x.Label).HasMaxLength(CustomField.LabelLength);
        builder.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Section).HasMaxLength(CustomField.SectionLength);
        builder.Property(x => x.LookupKey).HasMaxLength(LookupEntry.ListKeyLength);
        builder.Property(x => x.ReferenceType).HasMaxLength(AuditLog.TypeLength);
        builder.Property(x => x.Hint).HasMaxLength(CustomField.HintLength);
    }
}
