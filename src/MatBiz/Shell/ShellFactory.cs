using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Shell;
using MatBiz.Host.Accounts.Web;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Notifications;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Shell;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Host.Shell;

/// <summary>
/// Everything the layout draws around a page (K-11): the menu of the modules, the entries of "New", the company and the companies to switch
/// to, the person with its role and theme, whether there is a search, and the item of the current page.
/// </summary>
public sealed class ShellModel
{
    /// <summary>The menu of the one who acts.</summary>
    public required MenuDto Menu { get; init; }

    /// <summary>The address of the item of the current page; null when no item fits.</summary>
    public string? ActiveHref { get; init; }

    /// <summary>The entries of the menu "New"; without one there is no button.</summary>
    public IReadOnlyList<CreateEntryDto> Creates { get; init; } = [];

    /// <summary>The companies the person may work in, by name (the current one marked).</summary>
    public IReadOnlyList<CompanyChoiceDto> Companies { get; init; } = [];

    /// <summary>The company of the request; null for none.</summary>
    public CompanyChoiceDto? Company => Companies.FirstOrDefault(c => c.IsCurrent);

    /// <summary>The second line under the company's name (its industry, K-06); null for none.</summary>
    public string? CompanyLine { get; init; }

    /// <summary>Whether the person can switch between companies (SHELL-15): more than one to choose, or none chosen yet.</summary>
    public bool HasSwitcher => Companies.Count > 1 || (Companies.Count == 1 && Company is null);

    /// <summary>The name of the person.</summary>
    public string UserName { get; init; } = string.Empty;

    /// <summary>The line under the name: "Administrator", the roles in the company, or the address.</summary>
    public string UserRole { get; init; } = string.Empty;

    /// <summary>The address of the person; null when the host does not know it.</summary>
    public string? UserEmail { get; init; }

    /// <summary>Whether somebody is signed in (the account block shows only then).</summary>
    public bool HasUser { get; init; }

    /// <summary>The theme the person chose: <c>system</c>, <c>light</c> or <c>dark</c>.</summary>
    public string Theme { get; init; } = "system";

    /// <summary>Whether the page <c>/Search</c> exists (K-13): only then is the search field in the header bar.</summary>
    public bool HasSearch { get; init; }

    /// <summary>The unread notifications of the person (K-17): the count of the bell; null without a bell (no person, no company, no page /Notifications).</summary>
    public int? UnreadNotifications { get; init; }

    /// <summary>The initials of <see cref="UserName"/> for the avatar.</summary>
    public string Initials => InitialsOf(UserName);

    /// <summary>The item of the current page; null when none fits.</summary>
    public MenuItemDto? ActiveItem => ActiveHref is null ? null : Menu.AllItems.FirstOrDefault(i => !i.IsParent && i.Href == ActiveHref);

    /// <summary>The group (area) the item of the current page stands in; null for an entry of the kernel or none.</summary>
    public MenuGroupDto? ActiveGroup =>
        ActiveHref is null ? null : Menu.Groups.FirstOrDefault(g => g.Items.Any(i => i.Href == ActiveHref || i.Children.Any(c => c.Href == ActiveHref)));

    /// <summary>
    /// The breadcrumb of a page that sets none: the area (without a link) and the item, then the page's title when the page is below the
    /// item; only the title when no item fits.
    /// </summary>
    public IReadOnlyList<(string Text, string? Url)> DefaultCrumbs(string title, string path)
    {
        if (ActiveItem is not { } item)
        {
            return [(title, null)];
        }

        var crumbs = new List<(string Text, string? Url)>();
        if (ActiveGroup is { } group)
        {
            crumbs.Add((group.Title, null));
        }

        var parent = Menu.AllItems.FirstOrDefault(i => i.IsParent && i.Children.Any(c => c.Href == item.Href));
        if (parent is not null)
        {
            crumbs.Add((parent.Title, null));
        }

        // an entry may carry a filter in its address (/contacts?role=customer): the page with the entry's name is the entry itself, not a page below it
        var at = path.Length > 1 ? path.TrimEnd('/') : path;
        var here = string.Equals(at, item.Href, StringComparison.OrdinalIgnoreCase)
            || (string.Equals(at, item.Href.Split('?')[0], StringComparison.OrdinalIgnoreCase) && title == item.Title);
        if (here)
        {
            crumbs.Add((item.Title, null));
        }
        else
        {
            crumbs.Add((item.Title, item.Href));
            crumbs.Add((title, null));
        }

        return crumbs;
    }

    /// <summary>The badge a closed parent shows: the sum of its children's.</summary>
    public static MenuBadgeDto? SumOfChildren(MenuItemDto parent)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return parent.Badge is null ? MenuBadge.Sum(parent.Children.Select(c => MenuBadge.From(c.Badge)))?.ToDto() : null;
    }

    /// <summary>The initials of a name: the first letters of its first and its last word, upper case.</summary>
    public static string InitialsOf(string? name)
    {
        var words = (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length switch
        {
            0 => "?",
            1 => words[0][..1].ToUpperInvariant(),
            _ => string.Concat(words[0][..1], words[^1][..1]).ToUpperInvariant(),
        };
    }

    /// <summary>MatUi's classes of a badge (SHELL-14): the tone, a dot, the sum of a closed parent.</summary>
    public static string BadgeClasses(MenuBadgeDto badge, bool sum = false)
    {
        ArgumentNullException.ThrowIfNull(badge);
        var tone = badge.Tone == MenuBadgeTone.Accent ? string.Empty : " mat-nav__badge--" + badge.Tone.ToString().ToLowerInvariant();
        return "mat-nav__badge" + tone + (badge.IsDot ? " mat-nav__badge--dot" : string.Empty) + (sum ? " mat-nav__badge--sum" : string.Empty);
    }

    /// <summary>A key of an item for an id in the page (<c>nav-sub-…</c>): letters and digits, the rest dashes.</summary>
    public static string IdOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var chars = key.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        return new string(chars).Trim('-');
    }
}

/// <summary>What a partial of the frame gets: the shell, and whether it draws its popup (at the end of the page) instead of its button.</summary>
/// <param name="Shell">The shell of the request.</param>
/// <param name="Popup">The popup (a <c>mat-menu</c>) instead of the button that opens it.</param>
public sealed record ShellPart(ShellModel Shell, bool Popup = false)
{
    /// <summary>The breadcrumb of the page (the header bar).</summary>
    public IReadOnlyList<(string Text, string? Url)> Crumbs { get; init; } = [];
}

/// <summary>
/// Builds the <see cref="ShellModel"/> of a request (scoped): the menu and "New" from <see cref="MenuService"/>, the companies from
/// <see cref="CompanyMemberService.ChoicesAsync"/>, the roles from <see cref="PeopleService.OwnRolesAsync"/>, the industry from <see cref="EditionService.CurrentAsync"/>, the person and the theme from
/// the session. The companies and the roles are read for a signed-in browser only (switching keeps the choice in its cookie); when the
/// database fails there, the frame is drawn without them (the log says what failed), so the frame never takes a page down.
/// </summary>
public sealed class ShellFactory(
    IBizHost host,
    MenuService menus,
    CompanyMemberService members,
    PeopleService people,
    EditionService editions,
    INotifications notifications,
    IMenuPages pages,
    IHttpContextAccessor accessor,
    ILogger<ShellFactory> logger)
{
    /// <summary>The shell of the current request.</summary>
    /// <param name="activeHref">The item the page says it belongs to (<c>ViewData["ActiveHref"]</c>); null to find it from the address.</param>
    /// <param name="ct">The cancellation.</param>
    public async Task<ShellModel> BuildAsync(string? activeHref = null, CancellationToken ct = default)
    {
        var actor = host.Actor;
        var http = accessor.HttpContext;
        var session = SessionCookie.Current(http);
        var menu = await menus.BuildAsync(ct);
        var creates = await menus.CreateEntriesAsync(ct);
        var path = http?.Request.Path.Value ?? "/";

        IReadOnlyList<CompanyChoiceDto> companies = [];
        IReadOnlyList<string> roles = [];
        string? companyLine = null;
        // the companies and the roles of a signed-in browser: switching keeps the choice in its cookie
        if (actor.PersonId is { } personId && session is not null)
        {
            try
            {
                companies = await members.ChoicesAsync(personId, actor.IsAdmin, ct);
                roles = actor.IsAdmin ? [] : [.. (await people.OwnRolesAsync(ct)).Select(r => r.Name)];

                // the second line under the company's name: its industry (K-06); none for own choice
                if (actor.CompanyId is not null && await editions.CurrentAsync(ct) is { IsOwnChoice: false, IsKnown: true } edition)
                {
                    companyLine = Kernel.Texts.Text.In(actor.Language, "editions.Line", edition.Name);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "The companies and roles of the shell could not be read.");
            }
        }

        // the bell (K-17): the unread notifications of a person in a company, while the page /Notifications is there
        int? unread = null;
        if (actor.PersonId is not null && actor.CompanyId is not null && pages.Exists("/Notifications/Index"))
        {
            try
            {
                unread = await notifications.UnreadCountAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "The unread notifications of the shell could not be counted.");
            }
        }

        var hasUser = actor.PersonId is not null || session is not null;
        var role = actor.IsAdmin
            ? Kernel.Texts.Text.In(actor.Language, "host.Shell.Administrator")
            : roles.Count > 0 ? string.Join(", ", roles) : session?.Email ?? string.Empty;
        return new ShellModel
        {
            Menu = menu,
            ActiveHref = activeHref ?? MenuPaths.ActiveHref(menu, path),
            Creates = creates,
            Companies = companies,
            CompanyLine = companyLine,
            UserName = string.IsNullOrEmpty(actor.DisplayName) ? session?.Name ?? string.Empty : actor.DisplayName,
            UserRole = role,
            UserEmail = session?.Email,
            HasUser = hasUser,
            Theme = session?.Theme is "light" or "dark" ? session.Theme : "system",
            HasSearch = pages.Exists("/Search/Index") || pages.Exists("/Search"),
            UnreadNotifications = unread,
        };
    }
}

/// <summary>
/// <see cref="IMenuPages"/> of the standalone MatBiz: the Razor pages of the application (the host's and MatBiz.Web's), from the action
/// descriptors; asked anew when they change.
/// </summary>
public sealed class RazorMenuPages(IActionDescriptorCollectionProvider actions) : IMenuPages
{
    private (int Version, HashSet<string> Pages)? _known;

    public bool Exists(string page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var collection = actions.ActionDescriptors;
        var known = _known;
        if (known is not { } k || k.Version != collection.Version)
        {
            var set = collection.Items.OfType<PageActionDescriptor>()
                .Where(d => string.IsNullOrEmpty(d.AreaName))
                .Select(d => d.ViewEnginePath)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            known = (collection.Version, set);
            _known = known;
        }

        return known.Value.Pages.Contains(page);
    }
}

/// <summary>Registering the shell of the host.</summary>
public static class ShellRegistration
{
    /// <summary>The <see cref="ShellFactory"/> and the pages of the application as <see cref="IMenuPages"/> (after <c>AddMatBizKernel</c>).</summary>
    public static IServiceCollection AddMatBizShell(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Replace(ServiceDescriptor.Singleton<IMenuPages, RazorMenuPages>());
        services.TryAddScoped<ShellFactory>();
        return services;
    }
}
