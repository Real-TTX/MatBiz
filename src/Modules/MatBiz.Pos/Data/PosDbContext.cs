using System.Globalization;
using MatBiz.Domain.Pos;
using MatBiz.Kernel.Data;
using MatBiz.Pos.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Pos.Data;

/// <summary>The database of the module, schema <c>pos</c>: tills, their quick keys and shifts, sales with their payments, and moves of cash.</summary>
internal sealed class PosDbContext(DbContextOptions<PosDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "pos";

    /// <summary>The index that keeps a code to one till of a company.</summary>
    public const string CodeIndex = "IX_Register_CompanyId_Code";

    /// <summary>The index that keeps a till to one open shift.</summary>
    public const string OpenIndex = "IX_Shift_RegisterId_Open";

    public override string Schema => SchemaName;

    public DbSet<Register> Register => Set<Register>();

    public DbSet<QuickKey> QuickKey => Set<QuickKey>();

    public DbSet<Shift> Shift => Set<Shift>();

    public DbSet<Sale> Sale => Set<Sale>();

    public DbSet<SalePayment> SalePayment => Set<SalePayment>();

    public DbSet<CashMovement> CashMovement => Set<CashMovement>();

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Guard();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>Holds an item with serial numbers until the transaction ends: two tills do not sell the same piece.</summary>
    public Task HoldItemAsync(Guid item, CancellationToken ct)
    {
        var key = $"{DatabaseSchema}.item:{CurrentCompanyId.ToString(CultureInfo.InvariantCulture)}:{item:N}";
        return Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
    }

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Register>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique().HasDatabaseName(CodeIndex).HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.Name).HasMaxLength(Models.Register.NameLength);
            e.Property(x => x.Code).HasMaxLength(Models.Register.CodeLength);
        });
        modelBuilder.Entity<QuickKey>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.RegisterId });
            e.HasOne(x => x.Register).WithMany().HasForeignKey(x => x.RegisterId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Label).HasMaxLength(Models.QuickKey.LabelLength);
            e.Property(x => x.Group).HasMaxLength(Models.QuickKey.LabelLength);
        });
        modelBuilder.Entity<Shift>(e =>
        {
            e.HasIndex(x => x.RegisterId).IsUnique().HasDatabaseName(OpenIndex).HasFilter("\"State\" = 'Open' AND \"UpdateState\" <> 0");
            e.HasIndex(x => new { x.RegisterId, x.ClosingNumber }).IsUnique().HasFilter("\"ClosingNumber\" IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.OpenedDate });
            e.HasOne(x => x.Register).WithMany().HasForeignKey(x => x.RegisterId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.ClosingData).HasColumnType("jsonb");
        });
        modelBuilder.Entity<Sale>(e =>
        {
            // the same sale sent twice is one, and a sale is taken back once
            e.HasIndex(x => new { x.CompanyId, x.ClientKey }).IsUnique();
            e.HasIndex(x => x.OriginalId).IsUnique().HasFilter("\"OriginalId\" IS NOT NULL");
            e.HasIndex(x => x.ShiftId);
            e.HasIndex(x => new { x.CompanyId, x.FinishedDate });

            // those that wait for the stock are few among many
            e.HasIndex(x => x.CompanyId).HasDatabaseName("IX_Sale_CompanyId_Pending").HasFilter("\"Goods\" = 'Pending'");
            e.HasOne(x => x.Shift).WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Register).WithMany().HasForeignKey(x => x.RegisterId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Original).WithMany().HasForeignKey(x => x.OriginalId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(Models.Sale.TextLength);
            e.Property(x => x.ContactName).HasMaxLength(Models.Sale.TextLength);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Taxes).HasColumnType("jsonb");
            e.Property(x => x.ClientKey).HasMaxLength(Models.Sale.KeyLength);
            e.Property(x => x.Fingerprint).HasMaxLength(64);
            e.Property(x => x.SignatureData).HasColumnType("jsonb");
            e.Property(x => x.Reason).HasMaxLength(Models.Sale.ReasonLength);
        });
        modelBuilder.Entity<SalePayment>(e =>
        {
            e.HasOne(x => x.Sale).WithMany(x => x.Payments).HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Reference).HasMaxLength(Models.SalePayment.ReferenceLength);
        });
        modelBuilder.Entity<CashMovement>(e =>
        {
            e.HasOne(x => x.Shift).WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Reason).HasMaxLength(Models.CashMovement.ReasonLength);
        });
    }

    /// <summary>What was sold, paid and closed stays as it is: a mistake is put right with a counter receipt.</summary>
    private void Guard()
    {
        foreach (var entry in ChangeTracker.Entries().Where(e => e.State is EntityState.Modified or EntityState.Deleted))
        {
            var allowed = entry.Entity switch
            {
                Models.SalePayment or Models.CashMovement => false,
                Models.Sale => entry.State == EntityState.Modified && entry.Properties.All(p => !p.IsModified || p.Metadata.Name == nameof(Models.Sale.Goods)),
                Models.Shift => entry.State == EntityState.Modified && entry.Property(nameof(Models.Shift.State)).OriginalValue is TillShiftState.Open,
                _ => true,
            };
            if (!allowed)
            {
                throw new InvalidOperationException($"A record of a till ({entry.Metadata.ClrType.Name}) is never changed or deleted.");
            }
        }
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Pos --startup-project src/Modules/MatBiz.Pos
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class PosDesignTimeFactory : BizDesignTimeFactory<PosDbContext>;
