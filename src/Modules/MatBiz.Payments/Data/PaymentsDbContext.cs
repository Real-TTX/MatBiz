using MatBiz.Kernel.Data;
using MatBiz.Payments.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Payments.Data;

/// <summary>The database of the module, schema <c>payments</c>: open items, bookings and dunning.</summary>
internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "payments";

    /// <summary>The index that lets a source and its key book once per company.</summary>
    public const string SourceIndex = "IX_Payment_CompanyId_Source_SourceKey";

    private const string Alive = "\"UpdateState\" <> 0";

    public override string Schema => SchemaName;

    public DbSet<OpenItem> OpenItem => Set<OpenItem>();

    public DbSet<Payment> Payment => Set<Payment>();

    public DbSet<Allocation> Allocation => Set<Allocation>();

    public DbSet<DunningLevel> DunningLevel => Set<DunningLevel>();

    public DbSet<DunningNotice> DunningNotice => Set<DunningNotice>();

    public DbSet<DunningNoticeItem> DunningNoticeItem => Set<DunningNoticeItem>();

    public DbSet<DunningBlock> DunningBlock => Set<DunningBlock>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OpenItem>(e =>
        {
            // one item per document, whatever comes twice
            e.HasIndex(x => new { x.CompanyId, x.DocumentAppId }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.CounterOfAppId }).HasFilter("\"CounterOfAppId\" IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.ContactAppId });

            // the open ones are few among many
            e.HasIndex(x => new { x.CompanyId, x.DueDate }).HasFilter("\"Open\" <> 0");
            e.Ignore(x => x.InvoiceAppId);
            e.Property(x => x.DocumentType).HasMaxLength(100);
            e.Property(x => x.DocumentNumber).HasMaxLength(Models.OpenItem.NumberLength);
            e.Property(x => x.ContactNumber).HasMaxLength(Models.OpenItem.NumberLength);
            e.Property(x => x.ContactName).HasMaxLength(Models.OpenItem.NameLength);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.DiscountPercent).HasColumnType("numeric(9,4)");
            e.Property(x => x.Taxes).HasColumnType("jsonb");
        });
        modelBuilder.Entity<Payment>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Source, x.SourceKey }).IsUnique().HasDatabaseName(SourceIndex).HasFilter("\"Source\" IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.PaymentDate });
            e.HasIndex(x => new { x.CompanyId, x.ContactAppId });
            e.HasIndex(x => x.ReversesId).IsUnique().HasFilter("\"ReversesId\" IS NOT NULL");
            e.HasIndex(x => x.OriginId).HasFilter("\"OriginId\" IS NOT NULL");
            e.HasOne(x => x.Reverses).WithMany().HasForeignKey(x => x.ReversesId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Origin).WithMany().HasForeignKey(x => x.OriginId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.DunningNoticeId).HasFilter("\"DunningNoticeId\" IS NOT NULL");
            e.HasOne(x => x.DunningNotice).WithMany().HasForeignKey(x => x.DunningNoticeId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Method).HasMaxLength(60);
            e.Property(x => x.Reference).HasMaxLength(Models.Payment.TextLength);
            e.Property(x => x.Reason).HasMaxLength(Models.Payment.TextLength);
            e.Property(x => x.ContactNumber).HasMaxLength(Models.OpenItem.NumberLength);
            e.Property(x => x.ContactName).HasMaxLength(Models.OpenItem.NameLength);
            e.Property(x => x.Source).HasMaxLength(Models.Payment.SourceLength);
            e.Property(x => x.SourceKey).HasMaxLength(Models.Payment.KeyLength);
        });
        modelBuilder.Entity<Allocation>(e =>
        {
            e.HasOne(x => x.Payment).WithMany(x => x.Allocations).HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.OpenItem).WithMany().HasForeignKey(x => x.OpenItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Reverses).WithMany().HasForeignKey(x => x.ReversesId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.ReversesId).IsUnique().HasFilter("\"ReversesId\" IS NOT NULL");
            e.Property(x => x.Taxes).HasColumnType("jsonb");
        });
        modelBuilder.Entity<DunningLevel>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Level }).IsUnique().HasFilter(Alive);
            e.Property(x => x.Name).HasMaxLength(Models.DunningLevel.NameLength);
            e.Property(x => x.MailTemplate).HasMaxLength(100);
            e.Property(x => x.Text).HasMaxLength(Models.DunningLevel.TextLength);
        });
        modelBuilder.Entity<DunningNotice>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.NoticeDate });
            e.HasIndex(x => new { x.CompanyId, x.ContactAppId });
            e.Property(x => x.Number).HasMaxLength(Models.DunningNotice.NumberLength);
            e.Property(x => x.ContactNumber).HasMaxLength(Models.OpenItem.NumberLength);
            e.Property(x => x.ContactName).HasMaxLength(Models.OpenItem.NameLength);
            e.Property(x => x.LevelName).HasMaxLength(Models.DunningLevel.NameLength);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.MailTemplate).HasMaxLength(100);
            e.Property(x => x.MailTo).HasMaxLength(254);
            e.Property(x => x.Letter).HasColumnType("jsonb");
        });
        modelBuilder.Entity<DunningNoticeItem>(e =>
        {
            e.HasOne(x => x.DunningNotice).WithMany(x => x.Items).HasForeignKey(x => x.DunningNoticeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.OpenItem).WithMany().HasForeignKey(x => x.OpenItemId).OnDelete(DeleteBehavior.Restrict);

            // no item gets the same level twice, whatever is clicked twice
            e.HasIndex(x => new { x.OpenItemId, x.Level }).IsUnique();
            e.Property(x => x.LevelName).HasMaxLength(Models.DunningLevel.NameLength);
        });
        modelBuilder.Entity<DunningBlock>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ContactAppId }).IsUnique().HasFilter("\"ContactAppId\" IS NOT NULL AND " + Alive);
            e.HasIndex(x => x.OpenItemId).IsUnique().HasFilter("\"OpenItemId\" IS NOT NULL AND " + Alive);
            e.HasOne(x => x.OpenItem).WithMany().HasForeignKey(x => x.OpenItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Reason).HasMaxLength(Models.DunningBlock.ReasonLength);
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Payments --startup-project src/Modules/MatBiz.Payments
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class PaymentsDesignTimeFactory : BizDesignTimeFactory<PaymentsDbContext>;
