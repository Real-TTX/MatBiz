using MatBiz.Accounting.Models;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Accounting.Data;

/// <summary>The database of the module, schema <c>accounting</c>: the books of a company, their accounts, the journal, its closed months and what is not booked.</summary>
internal sealed class AccountingDbContext(DbContextOptions<AccountingDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "accounting";

    private const string Alive = "\"UpdateState\" <> 0";
    private const string Money = "numeric(18,2)";
    private const string Percent = "numeric(5,2)";

    public override string Schema => SchemaName;

    public DbSet<Books> Books => Set<Books>();

    public DbSet<Account> Account => Set<Account>();

    public DbSet<PostingRule> PostingRule => Set<PostingRule>();

    public DbSet<JournalEntry> JournalEntry => Set<JournalEntry>();

    public DbSet<JournalLine> JournalLine => Set<JournalLine>();

    public DbSet<EntryDraft> EntryDraft => Set<EntryDraft>();

    public DbSet<EntryDraftLine> EntryDraftLine => Set<EntryDraftLine>();

    public DbSet<Period> Period => Set<Period>();

    public DbSet<Unposted> Unposted => Set<Unposted>();

    /// <summary>What is in the journal stays as it was written, whoever asks.</summary>
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ChangeTracker.DetectChanges();
        return ChangeTracker.Entries<IWrittenOnce>().FirstOrDefault(e => e.State is EntityState.Modified or EntityState.Deleted) is { } entry
            ? throw new InvalidOperationException($"{entry.Metadata.ClrType.Name} is written once: it is never changed or deleted.")
            : base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Books>(e => e.HasIndex(x => x.CompanyId).IsUnique().HasFilter(Alive));
        modelBuilder.Entity<Account>(e =>
        {
            e.Ignore(x => x.Tax);
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique().HasFilter(Alive);
            e.Property(x => x.Number).HasMaxLength(Models.Account.NumberLength);
            e.Property(x => x.Name).HasMaxLength(Models.Account.NameLength);
            e.Property(x => x.TaxCase).HasMaxLength(50);
            e.Property(x => x.TaxPercent).HasColumnType(Percent);
        });
        modelBuilder.Entity<PostingRule>(e =>
        {
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.Place }).IsUnique().HasFilter(Alive);
            e.Property(x => x.Place).HasMaxLength(Models.PostingRule.PlaceLength);
        });
        modelBuilder.Entity<JournalEntry>(e =>
        {
            e.HasOne(x => x.Reverses).WithMany().HasForeignKey(x => x.ReversesId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();

            // whatever happens twice or at once is booked once
            e.HasIndex(x => new { x.CompanyId, x.SourceKey, x.SourceRun }).IsUnique().HasFilter("\"SourceKey\" IS NOT NULL");
            e.HasIndex(x => x.EventId).IsUnique().HasFilter("\"EventId\" IS NOT NULL");
            e.HasIndex(x => x.ReversesId).IsUnique().HasFilter("\"ReversesId\" IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.EntryDate });
            e.HasIndex(x => new { x.CompanyId, x.TaxDay });
            e.HasIndex(x => new { x.CompanyId, x.ReferenceId });
            e.Property(x => x.Number).HasMaxLength(Models.JournalEntry.NumberLength);
            e.Property(x => x.Text).HasMaxLength(Models.JournalEntry.TextLength);
            e.Property(x => x.ReferenceType).HasMaxLength(100);
            e.Property(x => x.ReferenceLabel).HasMaxLength(Models.JournalEntry.LabelLength);
            e.Property(x => x.SourceKey).HasMaxLength(Models.JournalEntry.KeyLength);
            e.Property(x => x.Party).HasMaxLength(Models.Account.NumberLength);
            e.Property(x => x.Total).HasColumnType(Money);
        });
        modelBuilder.Entity<JournalLine>(e =>
        {
            e.HasOne(x => x.Entry).WithMany(x => x.Lines).HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.EntryId, x.Position }).IsUnique();
            e.HasIndex(x => x.AccountId);
            e.Property(x => x.Debit).HasColumnType(Money);
            e.Property(x => x.Credit).HasColumnType(Money);
            e.Property(x => x.TaxCase).HasMaxLength(50);
            e.Property(x => x.TaxPercent).HasColumnType(Percent);
            e.ToTable(t => t.HasCheckConstraint("CK_JournalLine_OneSide", "\"Debit\" >= 0 AND \"Credit\" >= 0 AND (\"Debit\" = 0) <> (\"Credit\" = 0)"));
        });
        modelBuilder.Entity<EntryDraft>(e => e.Property(x => x.Text).HasMaxLength(Models.JournalEntry.TextLength));
        modelBuilder.Entity<EntryDraftLine>(e =>
        {
            e.HasOne(x => x.Draft).WithMany().HasForeignKey(x => x.DraftId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.DraftId);
            e.Property(x => x.Debit).HasColumnType(Money);
            e.Property(x => x.Credit).HasColumnType(Money);
        });
        modelBuilder.Entity<Period>(e => e.HasIndex(x => new { x.CompanyId, x.Year, x.Month }).IsUnique());
        modelBuilder.Entity<Unposted>(e =>
        {
            e.HasOne(x => x.Entry).WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.SourceKey }).IsUnique().HasFilter(Alive);
            e.HasIndex(x => new { x.CompanyId, x.State, x.Date });
            e.Property(x => x.SourceKey).HasMaxLength(Models.JournalEntry.KeyLength);
            e.Property(x => x.EventType).HasMaxLength(100);
            e.Property(x => x.ReferenceType).HasMaxLength(100);
            e.Property(x => x.ReferenceLabel).HasMaxLength(Models.JournalEntry.LabelLength);
            e.Property(x => x.Text).HasMaxLength(Models.JournalEntry.TextLength);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Place).HasMaxLength(Models.Unposted.PlaceLength);
            e.Property(x => x.Note).HasMaxLength(Models.Unposted.NoteLength);
            e.Property(x => x.Amount).HasColumnType(Money);
        });
    }
}

/// <summary>Makes the context for <c>dotnet ef</c>.</summary>
internal sealed class AccountingDesignTimeFactory : BizDesignTimeFactory<AccountingDbContext>;
