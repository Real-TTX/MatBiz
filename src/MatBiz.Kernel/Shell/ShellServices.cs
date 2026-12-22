using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Shell;

/// <summary>The registration of the menu (K-11).</summary>
internal static class ShellServices
{
    /// <summary>
    /// The entries of the kernel this package brings: "Today" above the areas; "Modules" (K-06), "Connections" (F-05, C-04) and "Settings"
    /// (K-09) in the administration. An entry whose page is not there yet does not show.
    /// </summary>
    public static IReadOnlyList<KernelMenuEntry> Entries { get; } =
    [
        new("today", "kernel.Menu.Today", "/Index", "home", null, MenuPlace.Top, 10),
        new("modules", "kernel.Menu.Modules", "/Settings/Modules", "apps", KernelRights.ModulesManage, MenuPlace.Manage, 10),
        new("connections", "kernel.Menu.Connections", "/Settings/Connections/Index", "plug", null, MenuPlace.Manage, 20) { Condition = typeof(AdministratorsOnly) },

        // the page "Settings" leads to the company's pages too, so its entry stands for them
        new("settings", "kernel.Menu.Settings", "/Settings/Index", "settings", null, MenuPlace.Manage, 30) { Condition = typeof(AnySettings), Also = ["/Company"] },
    ];

    /// <summary>
    /// <see cref="MenuService"/>, the cache of the badges, the fixed order of the areas (<see cref="IMenuAreas"/>, replaced by K-06), the
    /// seam of the pages (<see cref="IMenuPages"/>, the host registers its own first) and the kernel's entries.
    /// </summary>
    public static void AddShell(IServiceCollection services)
    {
        services.TryAddSingleton<MenuBadgeCache>();
        services.TryAddSingleton<IMenuAreas, FixedMenuAreas>();
        services.TryAddSingleton<IMenuPages, EveryMenuPage>();
        foreach (var entry in Entries)
        {
            services.AddKernelMenuEntry(entry);
        }

        services.TryAddScoped(sp => new MenuService(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<IModules>(),
            sp.GetServices<KernelMenuEntry>(),
            sp.GetServices<IMenuBadge>(),
            sp.GetRequiredService<IMenuAreas>(),
            sp.GetRequiredService<IMenuPages>(),
            sp.GetRequiredService<MenuBadgeCache>(),
            sp,
            sp.GetRequiredService<ILogger<MenuService>>()));
    }
}

/// <summary>Only administrators of the installation see the entry (the pages for the whole installation).</summary>
public sealed class AdministratorsOnly : IMenuCondition
{
    public Task<bool> IsVisibleAsync(BizActor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return Task.FromResult(actor.IsAdmin);
    }
}

/// <summary>The entry "Settings" shows when the page "Settings" has an entry for the one who acts (<see cref="SettingsDirectory"/>).</summary>
public sealed class AnySettings(SettingsDirectory directory) : IMenuCondition
{
    public async Task<bool> IsVisibleAsync(BizActor actor, CancellationToken ct) => (await directory.EntriesAsync(ct)).Count > 0;
}
