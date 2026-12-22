using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Audit;

/// <summary>
/// The app of the audit tests: the real audit log, a test module <c>audittest</c> with an order and its lines (<see cref="AuditTestDbContext"/>,
/// tables made without a migration), and the API of the audit log under <c>/api/apps/v1</c> (K-16 mounts it in the product).
/// </summary>
public sealed class AuditFactory : BizFactory
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _ready;

    public AuditFactory()
        : base(services =>
        {
            // not AddBizDbContext: the migrator would look for migrations this test module does not have
            services.AddDbContext<AuditTestDbContext>();
            services.AddSingleton<IStartupFilter, AuditApiEndpoints>();
        })
    {
    }

    /// <summary>A company of its own for a test.</summary>
    public static long NewCompany() => Random.Shared.NextInt64(1_000_000, long.MaxValue / 2);

    /// <summary>Runs <paramref name="action"/> as <paramref name="actor"/> with the test module's context (its tables made on first use).</summary>
    internal async Task<T> OrdersAsync<T>(BizActor actor, Func<AuditTestDbContext, IServiceProvider, Task<T>> action)
    {
        await EnsureTablesAsync();
        return await AsAsync(actor, sp => action(sp.GetRequiredService<AuditTestDbContext>(), sp));
    }

    /// <summary>The rows of the audit log about <paramref name="recordId"/>, oldest first, straight from the table.</summary>
    internal Task<List<AuditLog>> RowsAsync(Guid recordId) =>
        AsAsync(TestActors.System(null), sp =>
            sp.GetRequiredService<KernelDbContext>().Set<AuditLog>().AsNoTracking().Where(a => a.RecordId == recordId).OrderBy(a => a.Id).ToListAsync());

    /// <summary>The history of <paramref name="record"/> as <paramref name="actor"/> sees it.</summary>
    internal Task<Contracts.Lists.PageResult<Contracts.Audit.AuditEntryDto>> HistoryAsync(BizActor actor, RecordRef record) =>
        AsAsync(actor, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(record));

    private async Task EnsureTablesAsync()
    {
        if (_ready)
        {
            return;
        }

        await _gate.WaitAsync();
        try
        {
            if (!_ready)
            {
                await AsAsync(TestActors.System(null), sp => sp.GetRequiredService<AuditTestDbContext>().GetService<IRelationalDatabaseCreator>().CreateTablesAsync());
                _ready = true;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Mounts <see cref="AuditApi"/> under <c>/api/apps/v1</c> in front of the app's own pipeline.</summary>
    private sealed class AuditApiEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.MapWhen(
                c => c.Request.Path.StartsWithSegments("/api/apps/v1/audit", StringComparison.Ordinal),
                branch =>
                {
                    branch.UseRouting();
                    branch.UseEndpoints(e => AuditApi.Map(e.MapGroup("/api/apps/v1")));
                });
            next(app);
        };
    }
}

/// <summary>The database of the test module <c>audittest</c>: an order and its lines, the lines children of the order (<see cref="IAuditChild"/>).</summary>
internal sealed class AuditTestDbContext(DbContextOptions<AuditTestDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    public const string SchemaName = "audittest";

    public override string Schema => SchemaName;

    public DbSet<TestOrder> TestOrder => Set<TestOrder>();

    public DbSet<TestOrderLine> TestOrderLine => Set<TestOrderLine>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<TestOrderLine>().HasOne(l => l.Order).WithMany(o => o.Lines).HasForeignKey(l => l.OrderId);
}

/// <summary>An order: kind <c>audittest.testOrder</c>.</summary>
internal sealed class TestOrder : CompanyEntity
{
    public string Name { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    public DateTime? DueDate { get; set; }

    public string? Note { get; set; }

    /// <summary>A secret: never in the audit log.</summary>
    [NoAudit]
    public string? Secret { get; set; }

    public List<TestOrderLine> Lines { get; set; } = [];
}

/// <summary>A line of an order: its changes show in the history of the order.</summary>
internal sealed class TestOrderLine : CompanyEntity, IAuditChild
{
    public long OrderId { get; set; }

    public TestOrder Order { get; set; } = null!;

    public string Text { get; set; } = string.Empty;

    public RecordRef AuditRoot => new(OrderType, Order.AppId);

    public const string OrderType = "audittest.testOrder";
}
