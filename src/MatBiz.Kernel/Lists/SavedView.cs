using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Lists;

/// <summary>
/// A saved view of a list, table <c>kernel.SavedView</c>: search, filters, sort and columns of one person in one company under a name. It is the
/// person's own state of a page: no audit log, no change log (clients do not sync it).
/// </summary>
internal sealed class SavedView : CompanyEntity, INotAudited, INotInChangeLog
{
    public const int ListIdLength = 80;

    public const int NameLength = 80;

    /// <summary>The person the view belongs to.</summary>
    public long OwnerId { get; set; }

    public string ListId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>Search, filters and sort as names of the address (<c>{"q": "…", "status": "open", "sort": "name", "dir": "desc"}</c>), <c>jsonb</c>.</summary>
    public string Query { get; set; } = "{}";

    /// <summary>The columns in their order; empty for the list's default.</summary>
    public List<string> Columns { get; set; } = [];

    public bool IsDefault { get; set; }

    public int SortOrder { get; set; }
}

internal sealed class SavedViewConfiguration : IEntityTypeConfiguration<SavedView>
{
    public void Configure(EntityTypeBuilder<SavedView> builder)
    {
        builder.Property(x => x.ListId).HasMaxLength(SavedView.ListIdLength);
        builder.Property(x => x.Name).HasMaxLength(SavedView.NameLength);
        builder.Property(x => x.Query).HasColumnType("jsonb");
        builder.Property(x => x.Columns).HasColumnType("text[]");
        builder.HasIndex(x => new { x.CompanyId, x.OwnerId, x.ListId, x.Name }).IsUnique().HasFilter("\"UpdateState\" <> 0");

        // at most one default view per person and list
        builder.HasIndex(x => new { x.CompanyId, x.OwnerId, x.ListId })
            .IsUnique()
            .HasFilter("\"IsDefault\" AND \"UpdateState\" <> 0")
            .HasDatabaseName("IX_SavedView_Default");
    }
}
