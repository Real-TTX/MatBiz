using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Transfer.Data;

public enum ImportStatus
{
    /// <summary>The file is read; the columns are being matched.</summary>
    Uploaded,
    /// <summary>The test run is done: how many rows are fine, which are not.</summary>
    Checked,
    /// <summary>Imported; the file is gone.</summary>
    Done,
}

/// <summary>One import of a file into one target: its mapping, its counts, its state.</summary>
public class ImportJob : TenantEntity
{
    /// <summary>The target (<c>crm.customers</c>).</summary>
    public string Target { get; set; } = "";

    public string TargetLabel { get; set; } = "";

    public string FileName { get; set; } = "";

    /// <summary>Where the file lies until the import (below the data folder of the module); null after it.</summary>
    public string? StorageKey { get; set; }

    public ImportStatus Status { get; set; } = ImportStatus.Uploaded;

    public List<string> Headers { get; set; } = [];

    /// <summary>The column of each field: <c>name=0</c>, <c>city=4</c>.</summary>
    public List<string> Mapping { get; set; } = [];

    public int Rows { get; set; }

    public int Valid { get; set; }

    public int Invalid { get; set; }

    public int Imported { get; set; }

    public int Failed { get; set; }

    public DateTime? CompletedDate { get; set; }

    public List<ImportJobError> Errors { get; set; } = [];
}

/// <summary>What is wrong with one row (in the test run or the import).</summary>
public class ImportJobError : TenantEntity, INotAudited
{
    public long ImportJobId { get; set; }

    public ImportJob? ImportJob { get; set; }

    /// <summary>The line in the file (the header is line 1).</summary>
    public int Line { get; set; }

    public string? Field { get; set; }

    public string Message { get; set; } = "";
}

/// <summary>The database of the transfer module: the schema <c>transfer</c>, owned by this module alone.</summary>
public class TransferDbContext(DbContextOptions<TransferDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "transfer";

    public override string Schema => SchemaName;

    protected override string Source => TransferModule.ModuleId;

    public DbSet<ImportJob> ImportJob => Set<ImportJob>();

    public DbSet<ImportJobError> ImportJobError => Set<ImportJobError>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<ImportJob>(e =>
        {
            e.Property(x => x.Target).HasMaxLength(100);
            e.Property(x => x.TargetLabel).HasMaxLength(100);
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.StorageKey).HasMaxLength(200);
        });
        b.Entity<ImportJobError>(e =>
        {
            e.Property(x => x.Field).HasMaxLength(100);
            e.Property(x => x.Message).HasMaxLength(500);
            e.HasOne(x => x.ImportJob).WithMany(x => x.Errors).HasForeignKey(x => x.ImportJobId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class TransferDesignFactory() : ModuleDesignTimeFactory<TransferDbContext>(TransferDbContext.SchemaName);
