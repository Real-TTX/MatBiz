using MatBiz.Kernel.Data;
using MatBiz.Tax.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tax.Data;

/// <summary>The database of the module <c>tax</c>, schema <c>tax</c>: rates and tax cases of the company, and the finalized VAT returns with what they are made of.</summary>
internal sealed class TaxDbContext(DbContextOptions<TaxDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "tax";

    /// <summary>What of a return may change after it was finalized, beside the columns every table has.</summary>
    private static readonly string[] Changeable =
        [nameof(Models.Return.State), nameof(Models.Return.SubmittedDate), nameof(Models.Return.Reference), nameof(BizEntity.Revision), nameof(BizEntity.UpdateDate), nameof(BizEntity.UpdateUserId), nameof(CompanyEntity.UpdateState)];

    public override string Schema => SchemaName;

    public DbSet<Rate> Rate => Set<Rate>();

    public DbSet<CaseSetting> CaseSetting => Set<CaseSetting>();

    public DbSet<CaseNote> CaseNote => Set<CaseNote>();

    public DbSet<Return> Return => Set<Return>();

    public DbSet<ReturnEntry> ReturnEntry => Set<ReturnEntry>();

    /// <exception cref="InvalidOperationException">Something would change a finalized return, or a wording a document may name.</exception>
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ChangeTracker.DetectChanges();
        foreach (var entry in ChangeTracker.Entries().Where(e => e.State is EntityState.Modified or EntityState.Deleted))
        {
            if (entry.Entity is Models.ReturnEntry or Models.CaseNote
                || (entry.Entity is Models.Return && (entry.State == EntityState.Deleted || entry.Properties.Any(p => p.IsModified && !Changeable.Contains(p.Metadata.Name, StringComparer.Ordinal)))))
            {
                throw new InvalidOperationException($"{entry.Metadata.ClrType.Name}: a finalized return and what it is made of never change.");
            }
        }

        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Rate>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Country, x.RateClass, x.ValidFrom }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.Country).HasMaxLength(Models.Rate.CountryLength);
            e.Property(x => x.RateClass).HasMaxLength(Models.Rate.ClassLength);
            e.Property(x => x.Percent).HasColumnType("numeric(5,2)");
        });
        modelBuilder.Entity<CaseSetting>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.CaseKey }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.CaseKey).HasMaxLength(Models.CaseSetting.KeyLength);
            e.Property(x => x.NoteDe).HasMaxLength(Models.CaseNote.TextLength);
            e.Property(x => x.NoteEn).HasMaxLength(Models.CaseNote.TextLength);
            e.Property(x => x.NoteKey).HasMaxLength(Models.CaseNote.KeyLength);
            e.Property(x => x.Reporting).HasColumnType("jsonb");
        });
        modelBuilder.Entity<CaseNote>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.NoteKey }).IsUnique();
            e.Property(x => x.NoteKey).HasMaxLength(Models.CaseNote.KeyLength);
            e.Property(x => x.De).HasMaxLength(Models.CaseNote.TextLength);
            e.Property(x => x.En).HasMaxLength(Models.CaseNote.TextLength);
        });
        modelBuilder.Entity<Return>(e =>
        {
            // two who finalize at once: the lock lets one wait, the index holds whatever happens
            e.HasIndex(x => new { x.CompanyId, x.Year, x.Period, x.Sequence }).IsUnique();
            e.Property(x => x.Period).HasMaxLength(Models.Return.PeriodLength);
            e.Property(x => x.Country).HasMaxLength(Models.Rate.CountryLength);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Figures).HasColumnType("jsonb");
            e.Property(x => x.OutputTax).HasColumnType("numeric(18,2)");
            e.Property(x => x.InputTax).HasColumnType("numeric(18,2)");
            e.Property(x => x.Payable).HasColumnType("numeric(18,2)");
            e.Property(x => x.Reference).HasMaxLength(Models.Return.ReferenceLength);
        });
        modelBuilder.Entity<ReturnEntry>(e =>
        {
            e.HasOne(x => x.Return).WithMany(x => x.Entries).HasForeignKey(x => x.ReturnId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.ReturnId, x.Field, x.EntryDate });
            e.Property(x => x.DocumentType).HasMaxLength(Models.ReturnEntry.TypeLength);
            e.Property(x => x.DocumentNumber).HasMaxLength(Models.ReturnEntry.NumberLength);
            e.Property(x => x.Partner).HasMaxLength(Models.ReturnEntry.PartnerLength);
            e.Property(x => x.CaseKey).HasMaxLength(Models.CaseSetting.KeyLength);
            e.Property(x => x.Percent).HasColumnType("numeric(5,2)");
            e.Property(x => x.Field).HasMaxLength(Models.ReturnEntry.FieldLength);
            e.Property(x => x.Base).HasColumnType("numeric(18,2)");
            e.Property(x => x.Tax).HasColumnType("numeric(18,2)");
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Tax --startup-project src/Modules/MatBiz.Tax --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class TaxDesignTimeFactory : BizDesignTimeFactory<TaxDbContext>;
