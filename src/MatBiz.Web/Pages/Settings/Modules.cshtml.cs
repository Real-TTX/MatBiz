using MatBiz.Contracts;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Shell;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Texts;
using MatBiz.Pos.Business;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings;

/// <summary>
/// The page "Module" (<c>/Settings/Modules</c>, K-06): the industries as cards (the company's marked, "own choice" last), each leading to its
/// preview; the core modules as rows and the extensions as tiles, each with a switch that sends its form; a module that an enabled one needs
/// is locked and says why; one that needs others that are off asks first (<c>?ask=id</c>). "Vorschau des Menüs" shows the menu of
/// <see cref="MenuService"/> in a dialog. Every member of the company reads it; switching needs <see cref="KernelRights.ModulesManage"/>.
/// </summary>
public sealed class ModulesModel(IBizHost host, EditionService editions, ModuleCatalogService modules, MenuService menus, SaleService sales) : SettingsPageModel(host)
{
    /// <summary>The filter of the extensions: everything, the recommended ones or those that are on.</summary>
    public static IReadOnlyList<string> Filters { get; } = ["all", "recommended", "on"];

    /// <summary>The filter of the extensions (<c>all</c>, <c>recommended</c>, <c>on</c>).</summary>
    [BindProperty(SupportsGet = true)]
    public string? Filter { get; set; }

    /// <summary>The module whose requirements the page asks about.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Ask { get; set; }

    public IReadOnlyList<EditionDto> Editions { get; private set; } = [];

    public CompanyEditionDto? Current { get; private set; }

    public IReadOnlyList<ModuleCardDto> Modules { get; private set; } = [];

    public MenuDto Menu { get; private set; } = new([], [], []);

    /// <summary>Whether the till is only for practice in the country of the company (E-10: nobody signs its receipts yet).</summary>
    public bool TillIsPractice { get; private set; }

    /// <summary>Whether the actor may switch and apply.</summary>
    public bool CanManage => Host.Actor.Has(KernelRights.ModulesManage);

    /// <summary>The filter in effect.</summary>
    public string ActiveFilter => Filters.Contains(Filter) ? Filter! : "all";

    public IReadOnlyList<ModuleCardDto> Core => [.. Modules.Where(m => m.Tier == ModuleTier.Core)];

    public IReadOnlyList<ModuleCardDto> Extensions => [.. Modules.Where(m => m.Tier == ModuleTier.Extension)];

    /// <summary>The extensions the filter shows, the recommended ones first.</summary>
    public IReadOnlyList<ModuleCardDto> Recommended => [.. Extensions.Where(m => m.IsRecommended && Shown(m))];

    /// <summary>The other extensions the filter shows.</summary>
    public IReadOnlyList<ModuleCardDto> Others => [.. Extensions.Where(m => !m.IsRecommended && Shown(m))];

    /// <summary>The module the page asks about; null for none.</summary>
    public ModuleCardDto? Asking => Ask is null ? null : Modules.FirstOrDefault(m => m.Id == Ask && !m.IsOn && m.Missing.Count > 0);

    /// <summary>The name of the company's industry when it has one (not own choice).</summary>
    public string? EditionName => Current is { IsOwnChoice: false, IsKnown: true } current ? current.Name : null;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Host.Actor.CompanyId is null)
        {
            return NotFound();
        }

        Editions = await editions.ListAsync(ct);
        Current = await editions.CurrentAsync(ct);
        Modules = await modules.ListAsync(ct);
        Menu = await menus.BuildAsync(ct);
        TillIsPractice = await sales.IsPracticeAsync(ct);
        return Page();
    }

    /// <summary>Switches <paramref name="id"/> on (<paramref name="on"/>) or off; switching on asks first when something it needs is off.</summary>
    public async Task<IActionResult> OnPostSwitchAsync(string id, bool on, bool withRequirements, CancellationToken ct)
    {
        if (Refuse(KernelRights.ModulesManage) is { } refused)
        {
            return refused;
        }

        try
        {
            if (on)
            {
                var card = (await modules.ListAsync(ct)).FirstOrDefault(m => m.Id == id);
                if (card is { IsOn: false, Missing.Count: > 0 } && !withRequirements)
                {
                    return RedirectToPage(new { filter = Filter, ask = id });
                }

                card = await modules.EnableAsync(id, withRequirements: true, ct);
                Flash(Text.T("modules.Switched.On", card.Name));
            }
            else
            {
                var card = await modules.DisableAsync(id, ct);
                Flash(Text.T("modules.Switched.Off", card.Name));
            }
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return RedirectToPage(new { filter = Filter });
    }

    /// <summary>The text of a lock: "wird von Rechnungen gebraucht".</summary>
    public static string LockText(ModuleCardDto module) =>
        Text.T("modules.Locked", string.Join(", ", module.LockedBy));

    /// <summary>The question before switching on what needs more: "Kasse braucht Zahlungen. Beide einschalten?"</summary>
    public static string AskText(ModuleCardDto module) =>
        Text.T(module.Missing.Count == 1 ? "modules.Ask.Both" : "modules.Ask.All", module.Name, string.Join(", ", module.MissingNames));

    /// <summary>The menu of the dialog: the entries above the areas, each area, the administration (an empty group is left out).</summary>
    public IReadOnlyList<(string? Title, IReadOnlyList<MenuItemDto> Items)> PreviewGroups
    {
        get
        {
            var groups = new List<(string? Title, IReadOnlyList<MenuItemDto> Items)> { (null, Menu.Top) };
            groups.AddRange(Menu.Groups.Select(g => ((string?)g.Title, g.Items)));
            groups.Add((Text.T("modules.MenuPreview.Manage"), Menu.Manage));
            return [.. groups.Where(g => g.Items.Count > 0)];
        }
    }

    /// <summary>The groups of the extensions: those the industry recommends, then the others (an empty group is left out).</summary>
    public IReadOnlyList<(string Id, string Title, IReadOnlyList<ModuleCardDto> Modules)> ExtensionGroups =>
    [
        .. new List<(string Id, string Title, IReadOnlyList<ModuleCardDto> Modules)>
        {
            ("recommended", EditionName is { } name ? Text.T("modules.Extensions.RecommendedFor", name) : Text.T("modules.Extensions.Recommended"), Recommended),
            ("others", Text.T("modules.Extensions.Others"), Others),
        }.Where(g => g.Modules.Count > 0),
    ];

    /// <summary>What the switch of <paramref name="module"/> needs.</summary>
    public ModuleSwitchView SwitchOf(ModuleCardDto module) => new(module, CanManage, Filter);

    private bool Shown(ModuleCardDto module) => ActiveFilter switch
    {
        "recommended" => module.IsRecommended,
        "on" => module.IsOn,
        _ => true,
    };
}

/// <summary>The switch of a module (<c>_ModuleSwitch</c>).</summary>
/// <param name="Module">The module.</param>
/// <param name="CanManage">Whether the actor may switch.</param>
/// <param name="Filter">The filter of the page, kept after switching.</param>
public sealed record ModuleSwitchView(ModuleCardDto Module, bool CanManage, string? Filter);
