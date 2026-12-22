using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Home;

/// <summary>
/// A line of the layout of "Heute" of a company (table <c>kernel.HomeTile</c>, K-18): where a tile stands and whether it is hidden. A line of a
/// tile that is gone, or whose module is off, is passed over, not deleted. Clients never sync it.
/// </summary>
internal sealed class HomeTile : CompanyEntity, INotInChangeLog
{
    /// <summary>The longest id of a tile.</summary>
    public const int TileIdLength = 100;

    /// <summary>The id of the tile (<c>invoicing.receivables</c>).</summary>
    public string TileId { get; set; } = string.Empty;

    /// <summary>Its place: smaller first.</summary>
    public int SortOrder { get; set; }

    /// <summary>Not shown in this company.</summary>
    public bool Hidden { get; set; }
}

internal sealed class HomeTileConfiguration : IEntityTypeConfiguration<HomeTile>
{
    public void Configure(EntityTypeBuilder<HomeTile> builder)
    {
        builder.Property(x => x.TileId).HasMaxLength(HomeTile.TileIdLength);
        builder.HasIndex(x => new { x.CompanyId, x.TileId }).IsUnique().HasFilter("\"UpdateState\" <> 0");
    }
}
