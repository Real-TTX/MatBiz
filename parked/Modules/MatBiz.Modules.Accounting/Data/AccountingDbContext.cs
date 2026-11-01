using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Accounting.Data;

public enum AccountType
{
    Asset,
    Liability,
    Equity,
    Revenue,
    Expense,
}

/// <summary>An account of the chart (SKR03 numbers). A system account is used by the automatic bookings and cannot be removed.</summary>
public class Account : TenantEntity
{
    public string Number { get; set; } = "";

    public string Name { get; set; } = "";

    public AccountType Type { get; set; }

    /// <summary>The VAT rate an account books with (revenue 19 %, input tax 7 % …), for the VAT report; null = none.</summary>
    public decimal? VatRate { get; set; }

    public bool IsSystem { get; set; }
}

/// <summary>
/// A journal entry (Buchungssatz): its lines debit and credit accounts, and both sides are always equal. Entries are never changed or deleted;
/// a mistake is undone by a reversing entry.
/// </summary>
public class JournalEntry : AuditedEntity, ITenantOwned
{
    public long TenantId { get; set; }

    /// <summary>The running number of the tenant's journal.</summary>
    public long Number { get; set; }

    public DateOnly EntryDate { get; set; }

    public string Text { get; set; } = "";

    /// <summary>The document behind it: <c>invoicing.invoice</c>, or null for a booking by hand.</summary>
    public string? ReferenceType { get; set; }

    public long? ReferenceId { get; set; }

    public string? ReferenceLabel { get; set; }

    /// <summary>The event that caused it: an event delivered twice is booked once.</summary>
    public Guid? EventId { get; set; }

    /// <summary>The entry this one reverses.</summary>
    public long? ReversesId { get; set; }

    public bool IsReversed { get; set; }

    public List<JournalLine> Lines { get; set; } = [];
}

public class JournalLine : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public long EntryId { get; set; }

    public JournalEntry? Entry { get; set; }

    public long AccountId { get; set; }

    public Account? Account { get; set; }

    public decimal Debit { get; set; }

    public decimal Credit { get; set; }
}

/// <summary>The database of the accounting module: the schema <c>accounting</c>, owned by this module alone.</summary>
public class AccountingDbContext(DbContextOptions<AccountingDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "accounting";

    public override string Schema => SchemaName;

    protected override string Source => AccountingModule.ModuleId;

    public DbSet<Account> Account => Set<Account>();

    public DbSet<JournalEntry> JournalEntry => Set<JournalEntry>();

    public DbSet<JournalLine> JournalLine => Set<JournalLine>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<Account>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.Number).HasMaxLength(10);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.VatRate).HasColumnType("numeric(5,2)");
        });
        b.Entity<JournalEntry>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.EntryDate });
            e.HasIndex(x => new { x.TenantId, x.EventId }).IsUnique().HasFilter("\"EventId\" IS NOT NULL");
            e.Property(x => x.Text).HasMaxLength(300);
            e.Property(x => x.ReferenceType).HasMaxLength(100);
            e.Property(x => x.ReferenceLabel).HasMaxLength(200);
        });
        b.Entity<JournalLine>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.AccountId });
            e.Property(x => x.Debit).HasColumnType("numeric(18,2)");
            e.Property(x => x.Credit).HasColumnType("numeric(18,2)");
            e.HasOne(x => x.Entry).WithMany(x => x.Lines).HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class AccountingDesignFactory() : ModuleDesignTimeFactory<AccountingDbContext>(AccountingDbContext.SchemaName);
