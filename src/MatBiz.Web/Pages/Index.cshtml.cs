using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Platform;
using MatBiz.Web.Services;

namespace MatBiz.Web.Pages;

/// <summary>The dashboard: the welcome text of the tenant and the tiles of every module that is on and that the person may see.</summary>
public sealed class IndexModel(ModuleRegistry registry, IPlatformContext platform, IServiceProvider services, ISettings settings, ILogger<IndexModel> logger) : PageModelBase
{
    public string? Welcome { get; private set; }

    public List<DashboardTileValue> Tiles { get; } = [];

    public List<RegisteredModule> Modules { get; } = [];

    public async Task OnGetAsync(CancellationToken ct)
    {
        Head("Dashboard", platform.TenantName is { } tenant ? $"{tenant} · {platform.UserName}" : platform.UserName);
        ViewData["Crumbs"] = Array.Empty<(string, string?)>();
        Welcome = settings.Get(PlatformCoreModule.ModuleId, "welcomeText");
        Modules.AddRange(registry.Modules.Where(m => !m.IsCore && registry.IsEnabled(m.Id, platform.TenantId)));

        if (settings.Get(PlatformCoreModule.ModuleId, "showModuleTiles") == "false")
        {
            return;
        }

        foreach (var module in Modules)
        {
            foreach (var type in module.Description.DashboardTiles)
            {
                var tile = (IDashboardTile)services.GetRequiredService(type);
                if (tile.Permission is not null && !platform.Has(tile.Permission))
                {
                    continue;
                }

                try
                {
                    if (await tile.GetAsync(ct) is { } value)
                    {
                        Tiles.Add(value);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // One tile that fails must not take the dashboard with it.
                    logger.LogWarning(ex, "The dashboard tile {Tile} of {Module} failed", type.Name, module.Id);
                    Tiles.Add(new DashboardTileValue(module.Module.Name, "–", "Konnte nicht geladen werden.", module.Module.Icon, Tone: "warn"));
                }
            }
        }

        Tiles.Sort((a, b) => a.Order.CompareTo(b.Order));
    }
}
