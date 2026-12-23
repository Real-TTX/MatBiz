using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Shell;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Shell;
using MatBiz.Sample;
using MatBiz.Tests.Modules;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Shell;

/// <summary>The frame of every page (K-11): the menu of the modules, the company, "New", the account block, and <c>GET menu</c>.</summary>
public sealed partial class ShellPageTests
{
    [Fact]
    public async Task The_frame_draws_the_menu_the_account_block_and_the_search()
    {
        await using var app = new TestApp(db: null, sample: true);
        await using var admin = app.As(Acting.Admin);
        var html = WebUtility.HtmlDecode(await admin.CreateClient().GetStringAsync(new Uri("/", UriKind.Relative)));

        // "Today" is the current item; the administration without "Modules" (K-06: it needs a company)
        Assert.Matches("<a class=\"mat-nav__item is-active\" href=\"/\" aria-current=\"page\" data-menu-key=\"today\">", html);
        Assert.Contains("<li class=\"mat-nav__group\" role=\"presentation\">Verwaltung</li>", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/Settings/Connections\"", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/Settings\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"/Settings/Modules\"", html, StringComparison.Ordinal);

        // without a company no module: no notes, no "New"
        Assert.DoesNotContain("href=\"/sample\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"new-menu\"", html, StringComparison.Ordinal);

        // the account block: initials, name, role, the menu with "Sign out" as a form last, the theme button that keeps the choice
        Assert.Contains("<span class=\"mat-user__name\" title=\"Admin\">Admin</span>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"mat-user__role\" title=\"Administrator\">Administrator</span>", html, StringComparison.Ordinal);
        Assert.Contains("data-theme-save-url=\"/Account/Theme\"", html, StringComparison.Ordinal);
        var userMenu = Between(html, "<div class=\"mat-menu\" id=\"user-menu\"", "\n    </div>");
        Assert.True(userMenu.IndexOf("/Account/Profile", StringComparison.Ordinal) < userMenu.IndexOf("/Account/Security", StringComparison.Ordinal));
        Assert.True(userMenu.IndexOf("/Account/Security", StringComparison.Ordinal) < userMenu.IndexOf("action=\"/Account/Logout\"", StringComparison.Ordinal));
        Assert.Contains("name=\"__RequestVerificationToken\"", userMenu, StringComparison.Ordinal);
        Assert.Contains("<div class=\"mat-nav__version\">MatBiz ", html, StringComparison.Ordinal);

        // the search comes with its page (K-13, it is there now); no command palette
        Assert.Contains("<div class=\"mat-topbar__search\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-key", html, StringComparison.Ordinal);

        // the breadcrumb of a page that sets none: its item
        Assert.Contains("<li aria-current=\"page\"><span class=\"mat-text-truncate\">Heute</span></li>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_frame_speaks_english()
    {
        await using var app = new TestApp(db: null, sample: true);
        // the menu speaks the language of the person, the frame that of the request: a signed-in person has both from the account
        await using var admin = app.As(Acting.Admin with { Language = "en" });
        var client = admin.CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/Settings/Connections", UriKind.Relative)));

        Assert.Contains("<span>Today</span>", html, StringComparison.Ordinal);
        Assert.Contains(">Administration</li>", html, StringComparison.Ordinal);
        Assert.Contains("<span>Sign out</span>", html, StringComparison.Ordinal);
        Assert.Matches("<a class=\"mat-nav__item is-active\" href=\"/Settings/Connections\" aria-current=\"page\"", html);
    }

    [Fact]
    public async Task The_search_shows_when_its_page_is_there()
    {
        await using var app = new TestApp(db: null, sample: true);
        await using var admin = app.As(Acting.Admin);
        var html = await admin.CreateClient().GetStringAsync(new Uri("/", UriKind.Relative));

        var search = Between(html, "<div class=\"mat-topbar__search\">", "</form>");
        Assert.Contains("<form role=\"search\" action=\"/Search\" method=\"get\">", search, StringComparison.Ordinal);
        Assert.Contains("class=\"mat-search\" data-autocomplete data-search-url=\"/Search?handler=Suggest\" data-results-url=\"/Search\"", search, StringComparison.Ordinal);
        Assert.Contains("name=\"q\"", search, StringComparison.Ordinal);

        // after the breadcrumb, before the icons
        Assert.True(html.IndexOf("mat-crumbs", StringComparison.Ordinal) < html.IndexOf("mat-topbar__search", StringComparison.Ordinal));
        Assert.True(html.IndexOf("mat-topbar__search", StringComparison.Ordinal) < html.IndexOf("mat-topbar__actions", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_icon_a_menu_names_is_in_the_sprite()
    {
        using var app = new TestApp(db: null, sample: true);
        var sprite = app.Services.GetRequiredService<Host.Shell.Assets>().Sprite;
        var modules = app.Services.GetRequiredService<IModules>().All.Concat(ModuleFactory.Usual.Append(new DeltaModule()).Select(ModuleManifest.Describe)).ToList();

        var icons = ShellServices.Entries.Select(e => (Where: "kernel " + e.Key, Icon: e.Icon))
            .Concat(modules.Select(m => (Where: "module " + m.Id, Icon: m.Module.Icon)))
            .Concat(modules.SelectMany(m => m.Of<MenuEntry>().SelectMany(e => e.Flatten()).Select(e => (Where: m.Id + " " + e.TitleKey, Icon: e.Icon))))
            .Concat(modules.SelectMany(m => m.Of<CreateEntry>().Select(e => (Where: m.Id + " " + e.TitleKey, Icon: e.Icon))))
            .ToList();

        // and every icon the pages and the frame draw by name
        foreach (var file in SourceTree.Files(SourceTree.Src).Where(f => f.EndsWith(".cshtml", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal)))
        {
            var text = string.Join("\n", File.ReadLines(file).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            icons.AddRange(IconCall().Matches(text).Select(m => (SourceTree.Relative(file), m.Groups[1].Value)));
            icons.AddRange(IconUse().Matches(text).Select(m => (SourceTree.Relative(file), m.Groups[1].Value)));
        }

        Assert.NotEmpty(icons);
        Assert.Empty(icons.Where(i => !sprite.Contains($"id=\"mat-i-{i.Icon}\"", StringComparison.Ordinal)).Select(i => $"{i.Where}: {i.Icon}"));
    }

    private static string Between(string html, string start, string end)
    {
        var from = html.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, "missing: " + start);
        var to = html.IndexOf(end, from, StringComparison.Ordinal);
        return to < 0 ? html[from..] : html[from..to];
    }

    [GeneratedRegex("UiHtml\\.Icon\\(\"([a-z0-9-]+)\"")]
    private static partial Regex IconCall();

    [GeneratedRegex("href=\"#mat-i-([a-z0-9-]+)\"")]
    private static partial Regex IconUse();
}

/// <summary>The frame with a database: companies to switch, the roles, "New" and a badge that follow the modules, <c>GET menu</c>.</summary>
[Collection(ShellCollection.Name)]
public sealed class ShellDataTests(ShellApp app)
{
    [DatabaseFact]
    public async Task A_person_of_two_companies_switches_and_lands_on_today()
    {
        var first = await app.CreateCompanyAsync("Erste " + Suffix());
        var second = await app.CreateCompanyAsync("Zweite " + Suffix());
        var account = await app.CreateAccountAsync(companies: [first, second]);
        var browser = await app.LoginAsync(account.Email);

        // the first visit: no company chosen yet, the switcher asks for one
        var html = await browser.TextAsync("/Account/Profile");
        var popup = Popup(html, "company-menu");
        Assert.Contains("<div class=\"mat-nav__switch\">", html, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(popup, "action=\"/Company/Switch\""));
        Assert.Contains($"value=\"{second.AppId}\"", popup, StringComparison.Ordinal);
        Assert.Contains("role=\"menuitemradio\"", popup, StringComparison.Ordinal);

        // a form button per company: POST /Company/Switch, then "Today"
        using var switched = await browser.PostFormAsync("/Account/Profile", new Dictionary<string, string> { ["Id"] = second.AppId.ToString(), ["ReturnUrl"] = "/" }, "/Company/Switch");
        Assert.Equal(HttpStatusCode.Redirect, switched.StatusCode);
        Assert.Equal("/", switched.Headers.Location?.OriginalString);

        html = await browser.TextAsync("/");
        popup = Popup(html, "company-menu");
        Assert.Matches("<span class=\"mat-switcher__name\" title=\"(Zweite [^\"]+)\">\\1</span>", html);
        Assert.Matches("<small class=\"mat-text-truncate\" title=\"([^\"]+)\">\\1</small>", html);
        Assert.Matches($"value=\"{second.AppId}\" />\\s*<input type=\"hidden\" name=\"ReturnUrl\" value=\"/\" />\\s*<button type=\"submit\" class=\"mat-menu__item\" role=\"menuitemradio\" aria-checked=\"true\"", popup);
        Assert.Matches($"value=\"{first.AppId}\" />\\s*<input type=\"hidden\" name=\"ReturnUrl\" value=\"/\" />\\s*<button type=\"submit\" class=\"mat-menu__item\" role=\"menuitemradio\" aria-checked=\"false\"", popup);

        // the role of the person in that company under its name
        Assert.Contains("<span class=\"mat-user__role\" title=\"Mitarbeit\">Mitarbeit</span>", html, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_person_of_one_company_sees_its_name_and_no_switcher()
    {
        var company = await app.CreateCompanyAsync("Einzig " + Suffix());
        var account = await app.CreateAccountAsync(companies: [company]);
        var browser = await app.LoginAsync(account.Email);

        var html = await browser.TextAsync("/");
        Assert.DoesNotContain("mat-nav__switch", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"company-menu\"", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"mat-nav__tagline\">Einzig ", html, StringComparison.Ordinal);
        var name = $"Person {account.Email[..account.Email.IndexOf('@', StringComparison.Ordinal)]}";
        Assert.Contains($"<span class=\"mat-user__name\" title=\"{name}\">{name}</span>", html, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_module_that_is_switched_off_leaves_the_menu_with_its_badge_and_its_new_entries()
    {
        var company = await app.CreateCompanyAsync("Schalter " + Suffix());
        var admin = TestActors.Admin(company.Id);
        var page = app.ClientAs(admin);
        app.Services.GetRequiredService<MenuBadgeCache>().Clear();

        // the sample module alone: the product's modules are off in this company
        foreach (var product in ProductModules.OffOrder)
        {
            await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(product));
        }

        var html = await page.TextAsync("/");
        Assert.Contains("<li class=\"mat-nav__group\" role=\"presentation\">Betrieb</li>", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/sample\"", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"mat-nav__badge mat-nav__badge--warn\">7<span class=\"mat-sr-only\"> neue Notizen</span></span>", html, StringComparison.Ordinal);
        var create = Popup(html, "new-menu");
        Assert.Contains("href=\"/sample/Edit\"", create, StringComparison.Ordinal);
        Assert.Contains("id=\"new-button\"", html, StringComparison.Ordinal);
        var menu = await app.ClientAs(admin).GetJsonAsync<MenuDto>("/api/apps/v1/menu");
        var notes = Assert.Single(menu.AllItems, i => i.Href == "/sample");
        Assert.Equal(new MenuBadgeDto("7", MenuBadgeTone.Warn, "neue Notizen"), notes.Badge);
        Assert.Equal("sample", notes.ModuleId);
        Assert.Equal(ModuleArea.Operations, Assert.Single(menu.Groups).Area);

        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Sample));
        try
        {
            html = await page.TextAsync("/");
            Assert.DoesNotContain("href=\"/sample\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("mat-nav__badge", html, StringComparison.Ordinal);
            Assert.DoesNotContain("id=\"new-button\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("Betrieb", html, StringComparison.Ordinal);
            menu = await app.ClientAs(admin).GetJsonAsync<MenuDto>("/api/apps/v1/menu");
            Assert.Empty(menu.Groups);
            Assert.DoesNotContain(menu.AllItems, i => i.Href.StartsWith("/sample", StringComparison.Ordinal));
        }
        finally
        {
            await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Sample, withRequirements: false));
        }
    }

    [DatabaseFact]
    public async Task A_person_without_the_right_sees_neither_the_entry_nor_new()
    {
        var company = await app.CreateCompanyAsync("Rechte " + Suffix());
        var html = await app.ClientAs(TestActors.Person(company.Id)).TextAsync("/");
        Assert.DoesNotContain("href=\"/sample\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"new-button\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"/Settings\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"/Settings/Connections\"", html, StringComparison.Ordinal);

        var reader = await app.ClientAs(TestActors.Person(company.Id, SampleModule.NotesRead)).TextAsync("/sample");
        Assert.Matches("<a class=\"mat-nav__item is-active\" href=\"/sample\" aria-current=\"page\"", reader);
        Assert.DoesNotContain("id=\"new-button\"", reader, StringComparison.Ordinal);
        Assert.Contains("<li><span class=\"mat-text-truncate\">Betrieb</span></li>", reader, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_change_shows_in_the_count_of_the_menu_on_the_next_page()
    {
        var company = await app.CreateCompanyAsync("Zahl " + Suffix());
        var page = app.ClientAs(TestActors.Admin(company.Id));
        app.NewNotes = 7;
        try
        {
            Assert.Contains("mat-nav__badge--warn\">7<", await page.TextAsync("/"), StringComparison.Ordinal);

            // kept for 30 seconds while somebody only reads
            app.NewNotes = 8;
            Assert.Contains("mat-nav__badge--warn\">7<", await page.TextAsync("/"), StringComparison.Ordinal);
            using (var saved = await page.PostFormAsync("/sample/Edit", new Dictionary<string, string> { ["Title"] = "Neu" }))
            {
                Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            }

            Assert.Contains("mat-nav__badge--warn\">8<", await page.TextAsync("/"), StringComparison.Ordinal);
        }
        finally
        {
            app.NewNotes = 7;
        }
    }

    private static string Suffix() => Guid.NewGuid().ToString("N")[..6];

    private static string Popup(string html, string id)
    {
        var from = html.IndexOf($"<div class=\"mat-menu\" id=\"{id}\"", StringComparison.Ordinal);
        Assert.True(from >= 0, "no popup " + id);
        var to = html.IndexOf("\n    </div>", from, StringComparison.Ordinal);
        return to < 0 ? html[from..] : html[from..to];
    }
}

/// <summary>The app of the shell's tests: a badge for the sample's notes (<c>GET menu</c> is in the product's client API since K-16).</summary>
public sealed class ShellApp : BizFactory
{
    public ShellApp()
        : base(services => services.AddMenuBadge<NotesBadge>().AddSingleton<NoteCount>())
    {
    }

    /// <summary>How many new notes the badge counts.</summary>
    public int NewNotes
    {
        get => Services.GetRequiredService<NoteCount>().Value;
        set => Services.GetRequiredService<NoteCount>().Value = value;
    }

    private sealed class NoteCount
    {
        public int Value { get; set; } = 7;
    }

    /// <summary>The badge of the notes: the new ones, a warning.</summary>
    private sealed class NotesBadge(NoteCount count) : IMenuBadge
    {
        public string Href => "/sample";

        public Task<MenuBadge?> GetAsync(CancellationToken ct) => Task.FromResult<MenuBadge?>(MenuBadge.Count(count.Value, MenuBadgeTone.Warn, "neue Notizen"));
    }
}

/// <summary>The test classes that share one <see cref="ShellApp"/>.</summary>
[CollectionDefinition(Name)]
public sealed class ShellCollection : ICollectionFixture<ShellApp>
{
    public const string Name = "shell";
}
