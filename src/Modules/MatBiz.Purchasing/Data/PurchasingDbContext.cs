using MatBiz.Kernel.Data;
using MatBiz.Purchasing.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Purchasing.Data;

/// <summary>
/// The database of the module <c>purchasing</c>, schema <c>purchasing</c>: what items cost at suppliers, what the company knows of a supplier, and what belongs
/// to the invoices of suppliers (W-04: their files, what they bill of orders, what is paid). Orders, goods receipts and invoices themselves are documents of the
/// core and not here.
/// </summary>
internal sealed class PurchasingDbContext(DbContextOptions<PurchasingDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "purchasing";

    public override string Schema => SchemaName;

    public DbSet<SupplierCondition> SupplierCondition => Set<SupplierCondition>();

    public DbSet<SupplierProfile> SupplierProfile => Set<SupplierProfile>();

    public DbSet<InvoiceImport> InvoiceImport => Set<InvoiceImport>();

    public DbSet<SupplierInvoice> SupplierInvoice => Set<SupplierInvoice>();

    public DbSet<InvoiceLineMatch> InvoiceLineMatch => Set<InvoiceLineMatch>();

    public DbSet<InvoiceCheck> InvoiceCheck => Set<InvoiceCheck>();

    public DbSet<InvoicePayment> InvoicePayment => Set<InvoicePayment>();

    /// <summary>The index that keeps the number of a supplier from being approved twice.</summary>
    internal const string NumberIndex = "IX_SupplierInvoice_Number";

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SupplierCondition>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.SupplierId, x.ItemId }).IsUnique().HasFilter("\"UpdateState\" <> 0");

            // one preferred supplier of an item, whatever two saves at once do
            e.HasIndex(x => new { x.CompanyId, x.ItemId }, "IX_SupplierCondition_Preferred").IsUnique().HasFilter("\"IsPreferred\" AND \"UpdateState\" <> 0");
            e.HasIndex(x => new { x.CompanyId, x.ItemId });
            e.Property(x => x.SupplierSku).HasMaxLength(Models.SupplierCondition.SkuLength);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Price).HasColumnType("numeric(18,4)");
            e.Property(x => x.MinQuantity).HasColumnType("numeric(14,3)");
        });
        modelBuilder.Entity<SupplierProfile>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.SupplierId }).IsUnique();
            e.Property(x => x.CustomerAccount).HasMaxLength(Models.SupplierProfile.AccountLength);
            e.Property(x => x.BlockReason).HasMaxLength(Models.SupplierProfile.ReasonLength);
        });
        modelBuilder.Entity<InvoiceImport>(e =>
        {
            // one living document per file, whatever two uploads at once do
            e.HasIndex(x => new { x.CompanyId, x.Hash }).IsUnique().HasFilter("NOT \"Released\"");
            e.HasIndex(x => new { x.CompanyId, x.DocumentAppId }).IsUnique();
            e.Property(x => x.Hash).HasMaxLength(Models.InvoiceImport.HashLength);
            e.Property(x => x.FileName).HasMaxLength(Models.InvoiceImport.NameLength);
            e.Property(x => x.Source).HasMaxLength(20);
            e.Property(x => x.SupplierBy).HasMaxLength(20);
            e.Property(x => x.RecognizerMessage).HasMaxLength(Models.InvoiceImport.MessageLength);
            e.Property(x => x.Read).HasColumnType("jsonb");
        });
        modelBuilder.Entity<SupplierInvoice>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.DocumentAppId }).IsUnique();

            // the number of a supplier once, whatever two approvals at once do; one that was taken back may come again
            e.HasIndex(x => new { x.CompanyId, x.SupplierId, x.TypeId, x.NumberKey }).IsUnique().HasDatabaseName(NumberIndex).HasFilter("\"NumberKey\" IS NOT NULL AND NOT \"Cancelled\"");
            e.HasIndex(x => new { x.CompanyId, x.CounterOfAppId }).HasFilter("\"CounterOfAppId\" IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.InvoiceDate });

            // the open ones are few among many
            e.HasIndex(x => new { x.CompanyId, x.DueDate }).HasFilter("\"Open\" <> 0");
            e.Property(x => x.TypeId).HasMaxLength(100);
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.ExternalNumber).HasMaxLength(Models.SupplierInvoice.NumberLength);
            e.Property(x => x.NumberKey).HasMaxLength(Models.SupplierInvoice.NumberLength);
            e.Property(x => x.SupplierName).HasMaxLength(Models.SupplierInvoice.NameLength);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.DiscountPercent).HasColumnType("numeric(9,4)");
            e.Property(x => x.Taxes).HasColumnType("jsonb");
            e.Property(x => x.DiscountBack).HasColumnType("jsonb");
            e.Property(x => x.Iban).HasMaxLength(50);
            e.Property(x => x.ApprovalReason).HasMaxLength(Models.SupplierInvoice.ReasonLength);
        });
        modelBuilder.Entity<InvoiceLineMatch>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.InvoiceAppId, x.InvoiceLineId }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.CompanyId, x.OrderLineId }).HasFilter("\"OrderLineId\" IS NOT NULL");
            e.Property(x => x.Quantity).HasColumnType("numeric(14,3)");
            e.Property(x => x.Result).HasMaxLength(30);
            e.Property(x => x.OverrideReason).HasMaxLength(Models.SupplierInvoice.ReasonLength);
        });
        modelBuilder.Entity<InvoiceCheck>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.InvoiceAppId, x.Position }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(Models.InvoiceCheck.CodeLength);
            e.Property(x => x.Severity).HasMaxLength(20);
            e.Property(x => x.Detail).HasMaxLength(Models.InvoiceCheck.DetailLength);
        });
        modelBuilder.Entity<InvoicePayment>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.PaymentDate });
            e.HasIndex(x => x.SupplierInvoiceId);
            e.HasIndex(x => new { x.CompanyId, x.PairKey }).HasFilter("\"PairKey\" IS NOT NULL");
            e.HasIndex(x => x.ReversesId).IsUnique().HasFilter("\"ReversesId\" IS NOT NULL");
            e.HasOne(x => x.SupplierInvoice).WithMany().HasForeignKey(x => x.SupplierInvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Reverses).WithMany().HasForeignKey(x => x.ReversesId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Method).HasMaxLength(60);
            e.Property(x => x.Reference).HasMaxLength(Models.InvoicePayment.ReferenceLength);
            e.Property(x => x.Reason).HasMaxLength(Models.InvoicePayment.ReferenceLength);
            e.Property(x => x.Source).HasMaxLength(Models.InvoicePayment.SourceLength);
            e.Property(x => x.DiscountTaxes).HasColumnType("jsonb");
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Purchasing --startup-project
/// src/Modules/MatBiz.Purchasing --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class PurchasingDesignTimeFactory : BizDesignTimeFactory<PurchasingDbContext>;
