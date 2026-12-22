using System.Runtime.CompilerServices;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Transfer;
using MatBiz.Domain.Transfer;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Transfer;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Transfer;

/// <summary>
/// The app of the tests of import and export (K-21): a test module <c>transfertest</c> with a table of things (made without a migration), a service
/// with the module's rules (<see cref="ThingService"/>), its import target (<see cref="ThingTarget"/>) and its export source with a list
/// (<see cref="ThingSource"/>, <see cref="ThingService.Spec"/>).
/// </summary>
public sealed class TransferFactory : BizFactory
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _ready;

    public TransferFactory()
        : base(services =>
        {
            services.AddBizModule(new TransferTestModule());
            services.AddDbContext<TransferTestDbContext>();
            services.AddScoped(sp => new ThingService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<TransferTestDbContext>()));
            services.AddList(ThingService.ListId, "/transfertest", (sp, ct) => Task.FromResult(ThingService.Spec.Describe(sp.GetRequiredService<IBizHost>().Actor.Language)));
        })
    {
    }

    /// <summary>A company of its own for a test.</summary>
    public static long NewCompany() => Random.Shared.NextInt64(1_000_000, long.MaxValue / 2);

    /// <summary>Runs <paramref name="action"/> as <paramref name="actor"/> with the table of things made.</summary>
    public async Task<T> RunAsync<T>(BizActor actor, Func<IServiceProvider, Task<T>> action)
    {
        await EnsureTablesAsync();
        return await AsAsync(actor, action);
    }

    /// <summary>The things of the actor's company, by name.</summary>
    public Task<IReadOnlyList<ThingDto>> ThingsAsync(BizActor actor) =>
        RunAsync(actor, sp => sp.GetRequiredService<ThingService>().AllAsync());

    /// <summary>Makes the table of things (once).</summary>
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
                await AsAsync(TestActors.System(null), sp => sp.GetRequiredService<TransferTestDbContext>().GetService<IRelationalDatabaseCreator>().CreateTablesAsync());
                _ready = true;
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>The test module: things, written with <see cref="Write"/> and exported with <see cref="Export"/>.</summary>
public sealed class TransferTestModule : BizModule
{
    public const string ModuleKey = "transfertest";

    public const string Write = "transfertest.things.write";

    public const string Export = "transfertest.export";

    public override string Id => ModuleKey;

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 950;

    public override void Describe(ModuleBuilder module) => module
        .Right(Write, "sample.Right.NotesWrite", RightLevel.Staff)
        .Right(Export, "sample.Right.NotesExport", RightLevel.Staff)
        .ImportTarget<ThingTarget>()
        .ExportSource<ThingSource>();
}

/// <summary>A thing of the test module.</summary>
internal sealed class Thing : CompanyEntity
{
    public const int NameLength = 40;

    public string Name { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    public int Amount { get; set; }
}

/// <summary>The database of the test module, schema <c>transfertest</c>.</summary>
internal sealed class TransferTestDbContext(DbContextOptions<TransferTestDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    public override string Schema => TransferTestModule.ModuleKey;

    public DbSet<Thing> Thing => Set<Thing>();

    // the length is not checked by the service: a longer name fails in the database (a row whose save throws)
    protected override void OnModuleModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Thing>(e => e.Property(x => x.Name).HasMaxLength(global::MatBiz.Tests.Transfer.Thing.NameLength));
}

/// <summary>A thing as the service gives it out.</summary>
public sealed record ThingDto(Guid Id, string Name, string Kind, int Amount);

/// <summary>What a row makes.</summary>
public sealed record ThingInput(string? Name, string? Kind, string? Amount);

/// <summary>
/// The module's service: a name is required (<c>Name</c>), the amount is a whole number (<c>Amount</c>), the kind <c>boom</c> throws something
/// unexpected; saving needs <see cref="TransferTestModule.Write"/>.
/// </summary>
public sealed class ThingService
{
    public const string ListId = "transfertest.things";

    internal static readonly ListSpec<Thing> Spec = new()
    {
        Id = ListId,
        Title = "sample.List.Title",
        Search = (things, text) => things.Where(t => EF.Functions.ILike(t.Name, SqlLike.Contains(text), SqlLike.Escape)),
        Filters =
        [
            new FilterSpec<Thing>("kind", "sample.List.Filter.Text", [new FilterOptionDto("a", "sample.List.Filter.Text.With"), new FilterOptionDto("b", "sample.List.Filter.Text.Without")], (things, kind) => things.Where(t => t.Kind == kind)),
        ],
        Sorts =
        [
            SortSpec<Thing>.By("name", "sample.List.Sort.Title", t => t.Name),
            SortSpec<Thing>.By("amount", "sample.List.Sort.Title", t => t.Amount),
        ],
        DefaultSort = "name",
        Columns = [new ColumnSpec("name", "sample.Column.Title", Fixed: true), new ColumnSpec("kind", "sample.Column.Body"), new ColumnSpec("amount", "sample.Column.Body")],
    };

    private readonly IBizHost _host;
    private readonly TransferTestDbContext _db;

    internal ThingService(IBizHost host, TransferTestDbContext db)
    {
        _host = host;
        _db = db;
    }

    public Task ValidateAsync(ThingInput input)
    {
        Check(input);
        return Task.CompletedTask;
    }

    public async Task<Guid> CreateAsync(ThingInput input)
    {
        var amount = Check(input);
        var thing = new Thing { Name = input.Name!.Trim(), Kind = input.Kind?.Trim() ?? string.Empty, Amount = amount };
        _db.Thing.Add(thing);
        await _db.SaveChangesAsync();
        return thing.AppId;
    }

    public async Task<IReadOnlyList<ThingDto>> AllAsync() =>
        await _db.Thing.AsNoTracking().OrderBy(t => t.Name).Select(t => new ThingDto(t.AppId, t.Name, t.Kind, t.Amount)).ToListAsync();

    public IAsyncEnumerable<ThingDto> ExportAsync(ListRequest request) =>
        ListRunner.AllAsync(_db.Thing.AsNoTracking(), request, Spec, t => new ThingDto(t.AppId, t.Name, t.Kind, t.Amount));

    private int Check(ThingInput input)
    {
        _host.Actor.Demand(TransferTestModule.Write);
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            throw new BizException("required", "sample.Error.TitleRequired") { Field = nameof(ThingInput.Name) };
        }

        if (!ImportValue.TryInt(input.Amount, out var amount))
        {
            throw new BizException("invalid", "sample.Error.TitleTooLong", 3) { Field = nameof(ThingInput.Amount) };
        }

        if (input.Kind == "boom")
        {
            throw new InvalidOperationException("Something unexpected.");
        }

        return amount ?? 0;
    }
}

/// <summary>The import target of the test module: name (required, also "Bezeichnung"), kind, amount (also "Menge").</summary>
public sealed class ThingTarget(ThingService things) : IImportTarget
{
    public const string TypeName = "transfertest.things";

    public string Type => TypeName;

    public string LabelKey => "sample.List.Title";

    public string Permission => TransferTestModule.Write;

    public Task<IReadOnlyList<ImportField>> FieldsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<ImportField>>(
    [
        new ImportField("name", "sample.Column.Title", Required: true, Aliases: ["Bezeichnung"]),
        new ImportField("kind", "sample.Column.Body", Aliases: ["Art"]),
        new ImportField("amount", "Amount", Aliases: ["Menge"]),
    ]);

    public Task<ImportRowResult> ValidateAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct) =>
        ImportRows.RunAsync(
            async () =>
            {
                await things.ValidateAsync(Input(row));
                return null;
            },
            FieldOf);

    public Task<ImportRowResult> ImportAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct) =>
        ImportRows.RunAsync(async () => await things.CreateAsync(Input(row)), FieldOf);

    private static ThingInput Input(IReadOnlyDictionary<string, string?> row) =>
        new(row.GetValueOrDefault("name"), row.GetValueOrDefault("kind"), row.GetValueOrDefault("amount"));

    private static string? FieldOf(string? property) => property?.ToLowerInvariant();
}

/// <summary>The export source of the test module, from its list: name, kind, amount.</summary>
public sealed class ThingSource(ThingService things) : IExportSource
{
    public string Type => ThingTarget.TypeName;

    public string LabelKey => "sample.List.Title";

    public string Permission => TransferTestModule.Export;

    public string? ListId => ThingService.ListId;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<string>>(["sample.Column.Title", "sample.Column.Body", "Amount"]);

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var thing in things.ExportAsync(query ?? ListRequest.Default).WithCancellation(ct))
        {
            yield return [thing.Name, thing.Kind, thing.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        }
    }
}
