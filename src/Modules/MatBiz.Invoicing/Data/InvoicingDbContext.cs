using MatBiz.Invoicing.Models;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Invoicing.Data;

/// <summary>The database of the module, schema <c>invoicing</c>: what is open of the invoices. The invoices themselves lie in the document core.</summary>
internal sealed class InvoicingDbContext(DbContextOptions<InvoicingDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "invoicing";

    public override string Schema => SchemaName;

    public DbSet<InvoiceBalance> InvoiceBalance => Set<InvoiceBalance>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<InvoiceBalance>(e =>
        {
            e.Property(x => x.Currency).HasMaxLength(3);
            e.HasIndex(x => new { x.CompanyId, x.InvoiceAppId }).IsUnique();

            // the open ones are few among many: their sums, the overdue ones and the reader of the payments ask only for them
            e.HasIndex(x => new { x.CompanyId, x.DueDate }).HasFilter("\"OpenAmount\" <> 0");
        });
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Invoicing --startup-project
/// src/Modules/MatBiz.Invoicing --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class InvoicingDesignTimeFactory : BizDesignTimeFactory<InvoicingDbContext>;
