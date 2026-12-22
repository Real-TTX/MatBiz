using System.Text.Json.Serialization;
using MatBiz.Contracts.Modules;

namespace MatBiz.Contracts.Shell;

/// <summary>The tone of a badge in the menu, after its meaning (SHELL-14): MatUi's <c>mat-nav__badge--&lt;tone&gt;</c>; as text in JSON.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MenuBadgeTone>))]
public enum MenuBadgeTone
{
    /// <summary>The accent: something to look at, nothing wrong.</summary>
    Accent = 0,

    /// <summary>All good.</summary>
    Ok = 1,

    /// <summary>A note.</summary>
    Info = 2,

    /// <summary>Needs attention soon.</summary>
    Warn = 3,

    /// <summary>Something is wrong or overdue.</summary>
    Error = 4,

    /// <summary>A plain count without meaning.</summary>
    Plain = 5,
}

/// <summary>A badge at the right end of a menu item: a count (<c>99+</c> above 99) or a dot (empty <paramref name="Text"/>).</summary>
/// <param name="Text">The count as text; empty for a dot.</param>
/// <param name="Tone">The tone after its meaning.</param>
/// <param name="Label">What it means, for screen readers (<c>3 overdue</c>); null for none.</param>
public sealed record MenuBadgeDto(string Text, MenuBadgeTone Tone, string? Label)
{
    /// <summary>Whether it is a dot without a count.</summary>
    [JsonIgnore]
    public bool IsDot => Text.Length == 0;
}

/// <summary>An item of the menu (K-11): a page, or with <paramref name="Children"/> the parent of a submenu one level deep (SHELL-13).</summary>
/// <param name="Key">A key that stays the same between requests (the text key of a module's entry, the key of a kernel entry).</param>
/// <param name="Title">The title in the language of the reader.</param>
/// <param name="Href">The address in the web; a parent keeps the address its module gave it.</param>
/// <param name="Icon">An icon of the MatUi sprite; null for a child.</param>
/// <param name="ModuleId">The module of the entry; <c>kernel</c> for an entry of the kernel.</param>
/// <param name="Badge">Its badge; null for none.</param>
/// <param name="Children">The items below it; empty for a page.</param>
/// <param name="Also">
/// Further addresses the item stands for when no item has them (the entry "Settings" for the company's pages under <c>/Company</c>); empty
/// for none.
/// </param>
public sealed record MenuItemDto(
    string Key,
    string Title,
    string Href,
    string? Icon,
    string ModuleId,
    MenuBadgeDto? Badge,
    IReadOnlyList<MenuItemDto> Children,
    IReadOnlyList<string> Also)
{
    /// <summary>Whether it is the parent of a submenu.</summary>
    [JsonIgnore]
    public bool IsParent => Children.Count > 0;
}

/// <summary>A group of the menu: one area (Sales, Goods, Finance, Operations) with the entries of the modules that are on there.</summary>
/// <param name="Area">The area.</param>
/// <param name="Title">Its title in the language of the reader (and in the words of the company's industry, K-06).</param>
/// <param name="Items">Its items, by order.</param>
public sealed record MenuGroupDto(ModuleArea Area, string Title, IReadOnlyList<MenuItemDto> Items);

/// <summary>
/// The menu of the one who acts (<c>GET /api/apps/v1/menu</c>, K-11): the entries of the kernel above the areas, a group per area with the
/// entries of the modules that are on in the company and that the person has the right for, and the administration at the end.
/// </summary>
/// <param name="Top">The entries of the kernel above the areas ("Today").</param>
/// <param name="Groups">One group per area with a visible entry, in the order of the areas.</param>
/// <param name="Manage">The administration at the end ("Modules", "Connections", "Settings").</param>
public sealed record MenuDto(IReadOnlyList<MenuItemDto> Top, IReadOnlyList<MenuGroupDto> Groups, IReadOnlyList<MenuItemDto> Manage)
{
    /// <summary>Every item, parents and children included, in the order of the menu.</summary>
    [JsonIgnore]
    public IEnumerable<MenuItemDto> AllItems =>
        Top.Concat(Groups.SelectMany(g => g.Items)).Concat(Manage).SelectMany(i => i.Children.Prepend(i));
}

/// <summary>An entry of the menu "New" (K-11): a page that creates a record.</summary>
/// <param name="Title">The title in the language of the reader.</param>
/// <param name="Href">The page in the web.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="ModuleId">The module of the entry.</param>
public sealed record CreateEntryDto(string Title, string Href, string Icon, string ModuleId);
