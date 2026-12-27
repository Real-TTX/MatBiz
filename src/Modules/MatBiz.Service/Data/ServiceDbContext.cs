using MatBiz.Domain.Service;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Service.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Service.Data;

/// <summary>The database of the module, schema <c>service</c>: installations, service orders with their hours and material, and what of them the stock follows.</summary>
internal sealed class ServiceDbContext(DbContextOptions<ServiceDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "service";

    /// <summary>The index that lets an installation have one open maintenance.</summary>
    public const string MaintenanceIndex = "IX_ServiceOrder_OpenMaintenance";

    private const string Alive = "\"UpdateState\" <> 0";

    public override string Schema => SchemaName;

    public DbSet<Asset> Asset => Set<Asset>();

    public DbSet<ServiceOrder> ServiceOrder => Set<ServiceOrder>();

    public DbSet<ServiceOrderItem> ServiceOrderItem => Set<ServiceOrderItem>();

    public DbSet<OrderCompletion> OrderCompletion => Set<OrderCompletion>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Asset>(e =>
        {
            e.HasCustomValues(filterable: true);
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique().HasFilter(Alive);
            e.HasIndex(x => new { x.CompanyId, x.NextMaintenance });
            e.HasIndex(x => new { x.CompanyId, x.ContactId });
            e.Property(x => x.Number).HasMaxLength(Models.Asset.NumberLength);
            e.Property(x => x.Name).HasMaxLength(Models.Asset.NameLength);
            e.Property(x => x.SerialNumber).HasMaxLength(Models.Asset.SerialLength);
            e.Property(x => x.ContactName).HasMaxLength(500);
            e.Property(x => x.Location).HasMaxLength(Models.Asset.LocationLength);
            e.Property(x => x.Notes).HasMaxLength(Models.Asset.TextLength);
        });
        modelBuilder.Entity<ServiceOrder>(e =>
        {
            e.HasCustomValues(filterable: true);
            e.HasOne(x => x.Asset).WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique().HasFilter(Alive);

            // one open maintenance per installation: two people who plan at once get one order
            e.HasIndex(x => x.AssetId).IsUnique().HasDatabaseName(MaintenanceIndex)
                .HasFilter($"\"Kind\" = '{nameof(ServiceOrderKind.Maintenance)}' AND \"Status\" IN ('{nameof(ServiceOrderStatus.New)}', '{nameof(ServiceOrderStatus.Scheduled)}', '{nameof(ServiceOrderStatus.InProgress)}') AND {Alive}");
            e.HasIndex(x => new { x.CompanyId, x.AssetId });
            e.HasIndex(x => new { x.CompanyId, x.Status, x.ScheduledDate });
            e.HasIndex(x => new { x.CompanyId, x.ContactId });
            e.HasIndex(x => new { x.CompanyId, x.InvoiceId });
            e.Property(x => x.Number).HasMaxLength(Models.ServiceOrder.NumberLength);
            e.Property(x => x.Title).HasMaxLength(Models.ServiceOrder.TitleLength);
            e.Property(x => x.ContactName).HasMaxLength(500);
            e.Property(x => x.Description).HasMaxLength(Models.ServiceOrder.TextLength);
            e.Property(x => x.Resolution).HasMaxLength(Models.ServiceOrder.TextLength);
            e.Property(x => x.InvoiceNumber).HasMaxLength(100);
        });
        modelBuilder.Entity<ServiceOrderItem>(e =>
        {
            e.HasOne(x => x.Order).WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.OrderId, x.WorkDate });
            e.Property(x => x.Description).HasMaxLength(Models.ServiceOrderItem.DescriptionLength);
            e.Property(x => x.PersonName).HasMaxLength(Models.ServiceOrderItem.NameLength);
            e.Property(x => x.Unit).HasMaxLength(Models.ServiceOrderItem.UnitLength);
            e.Property(x => x.RateClass).HasMaxLength(40);
            e.Property(x => x.Quantity).HasColumnType("numeric(12,2)");
            // four places like the prices of articles and of the lines of an invoice: a screw may cost less than a cent
            e.Property(x => x.UnitPrice).HasColumnType("numeric(14,4)");
        });
        modelBuilder.Entity<OrderCompletion>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.OrderAppId });
            e.Property(x => x.OrderNumber).HasMaxLength(Models.ServiceOrder.NumberLength);
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Service --startup-project src/Modules/MatBiz.Service
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class ServiceDesignTimeFactory : BizDesignTimeFactory<ServiceDbContext>;
