using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Events;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data;
using MatBiz.Web.Platform;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Pages.Admin.Modules;

/// <summary>
/// The modules of the installation (built in and from plugins) and whether each is on in the active tenant. A module that is off has no menu entries,
/// its pages and its API answer 404, its tiles and search are gone; its data stays.
/// </summary>
public sealed class IndexModel(ModuleRegistry registry, IDbContextFactory<PlatformDbContext> factory, IPlatformContext platform, IEventPublisher events, IAuditLog audit)
    : PageModelBase
{
    public sealed record Row(RegisteredModule Module, bool Enabled, bool HasSettings, IReadOnlyList<string> NeededBy);

    public List<Row> Rows { get; } = [];

    public IReadOnlyList<ModuleFailure> Failures => registry.Failures;

    public string? TenantName => platform.TenantName;

    public void OnGet() => Load();

    public async Task<IActionResult> OnPostToggleAsync(string id, bool enabled, CancellationToken ct)
    {
        if (platform.TenantId is not { } tenant)
        {
            FlashError("Wähle zuerst einen Mandanten.");
            return RedirectToPage();
        }

        var problem = await registry.SetEnabledAsync(factory, tenant, id, enabled, ct);
        if (problem is not null)
        {
            FlashError(problem);
            return RedirectToPage();
        }

        await events.PublishAsync(PlatformCoreModule.Events.ModuleSwitched, 1, new PlatformCoreModule.ModuleSwitchedPayload(id, enabled), ct);
        await audit.WriteAsync(enabled ? "module.enabled" : "module.disabled", "Module", null, $"{id} im Mandanten {platform.TenantName}", ct);
        Flash($"{registry.Find(id)?.Module.Name} ist {(enabled ? "eingeschaltet" : "ausgeschaltet")}.");
        return RedirectToPage();
    }

    private void Load()
    {
        Head("Module", platform.TenantName is { } t ? $"Eingeschaltet im Mandanten {t}. Wechsle den Mandanten im Menü, um einen anderen einzustellen." : "Kein Mandant gewählt.",
            ("Administration", null), ("Module", null));
        foreach (var module in registry.Modules)
        {
            var neededBy = registry.Modules.Where(m => m.Module.DependsOn.Contains(module.Id)).Select(m => m.Module.Name).ToList();
            Rows.Add(new Row(module, registry.IsEnabled(module.Id, platform.TenantId), module.Description.Settings.Count > 0, neededBy));
        }
    }
}
