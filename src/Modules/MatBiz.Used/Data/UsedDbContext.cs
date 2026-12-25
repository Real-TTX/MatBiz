using MatBiz.Kernel.Data;
using MatBiz.Used.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Used.Data;

/// <summary>The database of the module, schema <c>used</c>: the pieces, their sales, the vouchers' lines and the margins.</summary>
internal sealed class UsedDbContext(DbContextOptions<UsedDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "used";

    public override string Schema => SchemaName;

    public DbSet<UsedItem> UsedItem => Set<UsedItem>();

    public DbSet<PieceSale> PieceSale => Set<PieceSale>();

    public DbSet<VoucherLine> VoucherLine => Set<VoucherLine>();

    public DbSet<MarginRecord> MarginRecord => Set<MarginRecord>();

    public DbSet<MarginGap> MarginGap => Set<MarginGap>();

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Guard();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UsedItem>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.SerialNumber });
            e.Property(x => x.Condition).HasMaxLength(Models.UsedItem.KeyLength);
            e.Property(x => x.ConditionNote).HasMaxLength(Models.UsedItem.NoteLength);
            e.Property(x => x.SerialNumber).HasMaxLength(Models.UsedItem.SerialLength);
            e.Property(x => x.PurchasePrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.VoucherNumber).HasMaxLength(Models.MarginRecord.NumberLength);
        });
        modelBuilder.Entity<PieceSale>(e =>
        {
            // a line sells its piece once, however often its event comes
            e.HasIndex(x => new { x.CompanyId, x.LineAppId }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.ItemAppId });
        });
        modelBuilder.Entity<VoucherLine>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.VoucherAppId, x.ItemAppId }).IsUnique();
            e.Property(x => x.Quantity).HasColumnType("numeric(18,3)");
            e.Property(x => x.BeforePrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.BeforeVoucherNumber).HasMaxLength(Models.MarginRecord.NumberLength);
        });
        modelBuilder.Entity<MarginRecord>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.LineAppId, x.SourceAppId }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.InvoiceAppId });
            e.HasIndex(x => new { x.CompanyId, x.SupplyDate });
            e.HasIndex(x => new { x.CompanyId, x.DocumentDate });
            e.HasIndex(x => new { x.CompanyId, x.TaxDay });
            e.HasIndex(x => new { x.CompanyId, x.VoucherAppId }).HasFilter("\"VoucherAppId\" IS NOT NULL");
            e.Property(x => x.DocumentType).HasMaxLength(Models.MarginRecord.NumberLength);
            e.Property(x => x.DocumentNumber).HasMaxLength(Models.MarginRecord.NumberLength);
            e.Property(x => x.ItemNumber).HasMaxLength(Models.MarginRecord.NumberLength);
            e.Property(x => x.Name).HasMaxLength(Models.MarginRecord.NameLength);
            e.Property(x => x.Quantity).HasColumnType("numeric(18,3)");
            e.Property(x => x.RatePercent).HasColumnType("numeric(9,4)");
        });
        modelBuilder.Entity<MarginGap>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.LineAppId }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.Steps).HasColumnType("jsonb");
            e.Property(x => x.RatePercent).HasColumnType("numeric(9,4)");
            e.Property(x => x.DocumentNumber).HasMaxLength(Models.MarginRecord.NumberLength);
            e.Property(x => x.ItemNumber).HasMaxLength(Models.MarginRecord.NumberLength);
            e.Property(x => x.Name).HasMaxLength(Models.MarginRecord.NameLength);
            e.Property(x => x.Quantity).HasColumnType("numeric(18,3)");
            e.Property(x => x.PurchasePrice).HasColumnType("numeric(18,4)");
        });
    }

    /// <summary>The margins go into the VAT return: what was written stays as it is, a correction is an entry of its own.</summary>
    private void Guard()
    {
        if (ChangeTracker.Entries<MarginRecord>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("An entry of the margins is never changed or deleted.");
        }
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Used --startup-project src/Modules/MatBiz.Used
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class UsedDesignTimeFactory : BizDesignTimeFactory<UsedDbContext>;
