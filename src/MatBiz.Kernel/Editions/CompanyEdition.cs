using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Editions;

/// <summary>
/// The industry of a company, table <c>kernel.CompanyEdition</c>: one row per company, written when an industry (or "own choice") is applied
/// (<see cref="EditionService"/>). Its terms and its order of the areas hold while the row names it.
/// </summary>
internal sealed class CompanyEdition : CompanyEntity
{
    /// <summary>The id of the industry; empty for "own choice".</summary>
    public string EditionId { get; set; } = string.Empty;

    /// <summary>The version of the file that was applied.</summary>
    public int EditionVersion { get; set; }

    /// <summary>When it was applied (UTC).</summary>
    public DateTime AppliedDate { get; set; }

    /// <summary>The person who applied it; null for the system.</summary>
    public long? AppliedById { get; set; }
}

internal sealed class CompanyEditionConfiguration : IEntityTypeConfiguration<CompanyEdition>
{
    public void Configure(EntityTypeBuilder<CompanyEdition> builder)
    {
        builder.HasIndex(x => x.CompanyId).IsUnique();
        builder.Property(x => x.EditionId).HasMaxLength(EditionRules.IdLength);
    }
}
