using MatBiz.Kernel.Data;
using MatBiz.Production.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Production.Data;

/// <summary>The database of the module, schema <c>production</c>: bills of materials, orders, what they need and what was made.</summary>
internal sealed class ProductionDbContext(DbContextOptions<ProductionDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "production";

    private const string QuantityType = "numeric(14,3)";

    private const string Living = "\"UpdateState\" <> 0";

    public override string Schema => SchemaName;

    public DbSet<Bom> Bom => Set<Bom>();

    public DbSet<BomLine> BomLine => Set<BomLine>();

    public DbSet<ProductionOrder> ProductionOrder => Set<ProductionOrder>();

    public DbSet<OrderComponent> OrderComponent => Set<OrderComponent>();

    public DbSet<ProductionOutput> ProductionOutput => Set<ProductionOutput>();

    public DbSet<OutputComponent> OutputComponent => Set<OutputComponent>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Bom>(e =>
        {
            // a deleted bill lets the article have a new one
            e.HasIndex(x => new { x.CompanyId, x.ItemId }).IsUnique().HasFilter(Living);
            e.Property(x => x.Notes).HasMaxLength(Models.Bom.NotesLength);
        });
        modelBuilder.Entity<BomLine>(e =>
        {
            e.HasOne(x => x.Bom).WithMany(x => x.Lines).HasForeignKey(x => x.BomId).OnDelete(DeleteBehavior.ClientCascade);
            e.HasIndex(x => new { x.BomId, x.ComponentId }).IsUnique().HasFilter(Living);
            e.HasIndex(x => new { x.CompanyId, x.ComponentId });
            e.Property(x => x.Quantity).HasColumnType(QuantityType);
        });
        modelBuilder.Entity<ProductionOrder>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status, x.DueDate });
            e.HasIndex(x => new { x.CompanyId, x.ItemId });
            e.Property(x => x.Number).HasMaxLength(Models.ProductionOrder.NumberLength);
            e.Property(x => x.ItemNumber).HasMaxLength(Models.ProductionOrder.ItemNumberLength);
            e.Property(x => x.ItemName).HasMaxLength(Models.ProductionOrder.ItemNameLength);
            e.Property(x => x.Unit).HasMaxLength(Models.ProductionOrder.UnitLength);
            e.Property(x => x.Notes).HasMaxLength(Models.ProductionOrder.NotesLength);
            e.Property(x => x.CancelReason).HasMaxLength(Models.ProductionOrder.ReasonLength);
            e.Property(x => x.Quantity).HasColumnType(QuantityType);
            e.Property(x => x.CompletedQuantity).HasColumnType(QuantityType);
            e.Ignore(x => x.IsOpen);
        });
        modelBuilder.Entity<OrderComponent>(e =>
        {
            e.HasOne(x => x.Order).WithMany(x => x.Components).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.ClientCascade);
            e.HasIndex(x => new { x.OrderId, x.ComponentId }).IsUnique().HasFilter(Living);
            e.Property(x => x.ComponentNumber).HasMaxLength(Models.ProductionOrder.ItemNumberLength);
            e.Property(x => x.ComponentName).HasMaxLength(Models.ProductionOrder.ItemNameLength);
            e.Property(x => x.Unit).HasMaxLength(Models.ProductionOrder.UnitLength);
            e.Property(x => x.PerUnit).HasColumnType(QuantityType);
            e.Property(x => x.Quantity).HasColumnType(QuantityType);
            e.Property(x => x.ActualQuantity).HasColumnType(QuantityType);
        });
        modelBuilder.Entity<ProductionOutput>(e =>
        {
            e.HasOne(x => x.Order).WithMany(x => x.Outputs).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);

            // what the stock still has to do
            e.HasIndex(x => x.CompanyId, "IX_ProductionOutput_Waiting")
                .HasFilter("\"BooksStock\" AND ((\"ReversedDate\" IS NULL AND \"BookedDate\" IS NULL) OR (\"ReversedDate\" IS NOT NULL AND \"ReversalBookedDate\" IS NULL))");
            e.Property(x => x.Quantity).HasColumnType(QuantityType);
            e.Property(x => x.UnitCost).HasColumnType("numeric(18,6)");
            e.Property(x => x.ReverseReason).HasMaxLength(Models.ProductionOrder.ReasonLength);
            e.Property(x => x.Extensions).HasColumnType("jsonb");
            e.Ignore(x => x.IsWaiting);
        });
        modelBuilder.Entity<OutputComponent>(e =>
        {
            e.HasOne(x => x.Output).WithMany(x => x.Consumed).HasForeignKey(x => x.OutputId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.OrderComponent).WithMany().HasForeignKey(x => x.OrderComponentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.OutputId, x.OrderComponentId }).IsUnique();
            e.Property(x => x.Quantity).HasColumnType(QuantityType);
            e.Property(x => x.Extensions).HasColumnType("jsonb");
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Production --startup-project src/Modules/MatBiz.Production
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class ProductionDesignTimeFactory : BizDesignTimeFactory<ProductionDbContext>;
