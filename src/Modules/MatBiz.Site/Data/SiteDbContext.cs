using MatBiz.Domain.Site;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Site.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Site.Data;

/// <summary>The database of the module, schema <c>site</c>: construction sites with their orders, the sheets of measurements, and which invoices were made for them.</summary>
internal sealed class SiteDbContext(DbContextOptions<SiteDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "site";

    private const string Alive = "\"UpdateState\" <> 0";

    public override string Schema => SchemaName;

    public DbSet<BuildingSite> BuildingSite => Set<BuildingSite>();

    public DbSet<SiteOrder> SiteOrder => Set<SiteOrder>();

    public DbSet<Measurement> Measurement => Set<Measurement>();

    public DbSet<MeasurementLine> MeasurementLine => Set<MeasurementLine>();

    public DbSet<LineProgress> LineProgress => Set<LineProgress>();

    public DbSet<SiteInvoice> SiteInvoice => Set<SiteInvoice>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BuildingSite>(e =>
        {
            e.HasCustomValues(filterable: true);
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique().HasFilter(Alive);
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasIndex(x => new { x.CompanyId, x.ContactId });
            e.Property(x => x.Number).HasMaxLength(Models.BuildingSite.NumberLength);
            e.Property(x => x.Name).HasMaxLength(Models.BuildingSite.NameLength);
            e.Property(x => x.ContactName).HasMaxLength(500);
            e.Property(x => x.Street).HasMaxLength(Models.BuildingSite.StreetLength);
            e.Property(x => x.PostalCode).HasMaxLength(Models.BuildingSite.PostalCodeLength);
            e.Property(x => x.City).HasMaxLength(Models.BuildingSite.CityLength);
            e.Property(x => x.Notes).HasMaxLength(Models.BuildingSite.TextLength);
            e.Property(x => x.RetentionPercent).HasColumnType("numeric(5,2)");
        });
        modelBuilder.Entity<SiteOrder>(e =>
        {
            e.HasOne(x => x.Site).WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);

            // an order belongs to one site: two people who add it at once do not get two
            e.HasIndex(x => new { x.CompanyId, x.OrderId }).IsUnique().HasFilter(Alive);
            e.HasIndex(x => x.SiteId);
        });
        modelBuilder.Entity<Measurement>(e =>
        {
            e.HasOne(x => x.Site).WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Invoice).WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.SiteId, x.MeasureDate });
            e.Property(x => x.Title).HasMaxLength(Models.Measurement.TitleLength);
            e.Property(x => x.PersonName).HasMaxLength(Models.Measurement.PersonLength);
            e.Property(x => x.Notes).HasMaxLength(Models.Measurement.TextLength);
        });
        modelBuilder.Entity<MeasurementLine>(e =>
        {
            e.HasOne(x => x.Measurement).WithMany().HasForeignKey(x => x.MeasurementId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.MeasurementId);
            e.HasIndex(x => new { x.CompanyId, x.OrderLineId });
            e.Property(x => x.Description).HasMaxLength(Models.MeasurementLine.DescriptionLength);
            e.Property(x => x.Location).HasMaxLength(Models.MeasurementLine.LocationLength);
            e.Property(x => x.Formula).HasMaxLength(MeasureExpression.MaxLength);
            e.Property(x => x.Unit).HasMaxLength(Models.MeasurementLine.UnitLength);
            e.Property(x => x.Quantity).HasColumnType("numeric(14,3)");

            // four places like the lines of an invoice
            e.Property(x => x.UnitPrice).HasColumnType("numeric(14,4)");
        });
        modelBuilder.Entity<LineProgress>(e =>
        {
            e.HasOne(x => x.Site).WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Invoice).WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.SiteId, x.OrderLineId }).IsUnique().HasFilter(Alive);
            e.Property(x => x.Percent).HasColumnType("numeric(5,2)");
        });
        modelBuilder.Entity<SiteInvoice>(e =>
        {
            e.HasOne(x => x.Site).WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);

            // one draft at a time, and one final invoice that counts
            e.HasIndex(x => x.SiteId).IsUnique().HasDatabaseName("IX_SiteInvoice_Draft").HasFilter($"\"Status\" = '{nameof(SiteInvoiceStatus.Draft)}' AND {Alive}");
            e.HasIndex(x => new { x.SiteId, x.Kind }).IsUnique().HasDatabaseName("IX_SiteInvoice_Final")
                .HasFilter($"\"Kind\" = '{nameof(SiteInvoiceKind.Final)}' AND \"Status\" <> '{nameof(SiteInvoiceStatus.Cancelled)}' AND {Alive}");
            e.HasIndex(x => new { x.CompanyId, x.DocumentId }).IsUnique().HasFilter(Alive);
            e.Property(x => x.RetentionPercent).HasColumnType("numeric(5,2)");
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Site --startup-project src/Modules/MatBiz.Site
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class SiteDesignTimeFactory : BizDesignTimeFactory<SiteDbContext>;
