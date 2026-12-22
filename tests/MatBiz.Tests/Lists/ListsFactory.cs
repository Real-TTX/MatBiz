using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Lists;

/// <summary>
/// The app of the tests of lists (K-12): a test module with a table of things (<see cref="ListsTestDbContext"/>, made without a migration),
/// a service that runs its list as a module would (<see cref="ThingList"/>), and <see cref="ViewsApi"/> under <c>/api/apps/v1</c> (K-16 mounts it
/// in the product).
/// </summary>
public sealed class ListsFactory : BizFactory
{
    /// <summary>The kind of record of the things: they carry custom fields.</summary>
    public const string ThingType = "liststest.thing";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _ready;

    public ListsFactory()
        : base(services =>
        {
            services.AddBizModule(new ListsTestModule());
            services.AddDbContext<ListsTestDbContext>();
            services.AddScoped<ThingList>();
            services.AddSingleton<IStartupFilter, ViewsApiEndpoints>();
        })
    {
    }

    /// <summary>A company of its own for a test.</summary>
    public static long NewCompany() => Random.Shared.NextInt64(1_000_000, long.MaxValue / 2);

    /// <summary>Runs <paramref name="action"/> as <paramref name="actor"/> with the table of things made.</summary>
    public async Task<T> ThingsAsync<T>(BizActor actor, Func<ThingList, Task<T>> action)
    {
        await EnsureTablesAsync();
        return await AsAsync(actor, sp => action(sp.GetRequiredService<ThingList>()));
    }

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
                await AsAsync(TestActors.System(null), sp => sp.GetRequiredService<ListsTestDbContext>().GetService<IRelationalDatabaseCreator>().CreateTablesAsync());
                _ready = true;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Mounts <see cref="ViewsApi"/> under <c>/api/apps/v1</c> in front of the app's own pipeline.</summary>
    private sealed class ViewsApiEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.MapWhen(
                c => c.Request.Path.StartsWithSegments("/api/apps/v1/views", StringComparison.Ordinal),
                branch =>
                {
                    branch.UseRouting();
                    branch.UseEndpoints(e => ViewsApi.Map(e.MapGroup("/api/apps/v1")));
                });
            next(app);
        };
    }
}

/// <summary>The test module: things with custom fields.</summary>
public sealed class ListsTestModule : BizModule
{
    public override string Id => "liststest";

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Operations;

    public override void Describe(ModuleBuilder module) => module.CustomFields(ListsFactory.ThingType, "fields.Targets.Title");
}

/// <summary>A thing of the test module.</summary>
internal sealed class ListThing : CompanyEntity, IHasCustomValues
{
    public string Name { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    public int Amount { get; set; }

    public string? CustomValues { get; set; }
}

/// <summary>The database of the test module, schema <c>liststest</c>.</summary>
internal sealed class ListsTestDbContext(DbContextOptions<ListsTestDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    public override string Schema => "liststest";

    public DbSet<ListThing> Thing => Set<ListThing>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ListThing>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasCustomValues();
        });
}

/// <summary>A thing as the list gives it out.</summary>
public sealed record ListThingDto(string Name, string Kind, int Amount);

/// <summary>
/// The list of things as a module's service writes it: a search in the name, the filter <c>kind</c> (<c>a</c>, <c>b</c>), the sorts
/// <c>name</c> (default) and <c>amount</c>, three columns, and the filters of the custom fields when asked.
/// </summary>
internal sealed class ThingList(ListsTestDbContext db, ICustomFields fields, IBizHost host)
{
    public static readonly ListSpec<ListThing> Spec = new()
    {
        Id = "liststest.things",
        Title = "lists.Views.Title",
        Search = (things, text) => things.Where(t => EF.Functions.ILike(t.Name, SqlLike.Contains(text))),
        Filters =
        [
            new FilterSpec<ListThing>("kind", "lists.Views.Title", [new FilterOptionDto("a", "lists.Views.All"), new FilterOptionDto("b", "lists.Views.All")], (things, kind) => things.Where(t => t.Kind == kind)),
        ],
        Sorts =
        [
            SortSpec<ListThing>.By("name", "lists.Views.Name", t => t.Name),
            SortSpec<ListThing>.By("amount", "lists.Views.Name", t => t.Amount),
        ],
        DefaultSort = "name",
        Columns = [new ColumnSpec("name", "lists.Views.Name", Fixed: true), new ColumnSpec("kind", "lists.Views.Name"), new ColumnSpec("amount", "lists.Views.Name", Numeric: true)],
    };

    public async Task AddAsync(params (string Name, string Kind, int Amount)[] things)
    {
        foreach (var (name, kind, amount) in things)
        {
            db.Thing.Add(new ListThing { Name = name, Kind = kind, Amount = amount });
        }

        await db.SaveChangesAsync();
    }

    public async Task AddAsync(string name, string customJson)
    {
        db.Thing.Add(new ListThing { Name = name, Kind = "a", CustomValues = customJson });
        await db.SaveChangesAsync();
    }

    public Task<PageResult<ListThingDto>> ListAsync(ListRequest request) =>
        ListRunner.RunAsync(db.Thing.AsNoTracking(), request, Spec, t => new ListThingDto(t.Name, t.Kind, t.Amount));

    public async Task<PageResult<ListThingDto>> ListWithFieldsAsync(ListRequest request)
    {
        var spec = Spec.WithCustomFields(ListsFactory.ThingType, t => t.CustomValues, await fields.FiltersAsync(ListsFactory.ThingType));
        return await ListRunner.RunAsync(db.Thing.AsNoTracking(), request, spec, t => new ListThingDto(t.Name, t.Kind, t.Amount));
    }

    public async Task<ListDefinitionDto> DefinitionWithFieldsAsync() =>
        Spec.WithCustomFields(ListsFactory.ThingType, t => t.CustomValues, await fields.FiltersAsync(ListsFactory.ThingType)).Describe(host.Actor.Language);
}
