using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Shell;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Shell;

/// <summary>
/// The menu as data (K-11) for the one who acts (<see cref="IBizHost.Actor"/>): the entries of the kernel above the areas, one group per
/// area with the entries of the modules that are on in the company and that the person has the right for, and the administration at the
/// end; and the entries of the menu "New". It knows no request, so another host (MatCloud) draws the same menu in its own frame. It asks the
/// database nothing: the state of the modules and the rights are what K-04 and K-05 keep per request; only the badges ask their modules.
/// </summary>
public sealed class MenuService
{
    private readonly IBizHost _host;
    private readonly IModules _modules;
    private readonly IEnumerable<KernelMenuEntry> _entries;
    private readonly IEnumerable<IMenuBadge> _badges;
    private readonly IMenuAreas _areas;
    private readonly IMenuPages _pages;
    private readonly MenuBadgeCache _cache;
    private readonly IServiceProvider _services;
    private readonly ILogger<MenuService> _logger;

    internal MenuService(
        IBizHost host,
        IModules modules,
        IEnumerable<KernelMenuEntry> entries,
        IEnumerable<IMenuBadge> badges,
        IMenuAreas areas,
        IMenuPages pages,
        MenuBadgeCache cache,
        IServiceProvider services,
        ILogger<MenuService> logger)
    {
        _host = host;
        _modules = modules;
        _entries = entries;
        _badges = badges;
        _areas = areas;
        _pages = pages;
        _cache = cache;
        _services = services;
        _logger = logger;
    }

    /// <summary>The menu of the one who acts; empty for nobody.</summary>
    public async Task<MenuDto> BuildAsync(CancellationToken ct = default)
    {
        var actor = _host.Actor;
        if (actor.PersonId is null && !actor.IsAdmin)
        {
            return new MenuDto([], [], []);
        }

        var language = actor.Language;
        var kernel = _entries.GroupBy(e => e.Key, StringComparer.Ordinal).Select(g => g.Last()).ToList();
        var top = await KernelItemsAsync(kernel, MenuPlace.Top, actor, ct);
        var manage = await KernelItemsAsync(kernel, MenuPlace.Manage, actor, ct);

        // only a module with an entry that depends on a feature makes the menu ask for them
        var on = _modules.On(actor.CompanyId);
        var features = on.Any(m => m.Of<MenuEntry>().Any(e => e.Feature is not null)) ? await _modules.FeaturesAsync(actor.CompanyId, ct) : [];
        var leftOut = await _areas.LeftOutAsync([.. on.Select(m => m.Id)], ct);
        var moved = await _areas.MovedAsync(ct);
        var byArea = on
            .SelectMany(m => m.Of<MenuEntry>().Select((entry, index) =>
            {
                // an entry that belongs to the ones of another module stands in front of them, wherever they are
                var beside = on.FirstOrDefault(o => o.Id == entry.BesideModule && o.Of<MenuEntry>().Any());
                return (Module: m, Entry: entry, Index: index, Area: (beside ?? m).Module.Area, Order: beside?.Of<MenuEntry>().Min(e => e.Order) ?? entry.Order, IsGuest: beside is not null);
            }))
            .Where(x => x.Entry.Feature is not { } feature || features.Contains(feature))
            .Where(x => !leftOut.Contains(x.Entry.TitleKey))
            .GroupBy(x => moved.TryGetValue(x.Entry.TitleKey, out var area) ? area : x.Area)
            .ToDictionary(g => g.Key, g => g.ToList());
        var first = (await _areas.FirstAsync(ct)).Select((key, place) => (key, place)).ToDictionary(x => x.key, x => x.place, StringComparer.Ordinal);
        var groups = new List<MenuGroupDto>();
        foreach (var area in await _areas.AreasAsync(ct))
        {
            if (!byArea.TryGetValue(area.Area, out var entries))
            {
                continue;
            }

            var items = entries
                .OrderBy(x => first.GetValueOrDefault(x.Entry.TitleKey, int.MaxValue)).ThenBy(x => x.Order).ThenByDescending(x => x.IsGuest).ThenBy(x => x.Module.Module.Order).ThenBy(x => x.Module.Id, StringComparer.Ordinal).ThenBy(x => x.Index)
                .Select(x => ModuleItem(x.Entry, x.Module.Id, actor, language))
                .OfType<MenuItemDto>()
                .ToList();
            if (items.Count > 0)
            {
                groups.Add(new MenuGroupDto(area.Area, Text.In(language, area.TitleKey), items));
            }
        }

        var menu = new MenuDto(top, groups, manage);
        return await WithBadgesAsync(menu, actor, ct);
    }

    /// <summary>The entries of the menu "New" the one who acts may use, by order: those of the modules that are on in its company.</summary>
    public Task<IReadOnlyList<CreateEntryDto>> CreateEntriesAsync(CancellationToken ct = default)
    {
        var actor = _host.Actor;
        if (actor.PersonId is null && !actor.IsAdmin)
        {
            return Task.FromResult<IReadOnlyList<CreateEntryDto>>([]);
        }

        var order = _modules.On(actor.CompanyId).Select((m, i) => (m.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        IReadOnlyList<CreateEntryDto> entries = [.. _modules.Contributions<CreateEntry>(actor.CompanyId)
            .Where(e => May(actor, e.Right))
            .OrderBy(e => e.Order).ThenBy(e => order.GetValueOrDefault(e.ModuleId, int.MaxValue)).ThenBy(e => e.Href, StringComparer.Ordinal)
            .Select(e => new CreateEntryDto(Text.In(actor.Language, e.TitleKey), e.Href, e.Icon, e.ModuleId))];
        return Task.FromResult(entries);
    }

    private async Task<IReadOnlyList<MenuItemDto>> KernelItemsAsync(List<KernelMenuEntry> entries, MenuPlace place, BizActor actor, CancellationToken ct)
    {
        var items = new List<MenuItemDto>();
        foreach (var entry in entries.Where(e => e.Place == place).OrderBy(e => e.Order).ThenBy(e => e.Key, StringComparer.Ordinal))
        {
            if (!_pages.Exists(entry.Page) || (entry.Permission is { } right && (actor.CompanyId is null || !actor.Has(right))))
            {
                continue;
            }

            if (entry.Condition is { } type && !await ((IMenuCondition)_services.GetRequiredService(type)).IsVisibleAsync(actor, ct))
            {
                continue;
            }

            items.Add(new MenuItemDto(entry.Key, Text.In(actor.Language, entry.TitleKey), entry.Href, entry.Icon, KernelManifest.ModuleId, null, [], entry.Also));
        }

        return items;
    }

    /// <summary>The item of a module's entry; null when the person may not see it or when it is a parent without a visible child.</summary>
    private static MenuItemDto? ModuleItem(MenuEntry entry, string moduleId, BizActor actor, string language)
    {
        if (!May(actor, entry.Right))
        {
            return null;
        }

        // submenus go one level deep (SHELL-13): what is below a child is not drawn
        var declared = entry.Children ?? [];
        var children = declared
            .Where(c => May(actor, c.Right))
            .OrderBy(c => c.Order)
            .Select(c => new MenuItemDto(c.TitleKey, Text.In(language, c.TitleKey), c.Href, null, moduleId, null, [], []))
            .ToList();
        if (declared.Count > 0 && children.Count == 0)
        {
            return null;
        }

        return new MenuItemDto(entry.TitleKey, Text.In(language, entry.TitleKey), entry.Href, entry.Icon, moduleId, null, children, []);
    }

    private static bool May(BizActor actor, string? right) => right is null || actor.Has(right);

    /// <summary>The badges of the items that are shown; one that fails is left out.</summary>
    private async Task<MenuDto> WithBadgesAsync(MenuDto menu, BizActor actor, CancellationToken ct)
    {
        var shown = menu.AllItems.Select(i => i.Href).ToHashSet(StringComparer.Ordinal);
        var found = new Dictionary<string, MenuBadge>(StringComparer.Ordinal);
        var now = _host.Clock.GetUtcNow();
        foreach (var provider in _badges.Where(b => shown.Contains(b.Href)))
        {
            if (!_cache.TryGet(actor, provider.Href, now, out var badge))
            {
                try
                {
                    badge = await provider.GetAsync(ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // the menu is drawn on every page: a broken count must not break it
                    _logger.LogWarning(ex, "The badge of {Href} failed.", provider.Href);
                    badge = null;
                }

                _cache.Keep(actor, provider.Href, badge, now);
            }

            if (badge is not null)
            {
                found[provider.Href] = badge;
            }
        }

        if (found.Count == 0)
        {
            return menu;
        }

        return new MenuDto(
            [.. menu.Top.Select(Badged)],
            [.. menu.Groups.Select(g => g with { Items = [.. g.Items.Select(Badged)] })],
            [.. menu.Manage.Select(Badged)]);

        MenuItemDto Badged(MenuItemDto item) => item with
        {
            Badge = found.TryGetValue(item.Href, out var badge) ? badge.ToDto() : item.Badge,
            Children = [.. item.Children.Select(Badged)],
        };
    }
}

/// <summary>Which item of the menu belongs to an address (port of generation 2's <c>Navigation.ActiveHref</c>).</summary>
public static class MenuPaths
{
    /// <summary>
    /// The address of the item that belongs to <paramref name="path"/>: the longest address of a page of the menu (no parent) that is the
    /// path or comes before it (<c>/sample</c> for <c>/sample/Edit</c>, <c>/</c> only for <c>/</c>); else the longest of the further
    /// addresses (<see cref="MenuItemDto.Also"/>), as the address of its item; null when none fits.
    /// </summary>
    public static string? ActiveHref(MenuDto menu, string? path)
    {
        ArgumentNullException.ThrowIfNull(menu);
        var normalized = string.IsNullOrEmpty(path) ? "/" : path.Length > 1 ? path.TrimEnd('/') : path;
        var pages = menu.AllItems.Where(i => !i.IsParent).ToList();
        var direct = pages.Select(i => i.Href).Where(href => Fits(href, normalized)).OrderByDescending(href => href.Length).FirstOrDefault();
        if (direct is not null)
        {
            return direct;
        }

        return pages
            .SelectMany(i => i.Also.Where(also => Fits(also, normalized)).Select(also => (Item: i.Href, Length: also.Length)))
            .OrderByDescending(x => x.Length)
            .Select(x => x.Item)
            .FirstOrDefault();
    }

    /// <summary>The item of <see cref="ActiveHref"/>; null when none fits.</summary>
    public static MenuItemDto? ActiveItem(MenuDto menu, string? path) =>
        ActiveHref(menu, path) is { } href ? menu.AllItems.FirstOrDefault(i => !i.IsParent && i.Href == href) : null;

    private static bool Fits(string href, string path)
    {
        var address = href.Split('?', '#')[0];
        address = address.Length > 1 ? address.TrimEnd('/') : address;
        return address == "/"
            ? path == "/"
            : string.Equals(path, address, StringComparison.OrdinalIgnoreCase) || path.StartsWith(address + "/", StringComparison.OrdinalIgnoreCase);
    }
}
