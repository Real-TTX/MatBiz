using MatBiz.Host.Backup;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Platform;
using MatPlatform;

namespace MatBiz.Host.Platform;

/// <summary>
/// What the description of MatBiz depends on besides the language (C-01): the rights, entries and tiles of the modules that are on somewhere
/// (<see cref="IPlatformCatalog"/>), the list widgets, whether a backup plan exists (the action <c>backupNow</c>) and <c>MAT_PUBLIC_URL</c>.
/// </summary>
/// <param name="Permissions">The rights for <c>o.Permission</c>.</param>
/// <param name="QuickActions">The entries of the menu of the launcher.</param>
/// <param name="Tiles">The tiles of the kernel, the host and the modules.</param>
/// <param name="Lists">The list widgets.</param>
/// <param name="CanBackUp">Whether an active backup plan exists.</param>
/// <param name="PublicUrl">The value of <c>MAT_PUBLIC_URL</c>; null while it is not set.</param>
internal sealed record PlatformFacts(
    IReadOnlyList<PlatformPermission> Permissions,
    IReadOnlyList<PlatformQuickAction> QuickActions,
    IReadOnlyList<PlatformValue> Tiles,
    IReadOnlyList<PlatformList> Lists,
    bool CanBackUp,
    string? PublicUrl)
{
    /// <summary>Nothing known (the start, before the services exist, and tests without the app): the description of the host alone.</summary>
    public static PlatformFacts None { get; } = new([], [], [], [], false, null);
}

/// <summary>
/// Gathers the <see cref="PlatformFacts"/> for each description. MatPlatform calls the description synchronously for every request of <c>/api</c>, so the
/// facts are read through caches: the catalogue keeps its part for 30 seconds (and reads anew after a switch of a module), the backup plans are kept as long.
/// </summary>
internal sealed class PlatformDescription(IPlatformCatalog catalog, IServiceScopeFactory scopes, MatPlatformSettings settings, TimeProvider clock, ILogger<PlatformDescription> logger)
{
    /// <summary>How long the answer about the plans is kept: as long as the catalogue keeps its part.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(30);

    private (DateTimeOffset Until, bool CanBackUp)? _plans;

    /// <summary>The facts now; the waiting is short (cached) and ASP.NET Core has no synchronisation context to block.</summary>
    public PlatformFacts Current() => CurrentAsync(CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>The facts now.</summary>
    public async Task<PlatformFacts> CurrentAsync(CancellationToken ct)
    {
        return new PlatformFacts(
            await catalog.PermissionsAsync(ct),
            await catalog.QuickActionsAsync(ct),
            await catalog.TilesAsync(ct),
            await catalog.ListsAsync(ct),
            await CanBackUpAsync(ct),
            settings.AppPublicUrl);
    }

    private async Task<bool> CanBackUpAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (_plans is { } kept && kept.Until > now)
        {
            return kept.CanBackUp;
        }

        bool any;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
            {
                any = (await scope.ServiceProvider.GetRequiredService<IBackupPlans>().ListAsync(ct)).Any(p => p.IsEnabled);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The backup plans for the platform's description could not be read.");
            any = false;
        }

        _plans = (now + Hold, any);
        return any;
    }
}
