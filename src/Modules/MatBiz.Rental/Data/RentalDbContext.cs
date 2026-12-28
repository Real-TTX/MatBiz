using MatBiz.Kernel.Data;
using MatBiz.Rental.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Rental.Data;

/// <summary>The database of the module, schema <c>rental</c>: units, contracts with their lines and deposit, and which days stand on which invoice.</summary>
internal sealed class RentalDbContext(DbContextOptions<RentalDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "rental";

    private const string Alive = "\"UpdateState\" <> 0";

    private const string Money = "numeric(12,2)";

    public override string Schema => SchemaName;

    public DbSet<RentalUnit> RentalUnit => Set<RentalUnit>();

    public DbSet<RentalContract> RentalContract => Set<RentalContract>();

    public DbSet<RentalLine> RentalLine => Set<RentalLine>();

    public DbSet<RentalDeposit> RentalDeposit => Set<RentalDeposit>();

    public DbSet<RentalBilling> RentalBilling => Set<RentalBilling>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RentalUnit>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique().HasFilter(Alive);
            e.HasIndex(x => new { x.CompanyId, x.Name });
            e.HasIndex(x => new { x.CompanyId, x.ItemId });
            e.Property(x => x.Number).HasMaxLength(Models.RentalUnit.NumberLength);
            e.Property(x => x.Name).HasMaxLength(Models.RentalUnit.NameLength);
            e.Property(x => x.ItemName).HasMaxLength(500);
            e.Property(x => x.SerialNumber).HasMaxLength(Models.RentalUnit.SerialLength);
            e.Property(x => x.Condition).HasMaxLength(Models.RentalUnit.ConditionLength);
            e.Property(x => x.Notes).HasMaxLength(Models.RentalUnit.TextLength);
            e.Property(x => x.DayPrice).HasColumnType(Money);
            e.Property(x => x.WeekPrice).HasColumnType(Money);
            e.Property(x => x.MonthPrice).HasColumnType(Money);
            e.Property(x => x.Deposit).HasColumnType(Money);
            e.Ignore(x => x.Prices);
            e.Ignore(x => x.Pieces);
        });
        modelBuilder.Entity<RentalContract>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique().HasFilter(Alive);
            e.HasIndex(x => new { x.CompanyId, x.Status, x.ToDate });
            e.HasIndex(x => new { x.CompanyId, x.ContactId });
            e.Property(x => x.Number).HasMaxLength(Models.RentalContract.NumberLength);
            e.Property(x => x.ContactName).HasMaxLength(500);
            e.Property(x => x.Addition).HasMaxLength(500);
            e.Property(x => x.Street).HasMaxLength(500);
            e.Property(x => x.PostalCode).HasMaxLength(40);
            e.Property(x => x.City).HasMaxLength(200);
            e.Property(x => x.CountryCode).HasMaxLength(10);
            e.Property(x => x.CancelReason).HasMaxLength(Models.RentalContract.ReasonLength);
            e.Property(x => x.Notes).HasMaxLength(Models.RentalContract.TextLength);
            e.Property(x => x.AgreedDeposit).HasColumnType(Money);
        });
        modelBuilder.Entity<RentalLine>(e =>
        {
            e.HasOne(x => x.Contract).WithMany().HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Unit).WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);

            // what is taken between two days
            e.HasIndex(x => new { x.UnitId, x.FromDate, x.ToDate });
            e.HasIndex(x => x.ContractId);
            e.Property(x => x.ReturnNote).HasMaxLength(Models.RentalLine.NoteLength);
            e.Property(x => x.DayPrice).HasColumnType(Money);
            e.Property(x => x.WeekPrice).HasColumnType(Money);
            e.Property(x => x.MonthPrice).HasColumnType(Money);
            e.Property(x => x.Deposit).HasColumnType(Money);
            e.Ignore(x => x.Prices);
            e.Ignore(x => x.Period);
            e.Ignore(x => x.IsOut);
        });
        modelBuilder.Entity<RentalDeposit>(e =>
        {
            e.HasOne(x => x.Contract).WithMany().HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.ContractId);
            e.HasIndex(x => new { x.CompanyId, x.InvoiceId });
            e.Property(x => x.Amount).HasColumnType(Money);
            e.Property(x => x.Method).HasMaxLength(Models.RentalDeposit.MethodLength);
            e.Property(x => x.Reason).HasMaxLength(Models.RentalDeposit.ReasonLength);
            e.Property(x => x.InvoiceTaxCase).HasMaxLength(Models.RentalDeposit.TaxCaseLength);
        });
        modelBuilder.Entity<RentalBilling>(e =>
        {
            e.HasOne(x => x.Contract).WithMany().HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Line).WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);

            // the days of a line stand on one invoice only
            e.HasIndex(x => new { x.LineId, x.FromDate }).IsUnique().HasFilter(Alive);
            e.HasIndex(x => x.ContractId);
            e.HasIndex(x => new { x.CompanyId, x.InvoiceId });
            e.Property(x => x.Amount).HasColumnType("numeric(18,2)");
            e.Property(x => x.InvoiceNumber).HasMaxLength(100);
            e.Ignore(x => x.Period);
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Rental --startup-project src/Modules/MatBiz.Rental
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class RentalDesignTimeFactory : BizDesignTimeFactory<RentalDbContext>;
