using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Rights;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Platform;

/// <summary>
/// What MatBiz tells the Mat platform about itself (C-01), without a type of MatPlatform: the host's <c>AppPlatform</c> turns it into the description of
/// <c>GET /api</c> and the answers of <c>/api/state</c>, <c>/api/health</c> and <c>/api/widgets</c>. It speaks for the installation, not for one company: a
/// module counts as on when it is on in at least one active company (ARCHITECTURE 4.2: a module that is off everywhere is missing here too).
/// </summary>
public interface IPlatformCatalog
{
    /// <summary>The modules that are on in at least one active company, in the order of the register.</summary>
    Task<IReadOnlyList<string>> ModulesOnAsync(CancellationToken ct = default);

    /// <summary>The rights of the kernel and of every module that is on somewhere, with the roles of the installation that have them.</summary>
    Task<IReadOnlyList<PlatformPermission>> PermissionsAsync(CancellationToken ct = default);

    /// <summary>The entries of the menu "New" of the modules that are on somewhere, in the order of the menu, at most <see cref="PlatformCatalog.MostQuickActions"/>.</summary>
    Task<IReadOnlyList<PlatformQuickAction>> QuickActionsAsync(CancellationToken ct = default);

    /// <summary>The tiles as the description names them (the values of the last read are of no meaning); kept for <see cref="PlatformCatalog.Hold"/>.</summary>
    Task<IReadOnlyList<PlatformValue>> TilesAsync(CancellationToken ct = default);

    /// <summary>The values of every <see cref="IPlatformStateSource"/> of the kernel and of the modules that are on somewhere, read now.</summary>
    Task<IReadOnlyList<PlatformValue>> StateAsync(CancellationToken ct = default);

    /// <summary>What every <see cref="IPlatformHealthSource"/> finds wrong now.</summary>
    Task<IReadOnlyList<PlatformProblem>> ProblemsAsync(CancellationToken ct = default);

    /// <summary>The list widgets there are (<see cref="IPlatformListSource"/>).</summary>
    Task<IReadOnlyList<PlatformList>> ListsAsync(CancellationToken ct = default);

    /// <summary>The rows of the list widget <paramref name="id"/>, at most <see cref="PlatformCatalog.MostRows"/>; null when there is no such widget.</summary>
    Task<IReadOnlyList<PlatformListRow>?> ListAsync(string id, CancellationToken ct = default);
}

/// <summary>
/// <see cref="IPlatformCatalog"/> over the register of the modules. The ids of the active companies and the tiles are kept for <see cref="Hold"/>; a switch
/// of a module (or a new company, a restore) makes it read them anew at the next call. The sources are asked in a scope of their own as the system of the
/// installation; a source that fails is left out and logged.
/// </summary>
internal sealed class PlatformCatalog(ModuleRegistry modules, IServiceScopeFactory scopes, TimeProvider clock, ILogger<PlatformCatalog> logger)
    : IPlatformCatalog, IDatabaseCache
{
    /// <summary>How long the companies and the tiles are kept.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(30);

    /// <summary>The most entries of the menu of the launcher.</summary>
    public const int MostQuickActions = 6;

    /// <summary>The most rows of a list widget (the platform contract).</summary>
    public const int MostRows = 8;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private Snapshot? _snapshot;

    public async Task<IReadOnlyList<string>> ModulesOnAsync(CancellationToken ct = default) =>
        [.. (await OnAsync(ct)).Select(m => m.Id)];

    public async Task<IReadOnlyList<PlatformPermission>> PermissionsAsync(CancellationToken ct = default)
    {
        var member = Rights.RoleRules.Standard.First(r => r.Key == Rights.RoleRules.MemberRole).Level;
        return [.. modules.Kernel.Of<RightDefinition>().Concat((await OnAsync(ct)).SelectMany(m => m.Of<RightDefinition>()))
            .Select(r => new PlatformPermission(r.Key, r.LabelKey, r.HintKey, r.Level <= member ? [PlatformRoles.Admin, PlatformRoles.User] : [PlatformRoles.Admin]))];
    }

    public async Task<IReadOnlyList<PlatformQuickAction>> QuickActionsAsync(CancellationToken ct = default)
    {
        var on = await OnAsync(ct);
        var order = on.Select((m, i) => (m.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);

        // the order of the menu "New" (K-11, MenuService.CreateEntriesAsync): its place, then the module, then the address
        return [.. modules.Kernel.Of<CreateEntry>().Concat(on.SelectMany(m => m.Of<CreateEntry>()))
            .OrderBy(e => e.Order).ThenBy(e => order.GetValueOrDefault(e.ModuleId, -1)).ThenBy(e => e.Href, StringComparer.Ordinal)
            .Take(MostQuickActions)
            .Select(e => new PlatformQuickAction(e.TitleKey, e.Href, e.Icon, e.ModuleId))];
    }

    public async Task<IReadOnlyList<PlatformValue>> TilesAsync(CancellationToken ct = default) => (await SnapshotAsync(ct)).Tiles;

    public async Task<IReadOnlyList<PlatformValue>> StateAsync(CancellationToken ct = default) => await StateAsync(await CompaniesAsync(ct), ct);

    public async Task<IReadOnlyList<PlatformProblem>> ProblemsAsync(CancellationToken ct = default)
    {
        var on = await ModulesOnAsync(ct);
        return await AskAsync<IPlatformHealthSource, PlatformProblem>(s => Belongs(s.Module, on), (s, c) => s.CheckAsync(c), ct);
    }

    public async Task<IReadOnlyList<PlatformList>> ListsAsync(CancellationToken ct = default)
    {
        var on = await ModulesOnAsync(ct);
        await using var scope = scopes.CreateAsyncScope();
        return [.. scope.ServiceProvider.GetServices<IPlatformListSource>().Where(s => Belongs(s.Module, on)).Select(s => new PlatformList(s.Id, s.LabelKey, s.Icon, s.Url))];
    }

    public async Task<IReadOnlyList<PlatformListRow>?> ListAsync(string id, CancellationToken ct = default)
    {
        var on = await ModulesOnAsync(ct);
        await using var scope = scopes.CreateAsyncScope();
        var source = scope.ServiceProvider.GetServices<IPlatformListSource>().FirstOrDefault(s => s.Id == id && Belongs(s.Module, on));
        if (source is null)
        {
            return null;
        }

        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
        {
            return [.. (await source.ReadAsync(ct)).Take(MostRows)];
        }
    }

    /// <summary>Forgets the companies and the tiles (a restore replaced the database).</summary>
    public void Clear() => _snapshot = null;

    // ------------------------------------------------------------------------------------------------------------- inside

    private async Task<IReadOnlyList<ModuleManifest>> OnAsync(CancellationToken ct)
    {
        var companies = (await SnapshotAsync(ct)).Companies;
        return [.. modules.All.Where(m => companies.Any(c => modules.IsOn(m.Id, c)))];
    }

    private static bool Belongs(string module, IReadOnlyList<string> on) => string.IsNullOrEmpty(module) || on.Contains(module, StringComparer.Ordinal);

    private async Task<Snapshot> SnapshotAsync(CancellationToken ct)
    {
        var version = modules.Version;
        var now = clock.GetUtcNow();
        if (_snapshot is { } kept && kept.Version == version && kept.Until > now)
        {
            return kept;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (_snapshot is { } other && other.Version == version && other.Until > now)
            {
                return other;
            }

            var companies = await CompaniesAsync(ct);
            var tiles = await StateAsync(companies, ct);
            var snapshot = new Snapshot(version, clock.GetUtcNow() + Hold, companies ?? [], tiles);
            _snapshot = snapshot;
            return snapshot;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The ids of the active companies; null when the database cannot be read.</summary>
    private async Task<IReadOnlyList<long>?> CompaniesAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
            {
                return await scope.ServiceProvider.GetRequiredService<KernelDbContext>().Set<Company>().AsNoTracking()
                    .Where(c => c.IsActive).OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // without the database the platform still gets the kernel's description (the health says the rest)
            logger.LogWarning(ex, "The companies for the platform's description could not be read.");
            return null;
        }
    }

    /// <summary>The kernel's own values (companies, modules) and those of every source of the kernel and of the modules that are on somewhere.</summary>
    private async Task<IReadOnlyList<PlatformValue>> StateAsync(IReadOnlyList<long>? companies, CancellationToken ct)
    {
        var on = companies is null ? [] : modules.All.Where(m => companies.Any(c => modules.IsOn(m.Id, c))).Select(m => m.Id).ToList();
        List<PlatformValue> values = companies is null
            ? []
            :
            [
                new(PlatformTiles.Companies, "platform.Value.Companies", PlatformValueKinds.Number, "briefcase", (long)companies.Count),
                new(PlatformTiles.ModulesOn, "platform.Value.ModulesOn", PlatformValueKinds.Number, "grid", (long)on.Count),
            ];
        values.AddRange(await AskAsync<IPlatformStateSource, PlatformValue>(s => Belongs(s.Module, on), (s, c) => s.ReadAsync(c), ct));
        return values;
    }

    private async Task<IReadOnlyList<TResult>> AskAsync<TSource, TResult>(
        Func<TSource, bool> wanted, Func<TSource, CancellationToken, Task<IReadOnlyList<TResult>>> ask, CancellationToken ct)
        where TSource : class
    {
        await using var scope = scopes.CreateAsyncScope();
        var results = new List<TResult>();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
        {
            foreach (var source in scope.ServiceProvider.GetServices<TSource>().Where(wanted))
            {
                try
                {
                    results.AddRange(await ask(source, ct));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "The platform source {Source} failed.", source.GetType().Name);
                }
            }
        }

        return results;
    }

    private sealed record Snapshot(long Version, DateTimeOffset Until, IReadOnlyList<long> Companies, IReadOnlyList<PlatformValue> Tiles);
}
