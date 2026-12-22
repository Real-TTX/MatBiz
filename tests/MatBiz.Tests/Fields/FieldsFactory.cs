using System.Text.Json;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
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

namespace MatBiz.Tests.Fields;

/// <summary>
/// The app of the tests of custom fields: two test modules that declare kinds of record with custom fields (<c>fieldstest.thing</c> with the
/// list <c>fieldstest.answer</c>, <c>fieldsother.supplier</c>), a table of things with <c>CustomValues</c> (<see cref="FieldsTestDbContext"/>,
/// made without a migration), a small service of things as a module would write it (<see cref="ThingService"/>), its API and
/// <see cref="FieldsApi"/> under <c>/api/apps/v1</c> (K-16 mounts the latter in the product).
/// </summary>
public sealed class FieldsFactory : BizFactory
{
    /// <summary>The kind of record of the first test module.</summary>
    public const string ThingType = "fieldstest.thing";

    /// <summary>The kind of record of the second test module.</summary>
    public const string SupplierType = "fieldsother.supplier";

    /// <summary>The list of the first test module: <c>yes</c> and <c>no</c>, labelled with <c>fields.Yes</c> and <c>fields.No</c>.</summary>
    public const string AnswerList = "fieldstest.answer";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _ready;

    public FieldsFactory()
        : base(services =>
        {
            services.AddBizModule(new FieldsTestModule());
            services.AddBizModule(new FieldsOtherModule());

            // not AddBizDbContext: the migrator would look for migrations this test module does not have
            services.AddDbContext<FieldsTestDbContext>();
            services.AddScoped<ThingService>();
            services.AddSingleton<IStartupFilter, FieldsApiEndpoints>();
        })
    {
    }

    /// <summary>A company of its own for a test.</summary>
    public static long NewCompany() => Random.Shared.NextInt64(1_000_000, long.MaxValue / 2);

    /// <summary>Runs <paramref name="action"/> as <paramref name="actor"/> with the tables of things made.</summary>
    public async Task<T> ThingsAsync<T>(BizActor actor, Func<IServiceProvider, Task<T>> action)
    {
        await EnsureTablesAsync();
        return await AsAsync(actor, action);
    }

    /// <summary>The tables of the test module, made on first use.</summary>
    public async Task EnsureTablesAsync()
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
                await AsAsync(TestActors.System(null), sp => sp.GetRequiredService<FieldsTestDbContext>().GetService<IRelationalDatabaseCreator>().CreateTablesAsync());
                _ready = true;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Mounts <see cref="FieldsApi"/> and the API of things under <c>/api/apps/v1</c> in front of the app's own pipeline.</summary>
    private sealed class FieldsApiEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.MapWhen(
                c => c.Request.Path.StartsWithSegments("/api/apps/v1/lookups", StringComparison.Ordinal)
                     || c.Request.Path.StartsWithSegments("/api/apps/v1/fields", StringComparison.Ordinal)
                     || c.Request.Path.StartsWithSegments("/api/apps/v1/things", StringComparison.Ordinal),
                branch =>
                {
                    branch.UseRouting();
                    branch.UseEndpoints(e =>
                    {
                        var api = e.MapGroup("/api/apps/v1");
                        FieldsApi.Map(api);
                        ThingService.Map(api);
                    });
                });
            next(app);
        };
    }
}

/// <summary>The first test module: things with custom fields, a value list that starts with two values, and the page of a thing.</summary>
public sealed class FieldsTestModule : BizModule
{
    public override string Id => "fieldstest";

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Operations;

    public override void Describe(ModuleBuilder module) => module
        .CustomFields(FieldsFactory.ThingType, "fields.Targets.Title")
        .RecordType(FieldsFactory.ThingType, "fields.Targets.Title", "box", "/fieldstest/Things?id={id}")
        .Lookup(FieldsFactory.AnswerList, "fields.Lookups.Title", new LookupSeed("yes", "fields.Yes"), new LookupSeed("no", "fields.No", "#1f6feb"));
}

/// <summary>The second test module ("other modules carry custom fields too").</summary>
public sealed class FieldsOtherModule : BizModule
{
    public override string Id => "fieldsother";

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Operations;

    public override void Describe(ModuleBuilder module) => module.CustomFields(FieldsFactory.SupplierType, "fields.Targets.Title");
}

/// <summary>A thing of either test module (<see cref="Kind"/> is its kind of record) with its custom values.</summary>
internal sealed class FieldThing : CompanyEntity, IHasCustomValues
{
    public string Kind { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? CustomValues { get; set; }
}

/// <summary>The database of the test modules, schema <c>fieldstest</c>.</summary>
internal sealed class FieldsTestDbContext(DbContextOptions<FieldsTestDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    public override string Schema => "fieldstest";

    public DbSet<FieldThing> Thing => Set<FieldThing>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<FieldThing>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasCustomValues();
        });
}

/// <summary>A thing as the API gives it out.</summary>
public sealed record ThingDto(Guid Id, string Name, JsonElement? CustomFields);

/// <summary>A thing as the API takes it.</summary>
public sealed record ThingInput(string Name, JsonElement? CustomFields);

/// <summary>The checks of the custom fields failed.</summary>
public sealed class ThingFieldsException(IReadOnlyDictionary<string, CustomFieldError> errors) : Exception("custom fields")
{
    public IReadOnlyDictionary<string, CustomFieldError> Errors { get; } = errors;
}

/// <summary>What a module's service does with custom fields: check them on every save, keep them as JSON, give them out as an element.</summary>
internal sealed class ThingService(FieldsTestDbContext db, ICustomFields fields)
{
    public async Task<ThingDto> SaveAsync(string kind, Guid? id, string name, IReadOnlyDictionary<string, string[]> custom, CancellationToken ct = default)
    {
        var thing = id is { } existing ? await db.Thing.SingleAsync(t => t.AppId == existing, ct) : new FieldThing { Kind = kind };
        var checkedValues = await fields.ValidateAsync(kind, custom, thing.CustomValues, ct);
        if (!checkedValues.Succeeded)
        {
            throw new ThingFieldsException(checkedValues.Errors);
        }

        thing.Name = name;
        thing.CustomValues = checkedValues.Json;
        if (id is null)
        {
            db.Thing.Add(thing);
        }

        await db.SaveChangesAsync(ct);
        return ToDto(thing);
    }

    public async Task<ThingDto?> GetAsync(Guid id, CancellationToken ct = default) =>
        await db.Thing.AsNoTracking().SingleOrDefaultAsync(t => t.AppId == id, ct) is { } thing ? ToDto(thing) : null;

    /// <summary>How many things of <paramref name="kind"/> the filter <paramref name="name"/> = <paramref name="value"/> finds, in the database.</summary>
    public async Task<int> CountAsync(string kind, string name, string value, CancellationToken ct = default)
    {
        var filters = await fields.FiltersAsync(kind, ct);
        var query = CustomFieldQuery.Apply(db.Thing.Where(t => t.Kind == kind), t => t.CustomValues, filters, new Dictionary<string, string?> { [name] = value });
        return await query.CountAsync(ct);
    }

    /// <summary><c>POST things/{kind}</c> and <c>PUT things/{kind}/{id}</c>: <c>400</c> with <c>errors</c> by <c>cf.&lt;key&gt;</c> when a check fails.</summary>
    public static void Map(RouteGroupBuilder api)
    {
        api.MapPost("/things/{kind}", (string kind, ThingInput input, ThingService things, IBizHost host, CancellationToken ct) =>
            Run(host, () => things.SaveAsync(kind, null, input.Name, CustomFieldJson.Read(input.CustomFields), ct)));
        api.MapPut("/things/{kind}/{id:guid}", (string kind, Guid id, ThingInput input, ThingService things, IBizHost host, CancellationToken ct) =>
            Run(host, () => things.SaveAsync(kind, id, input.Name, CustomFieldJson.Read(input.CustomFields), ct)));
    }

    private static async Task<IResult> Run(IBizHost host, Func<Task<ThingDto>> action)
    {
        try
        {
            return Results.Ok(await action());
        }
        catch (ThingFieldsException ex)
        {
            return Results.ValidationProblem(ex.Errors.ToDictionary(
                e => "cf." + e.Key,
                e => new[] { Text.In(host.Actor.Language, e.Value.TextKey, [.. e.Value.Args]) }));
        }
    }

    private static ThingDto ToDto(FieldThing thing) => new(thing.AppId, thing.Name, CustomFieldJson.Element(thing.CustomValues));
}
