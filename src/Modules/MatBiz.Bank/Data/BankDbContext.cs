using MatBiz.Bank.Models;
using MatBiz.Domain.Banking;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Bank.Data;

/// <summary>The database of the module, schema <c>bank</c>: accounts, files, movements and what these paid.</summary>
internal sealed class BankDbContext(DbContextOptions<BankDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "bank";

    /// <summary>The index that keeps an IBAN to one account of a company.</summary>
    public const string IbanIndex = "IX_BankAccount_CompanyId_Iban";

    public override string Schema => SchemaName;

    public DbSet<BankAccount> BankAccount => Set<BankAccount>();

    public DbSet<BankImport> BankImport => Set<BankImport>();

    public DbSet<BankTransaction> BankTransaction => Set<BankTransaction>();

    public DbSet<BankAllocation> BankAllocation => Set<BankAllocation>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BankAccount>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Iban }).IsUnique().HasDatabaseName(IbanIndex).HasFilter("\"Iban\" IS NOT NULL");
            e.Property(x => x.Name).HasMaxLength(Models.BankAccount.NameLength);
            e.Property(x => x.Iban).HasMaxLength(Domain.Companies.Iban.MaxLength);
            e.Property(x => x.Bic).HasMaxLength(Models.BankAccount.BicLength);
            e.Property(x => x.BankName).HasMaxLength(Models.BankAccount.NameLength);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.CsvMapping).HasColumnType("jsonb");
        });
        modelBuilder.Entity<BankImport>(e =>
        {
            e.HasOne(x => x.BankAccount).WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.FileName).HasMaxLength(255);
        });
        modelBuilder.Entity<BankTransaction>(e =>
        {
            // a movement is read once, whatever comes twice
            e.HasIndex(x => new { x.BankAccountId, x.ImportKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.BookingDate });

            // the open ones are few among many
            e.HasIndex(x => new { x.CompanyId, x.State }).HasFilter("\"State\" = 'Open'");
            e.HasOne(x => x.BankAccount).WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.BankImport).WithMany().HasForeignKey(x => x.BankImportId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.CounterpartyName).HasMaxLength(StatementFile.NameLength);
            e.Property(x => x.CounterpartyIban).HasMaxLength(StatementFile.IbanLength);
            e.Property(x => x.Purpose).HasMaxLength(StatementFile.PurposeLength);
            e.Property(x => x.EndToEndId).HasMaxLength(StatementFile.EndToEndLength);
            e.Property(x => x.ImportKey).HasMaxLength(Models.BankTransaction.ImportKeyLength);
            e.Property(x => x.Note).HasMaxLength(Models.BankTransaction.NoteLength);
        });
        modelBuilder.Entity<BankAllocation>(e =>
        {
            e.HasOne(x => x.BankTransaction).WithMany(x => x.Allocations).HasForeignKey(x => x.BankTransactionId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.DocumentId });
            e.HasIndex(x => x.PaymentId).HasFilter("\"PaymentId\" IS NOT NULL");
            e.Property(x => x.DocumentNumber).HasMaxLength(Models.BankAllocation.NumberLength);
            e.Property(x => x.Reason).HasMaxLength(Models.BankAllocation.ReasonLength);
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Bank --startup-project src/Modules/MatBiz.Bank
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class BankDesignTimeFactory : BizDesignTimeFactory<BankDbContext>;
