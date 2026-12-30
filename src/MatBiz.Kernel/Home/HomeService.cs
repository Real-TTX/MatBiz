using MatBiz.Contracts;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Home;

/// <summary><see cref="IHome"/> over the manifests, the layout of the company and "Zu erledigen" (K-18).</summary>
internal sealed class HomeService(
    IBizHost host,
    KernelDbContext db,
    IModules modules,
    HomeTiles tiles,
    ITodos todos,
    IPersonPreferences? preferences,
    IServiceScopeFactory scopes,
    ILogger<HomeService> logger) : IHome
{
    /// <summary>The key of the period a person chose last (<see cref="IPersonPreferences"/>).</summary>
    public const string PeriodPreference = "home.period";

    /// <summary>How long a tile may take.</summary>
    public static readonly TimeSpan TileTimeout = TimeSpan.FromSeconds(2);

    /// <summary>How many open points the card "Zu erledigen" shows.</summary>
    public const int TodoCount = 5;

    public async Task<HomeDto> LoadAsync(HomePeriod? period = null, CancellationToken ct = default)
    {
        var actor = host.Actor;
        var chosen = await PeriodAsync(period, ct);
        var company = actor.CompanyId is { } id
            ? await SafeAsync(
                "the company",
                async () => await db.Set<Company>().AsNoTracking().Where(c => c.Id == id).Select(c => new CompanyLine(c.TimeZone, c.Language, c.Currency)).FirstOrDefaultAsync(ct),
                null,
                ct)
            : null;
        var timeZone = company?.TimeZone ?? CompanyDefaults.TimeZone;
        var local = HomeClock.Local(host.Clock.GetUtcNow(), timeZone);
        var today = DateOnly.FromDateTime(local);
        var (from, to) = HomeClock.Range(chosen, today);
        var greeting = HomeClock.Greeting(local.Hour, actor.DisplayName, actor.Language);
        var date = HomeClock.LongDate(today, actor.Language);
        if (actor.CompanyId is not { } companyId)
        {
            return new HomeDto(greeting, date, 0, chosen, from, to, [], []) { Today = today };
        }

        var (points, due) = await TodosAsync(ct);
        var context = new TileContext(chosen, from, to, today)
        {
            TimeZone = timeZone,
            Language = BizLanguages.Normalize(company?.Language),
            Currency = company?.Currency ?? CompanyDefaults.Currency,
            TextLanguage = BizLanguages.Normalize(actor.Language),
        };
        var shown = await TilesAsync(companyId, context, ct);

        // without a tile of a module and without a point the page shows its empty state, not a lone empty card
        if (points.Count == 0 && shown.All(t => t.Kind == TileKind.Todos))
        {
            shown = [];
        }

        return new HomeDto(greeting, date, due, chosen, from, to, shown, points) { Today = today };
    }

    /// <summary>The period: the one given (and remembered), else the one remembered, else the month.</summary>
    private async Task<HomePeriod> PeriodAsync(HomePeriod? period, CancellationToken ct)
    {
        if (preferences is null || host.Actor.PersonId is null)
        {
            return period ?? HomePeriods.Default;
        }

        var stored = HomePeriods.Parse(await SafeAsync("the period of the person", () => preferences.GetAsync(PeriodPreference, ct), null, ct));
        if (period is not { } wanted)
        {
            return stored ?? HomePeriods.Default;
        }

        if (stored != wanted)
        {
            try
            {
                await preferences.SetAsync(PeriodPreference, HomePeriods.NameOf(wanted), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // a choice that cannot be kept does not take the page down: it holds for this call
                logger.LogWarning(ex, "The period of \"Heute\" could not be kept for person {Person}", host.Actor.PersonId);
            }
        }

        return wanted;
    }

    /// <summary>The first open points and how many are due; nothing for one who sees no points (a key without a person).</summary>
    private async Task<(IReadOnlyList<TodoDto> Points, int Due)> TodosAsync(CancellationToken ct)
    {
        try
        {
            var page = await todos.ListAsync(new TodoQuery(TodoState.Open, Mine: false, Page: 1, PageSize: TodoCount), ct);
            return (page.Items, await todos.DueCountAsync(ct));
        }
        catch (BizException ex)
        {
            logger.LogDebug(ex, "No points of \"Zu erledigen\" for this actor ({Code})", ex.Code);
            return ([], 0);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The points of \"Zu erledigen\" could not be read for \"Heute\"");
            return ([], 0);
        }
    }

    /// <summary>
    /// A read of the frame of "Heute" (the company, the period, the layout): when it fails (the database is away) the page is drawn without it,
    /// as the shell is, and the failure is logged.
    /// </summary>
    private async Task<T> SafeAsync<T>(string what, Func<Task<T>> read, T fallback, CancellationToken ct)
    {
        try
        {
            return await read();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "\"Heute\" could not read {What} and goes on without it", what);
            return fallback;
        }
    }

    /// <summary>The tiles the actor may see, in the layout of the company, loaded one after the other.</summary>
    private async Task<IReadOnlyList<TileDto>> TilesAsync(long companyId, TileContext context, CancellationToken ct)
    {
        var actor = host.Actor;
        var layout = await SafeAsync(
            "the layout of the company",
            async () => await db.Set<HomeTile>().AsNoTracking().Select(t => new LayoutLine(t.TileId, t.SortOrder, t.Hidden)).ToListAsync(ct),
            [],
            ct);
        var rows = layout.GroupBy(r => r.TileId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var candidates = tiles.On(companyId)
            .Where(t => t.Tile.Permission is null || actor.Has(t.Tile.Permission))
            .Where(t => !rows.TryGetValue(t.Tile.Id, out var row) || !row.Hidden)
            .GroupBy(t => t.Tile.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(t => rows.ContainsKey(t.Tile.Id) ? 0 : 1)
            .ThenBy(t => rows.TryGetValue(t.Tile.Id, out var row) ? row.SortOrder : 0)
            // the figures fill the first rows, the wide tiles stand below them (mockup 01)
            .ThenBy(t => t.Tile.Size == TileSize.Wide ? 1 : 0)
            .ThenBy(t => t.Tile.Order)
            .ThenBy(t => t.ModuleOrder)
            .ThenBy(t => t.Index)
            .ToList();

        // the tiles share a scope of their own: one that took too long may still read with its services, so the next ones and the page go on without them
        var loaded = new List<TileDto>();
        var room = new TileRoom(scopes.CreateAsyncScope());
        try
        {
            foreach (var made in candidates)
            {
                if (room.IsBusy)
                {
                    await room.DisposeAsync();
                    room = new TileRoom(scopes.CreateAsyncScope());
                }

                if (await LoadAsync(made, room, context, ct) is { } tile)
                {
                    loaded.Add(tile);
                }
            }
        }
        finally
        {
            await room.DisposeAsync();
        }

        return loaded;
    }

    /// <summary>One tile with its own time limit; an error or the limit makes a tile "could not be loaded".</summary>
    private async Task<TileDto?> LoadAsync(MadeTile made, TileRoom room, TileContext context, CancellationToken ct)
    {
        var tile = made.Tile;
        using var timeout = new CancellationTokenSource(TileTimeout, host.Clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        try
        {
            using var acting = room.Services.GetRequiredService<IBizHost>().RunAs(host.Actor);
            var loading = RecordParts.Make<ITile>(room.Services, made.Definition.Implementation).LoadAsync(context, linked.Token);
            room.Running = loading;
            var dto = await loading.WaitAsync(linked.Token);
            return dto is null ? null : dto with { Id = tile.Id, Size = tile.Size };
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The tile {Tile} of module {Module} could not be loaded", tile.Id, made.Definition.ModuleId);
            var module = made.Definition.ModuleId == modules.Kernel.Id ? modules.Kernel : modules.Find(made.Definition.ModuleId);
            var title = module is null ? tile.Id : Text.In(context.TextLanguage, module.Module.NameKey);
            return new TileDto(tile.Id, TileKind.Kpi, title)
            {
                Size = tile.Size,
                Failed = true,
                Kpi = new KpiTile("\u2013", Note: Text.In(context.TextLanguage, "home.Tile.Failed")),
            };
        }
    }
}

/// <summary>The scope tiles are loaded in; while the last one still runs it stays open, and goes when that one is done.</summary>
internal sealed class TileRoom(AsyncServiceScope scope) : IAsyncDisposable
{
    public IServiceProvider Services => scope.ServiceProvider;

    /// <summary>The tile loaded last.</summary>
    public Task? Running { get; set; }

    /// <summary>Whether that tile was given up and still runs.</summary>
    public bool IsBusy => Running is { IsCompleted: false };

    public async ValueTask DisposeAsync()
    {
        if (IsBusy)
        {
            _ = LaterAsync(Running!);
            return;
        }

        await scope.DisposeAsync();
    }

    private async Task LaterAsync(Task running)
    {
        await running.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await scope.DisposeAsync();
    }
}

/// <summary>What "Heute" reads of the company.</summary>
internal sealed record CompanyLine(string TimeZone, string Language, string Currency);

/// <summary>A line of the layout as "Heute" reads it.</summary>
internal sealed record LayoutLine(string TileId, int SortOrder, bool Hidden);
