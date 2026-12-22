using MatBiz.Items.Models;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Items.Data;

/// <summary>The database of the module <c>items</c>, schema <c>items</c>: items, their further prices and pictures, the categories.</summary>
internal sealed class ItemsDbContext(DbContextOptions<ItemsDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "items";

    public override string Schema => SchemaName;

    public DbSet<Item> Item => Set<Item>();

    public DbSet<ItemPrice> ItemPrice => Set<ItemPrice>();

    public DbSet<ItemCategory> ItemCategory => Set<ItemCategory>();

    public DbSet<ItemImage> ItemImage => Set<ItemImage>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Item>(e =>
        {
            // unique per company, deleted items included: their numbers stand on old documents
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Name });
            e.HasIndex(x => new { x.CompanyId, x.Gtin });
            e.HasIndex(x => x.ParentId);
            e.HasIndex(x => x.CategoryId);
            e.Property(x => x.Number).HasMaxLength(Models.Item.NumberLength);
            e.Property(x => x.Name).HasMaxLength(Models.Item.NameLength);
            e.Property(x => x.ShortDescription).HasMaxLength(Models.Item.ShortLength);
            e.Property(x => x.Description).HasMaxLength(Models.Item.DescriptionLength);
            e.Property(x => x.Unit).HasMaxLength(Models.Item.UnitLength);
            e.Property(x => x.RateClass).HasMaxLength(40);
            e.Property(x => x.Gtin).HasMaxLength(14);
            e.Property(x => x.SalesPrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.PurchasePrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.WeightKg).HasColumnType("numeric(14,3)");
            e.Property(x => x.LengthCm).HasColumnType("numeric(10,2)");
            e.Property(x => x.WidthCm).HasColumnType("numeric(10,2)");
            e.Property(x => x.HeightCm).HasColumnType("numeric(10,2)");
            e.Property(x => x.PackagingUnit).HasColumnType("numeric(14,3)");
            e.Property(x => x.Manufacturer).HasMaxLength(Models.Item.TextLength);
            e.Property(x => x.ManufacturerNumber).HasMaxLength(Models.Item.MpnLength);
            e.Property(x => x.CustomsTariff).HasMaxLength(11);
            e.Property(x => x.CountryOfOrigin).HasMaxLength(2);
            e.Property(x => x.Remarks).HasMaxLength(Models.Item.RemarksLength);
            e.Property(x => x.VariantOptions).HasColumnType("jsonb");
            e.Property(x => x.VariantValues).HasColumnType("jsonb");
            e.HasCustomValues();
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ItemPrice>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemId });
            e.Property(x => x.MinQuantity).HasColumnType("numeric(14,3)");
            e.Property(x => x.Price).HasColumnType("numeric(18,4)");
            e.Property(x => x.PriceGroup).HasMaxLength(60);
            e.HasOne(x => x.Item).WithMany(x => x.Prices).HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ItemImage>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemId });
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.ContentType).HasMaxLength(50);
            e.Property(x => x.AltText).HasMaxLength(Models.ItemImage.AltLength);
            e.HasOne(x => x.Item).WithMany(x => x.Images).HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ItemCategory>(e =>
        {
            // unique among its siblings, the roots (no parent) among themselves; deleted ones free their name
            e.HasIndex(x => new { x.CompanyId, x.ParentId, x.Name }).IsUnique().AreNullsDistinct(false).HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.Name).HasMaxLength(Models.ItemCategory.NameLength);
            e.Property(x => x.Description).HasMaxLength(Models.ItemCategory.DescriptionLength);
            e.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Items --startup-project src/Modules/MatBiz.Items
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class ItemsDesignTimeFactory : BizDesignTimeFactory<ItemsDbContext>;
