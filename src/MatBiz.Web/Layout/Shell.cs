using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using MatBiz.Web.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace MatBiz.Web.Layout;

/// <summary>An entry of the user's context menu. A <see cref="Post"/> item changes something (sign out): a button of a small form, not a link.</summary>
public sealed record UserMenuItem(string Title, string Href, string Icon, bool Danger = false, bool SeparatorBefore = false, bool Post = false);

/// <summary>Everything the layout needs to draw the shell around a page: the menus, the tenants, the user, the version.</summary>
public sealed class ShellModel
{
    public IReadOnlyList<NavSet> Menus { get; init; } = [];

    /// <summary>The tenants the person may switch to (SHELL-15: a context that changes what the whole app shows).</summary>
    public IReadOnlyList<TenantAccess.TenantChoice> Tenants { get; init; } = [];

    public long? TenantId { get; init; }

    public string? TenantName { get; init; }

    public bool HasSwitcher => Menus.Count > 1 || Tenants.Count > 1;

    public NavSet CurrentMenu(string? active) => Menus.FirstOrDefault(m => m.Contains(active)) ?? Menus[0];

    public string UserName { get; init; } = "";

    public string UserRole { get; init; } = "";

    public string UserLine { get; init; } = "";

    public IReadOnlyList<UserMenuItem> UserMenu { get; init; } = [];

    public string Version { get; init; } = "";

    public string Tagline { get; init; } = "Modulares ERP";

    /// <summary>"light" or "dark" when the user chose one; null follows the system.</summary>
    public string? Theme { get; init; }

    public string HomeHref { get; init; } = "/";

    /// <summary>The policy wants a second factor and this person has none yet: the layout shows the way to the security page.</summary>
    public bool MustEnrollTotp { get; init; }

    /// <summary>Plugins wait for a restart of the application (administrators see a notice).</summary>
    public bool RestartPending { get; init; }

    /// <summary>The optional attributes of &lt;html&gt;, written only when they have a value (an empty data-theme would count as a choice).</summary>
    public string RootAttributes => Theme is "light" or "dark" ? $"data-theme=\"{WebUtility.HtmlEncode(Theme)}\"" : string.Empty;
}

/// <summary>
/// Builds the shell for the person who is signed in: the work menu with the groups of the modules that are on in the tenant and that the person has the
/// rights for, the pages of remote plugins, and the administration menu for administrators.
/// </summary>
public sealed class ShellFactory(
    PlatformContext platform,
    ModuleRegistry registry,
    PlatformDbContext db,
    SignInService signIn,
    IMemoryCache cache,
    IHttpContextAccessor accessor,
    IEnumerable<IMenuBadge> badges)
{
    public async Task<ShellModel> BuildAsync()
    {
        var principal = accessor.HttpContext?.User;
        var theme = principal?.FindFirst(PlatformClaims.Theme)?.Value;
        var role = platform.Role ?? PlatformRole.User;
        var menus = new List<NavSet> { await WorkMenuAsync() };
        var restart = false;
        if (platform.IsAdmin)
        {
            restart = await cache.GetOrCreateAsync("restart-pending", async e =>
            {
                e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(10);
                return await db.Plugin.AnyAsync(p => p.NeedsRestart);
            });
            menus.Add(AdminMenu(restart, registry.Failures.Count > 0));
        }

        var tenants = platform.UserId is { } userId ? await TenantAccess.ListAsync(db, userId, role, accessor.HttpContext?.RequestAborted ?? default) : [];
        var hasTotp = platform.UserId is { } id && await db.UserTotp.AnyAsync(t => t.UserId == id && t.IsConfirmed);

        return new ShellModel
        {
            Menus = menus,
            Tenants = tenants,
            TenantId = platform.TenantId,
            TenantName = platform.TenantName,
            UserName = platform.UserName ?? "Gast",
            UserRole = platform.IsAdmin ? "Administrator" : "Benutzer",
            UserLine = platform.TenantName ?? principal?.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value ?? "",
            UserMenu = UserMenu(),
            Version = $"MatBiz {AppVersion.Current}",
            Theme = theme,
            MustEnrollTotp = signIn.MustEnrollTotp(role, hasTotp),
            RestartPending = restart,
        };
    }

    /// <summary>The shell of a page without a menu (sign-in, setup, a shared link).</summary>
    public static ShellModel Bare(string? theme = null) => new()
    {
        Menus = [new NavSet("none", "MatBiz", "home", [])],
        Version = $"MatBiz {AppVersion.Current}",
        Theme = theme,
    };

    private async Task<NavSet> WorkMenuAsync()
    {
        var groups = new List<NavGroup>();
        var top = new List<NavItem> { new("Dashboard", "/", "dashboard") };
        if (platform.Has(PlatformCoreModule.Permissions.Search))
        {
            top.Add(new NavItem("Suche", "/Search", "search"));
        }

        groups.Add(new NavGroup(null, top));

        var contributed = registry.Modules
            .Where(m => !m.IsCore && registry.IsEnabled(m.Id, platform.TenantId))
            .SelectMany(m => m.Description.MenuGroups)
            .OrderBy(g => g.Order)
            .ThenBy(g => g.Title, StringComparer.Ordinal);
        var shown = contributed.SelectMany(g => g.Entries).Where(Visible).Select(e => e.Href).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var counts = await BadgesAsync(shown);
        // Modules that name the same group (CRM and sales: "Vertrieb & Kunden") share it, in the place of the first one.
        foreach (var group in contributed.GroupBy(g => g.Title, StringComparer.Ordinal).Select(g => (Title: g.Key, Entries: g.SelectMany(x => x.Entries))))
        {
            var items = group.Entries.Where(Visible).Select(ToNavItem)
                .Select(i => i.Href is { } href && counts.TryGetValue(href, out var badge) ? i with { Badge = badge } : i)
                .ToList();
            if (items.Count > 0)
            {
                groups.Add(new NavGroup(group.Title, items));
            }
        }

        var remote = await RemotePagesAsync();
        if (remote.Count > 0)
        {
            groups.Add(new NavGroup("Erweiterungen", remote));
        }

        return new NavSet("work", "Arbeit", "dashboard", groups);
    }

    /// <summary>The badges of the modules for the menu entries that are shown (a module that is off is not asked); a badge that fails is left out.</summary>
    private async Task<Dictionary<string, NavBadge>> BadgesAsync(HashSet<string> shown)
    {
        var result = new Dictionary<string, NavBadge>(StringComparer.Ordinal);
        foreach (var provider in badges.Where(b => shown.Contains(b.Href)))
        {
            try
            {
                if (await provider.GetAsync(accessor.HttpContext?.RequestAborted ?? default) is { } badge)
                {
                    result[provider.Href] = badge;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The menu is drawn on every page: a broken counter must not break it.
            }
        }

        return result;
    }

    private bool Visible(Sdk.Modules.MenuEntry entry) => entry.Permission is null || platform.Has(entry.Permission);

    private NavItem ToNavItem(Sdk.Modules.MenuEntry entry)
        => entry.Children is { Count: > 0 } children
            ? new NavItem(entry.Title, null, entry.Icon, Children: [.. children.Where(Visible).Select(c => new NavItem(c.Title, c.Href, null))])
            : new NavItem(entry.Title, entry.Href, entry.Icon);

    /// <summary>The pages of the remote plugins connected to the tenant (shown in a sandboxed frame).</summary>
    private async Task<List<NavItem>> RemotePagesAsync()
    {
        if (platform.TenantId is not { } tenant)
        {
            return [];
        }

        var plugins = await db.Plugin.AsNoTracking()
            .Where(p => p.Kind == PluginKind.Remote && p.State == PluginState.Enabled && p.TenantId == tenant)
            .OrderBy(p => p.Name)
            .ToListAsync();
        var items = new List<NavItem>();
        foreach (var plugin in plugins)
        {
            var manifest = PluginManifest.Parse(plugin.Manifest);
            for (var i = 0; i < manifest.Ui.Count; i++)
            {
                items.Add(new NavItem(manifest.Ui[i].Title, $"/Plugins/View?id={Uri.EscapeDataString(plugin.PluginId)}&page={i}", Icons.Safe(manifest.Ui[i].Icon, "puzzle")));
            }
        }

        return items;
    }

    private static NavSet AdminMenu(bool restartPending, bool failures) => new("admin", "Administration", "settings",
    [
        new("Organisation",
        [
            new("Benutzer", "/Admin/Users", "users"),
            new("Mandanten", "/Admin/Tenants", "building"),
            new("Rechte", "/Admin/Permissions", "key"),
        ]),
        new("Erweiterungen",
        [
            new("Module", "/Admin/Modules", "layers"),
            new("Plugins", "/Admin/Plugins", "puzzle", restartPending || failures ? NavBadge.Dot("warn", restartPending ? "Neustart nötig" : "Fehler beim Laden") : null),
            new("Eigene Felder", "/Admin/Fields", "sliders"),
            new("Wertelisten", "/Admin/Lookups", "list"),
        ]),
        new("Integration",
        [
            new("API-Schlüssel", "/Admin/ApiKeys", "plug"),
            new("Webhooks", "/Admin/Webhooks", "webhook"),
            new("Ereignisse", "/Admin/Events", "activity"),
            new("Freigaben", "/Admin/Shares", "share"),
        ]),
        new("System",
        [
            new("Sicherheit", "/Admin/Security", "shield"),
            new("Backup", null, "archive", Children:
            [
                new("Übersicht", "/Admin/Backup", null),
                new("Pläne", "/Admin/Backup/Plans", null),
                new("Ziele", "/Admin/Backup/Targets", null),
                new("Wiederherstellung", "/Admin/Backup/Restore", null),
            ]),
            new("Audit-Log", "/Admin/Audit", "history"),
            new("System", "/Admin/System", "server"),
        ]),
    ]);

    private static List<UserMenuItem> UserMenu() =>
    [
        new("Mein Konto", "/Account/Profile", "user"),
        new("Sicherheit", "/Account/Security", "shield"),
        new("Abmelden", "/Account/Logout", "logout", Danger: true, SeparatorBefore: true, Post: true),
    ];
}

/// <summary>
/// The files of the toolkit and what the layout needs from them: the icon sprite (the toolkit's plus MatBiz's own icons), placed inline at the top of
/// every page, and a hash of the toolkit files for cache busting. The files are copies (scripts/sync-matui.ps1): an app never loads them from another site.
/// </summary>
public sealed partial class IconSprite
{
    public IconSprite(IWebHostEnvironment env)
    {
        var root = env.WebRootFileProvider;
        string Read(string path)
        {
            using var stream = root.GetFileInfo(path).CreateReadStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        var toolkit = Read("ui/matui-icons.svg");
        var own = Read("ui/mb-icons.svg");
        Names = [.. SymbolRegex().Matches(toolkit + own).Select(m => m.Groups[1].Value).Distinct().Order()];
        Icons.Known = [.. Names];

        // Both sprites are one page's worth of markup: strip the second <svg> wrapper and put its symbols into the first.
        var symbols = own[(own.IndexOf('>') + 1)..own.LastIndexOf("</svg>", StringComparison.Ordinal)];
        Html = toolkit.Replace("</svg>", symbols + "</svg>", StringComparison.Ordinal);

        var all = Read("ui/matui.css") + Read("ui/matui.js") + Read("ui/matui.boot.js") + Html;
        Hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all)))[..10].ToLowerInvariant();
    }

    public string Html { get; }

    public IReadOnlyList<string> Names { get; }

    public string Hash { get; }

    [GeneratedRegex("id=\"mat-i-([a-z0-9-]+)\"")]
    private static partial Regex SymbolRegex();
}

/// <summary>The names of the icons of the sprite: an icon a plugin names that is not there falls back to a known one.</summary>
public static class Icons
{
    public static HashSet<string> Known { get; set; } = [];

    public static string Safe(string? name, string fallback) => name is not null && Known.Contains(name) ? name : fallback;
}
