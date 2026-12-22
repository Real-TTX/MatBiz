using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings;

/// <summary>The settings of a module (<c>/Settings/Module?id=…&amp;level=…</c>), drawn from what it declared; the kernel's own are on <c>/Settings/General</c>.</summary>
public sealed class ModuleModel(SettingsService settings, IModules modules) : SettingsFormPageModel(settings)
{
    /// <summary>The id of the module.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Id { get; set; }

    /// <summary>The name of the module in the language of the request.</summary>
    public string Name => modules.Find(Id) is { } module ? Text.T(module.Module.NameKey) : Id ?? string.Empty;

    // the kernel is no module here: its page is "General" (an empty id finds no module and answers 404)
    protected override string ModuleId => modules.Find(Id)?.Id ?? string.Empty;

    protected override string PageUrl => "/Settings/Module?id=" + Uri.EscapeDataString(Id ?? string.Empty);
}
