using System.Text.RegularExpressions;
using MatBiz.Contracts.Sample;
using MatBiz.Sample.Business;
using MatBiz.Tests.Support;
using MatUi.Razor;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Shell;

/// <summary>The shell: MatUi from its package in the look airy, the accent of MatBiz in one line, no copy of the toolkit.</summary>
public sealed partial class LayoutTests
{
    /// <summary>The pages of the shell so far (the start page, the sample module, the Connections page for an administrator).</summary>
    public static TheoryData<string> Pages => new() { "/", "/sample", "/Settings/Connections" };

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task The_root_names_app_look_and_density(string page)
    {
        await using var app = new TestApp(db: null, sample: true);
        await using var admin = app.As(Acting.Admin);

        var html = await admin.CreateClient().GetStringAsync(new Uri(page, UriKind.Relative));

        var root = HtmlTag().Match(html);
        Assert.True(root.Success, "no <html>");
        Assert.Contains("data-app=\"matbiz\"", root.Value, StringComparison.Ordinal);
        Assert.Contains("data-look=\"airy\"", root.Value, StringComparison.Ordinal);
        Assert.Contains("data-density=\"compact\"", root.Value, StringComparison.Ordinal);
        Assert.Contains("lang=\"de\"", root.Value, StringComparison.Ordinal);
        Assert.Contains("data-dlg-cancel=\"Abbrechen\"", root.Value, StringComparison.Ordinal);

        // scripts and styles only from the package and from the own web root, never inline
        var sources = ScriptSource().Matches(html).Select(m => m.Groups[1].Value)
            .Concat(Stylesheet().Matches(html).Select(m => m.Groups[1].Value))
            .ToList();
        Assert.NotEmpty(sources);
        Assert.All(sources, source =>
        {
            var path = source.Split('?')[0];
            if (path.StartsWith(UiAssets.Root, StringComparison.Ordinal))
            {
                return;
            }

            Assert.StartsWith("/", path, StringComparison.Ordinal);
            Assert.False(path.StartsWith("//", StringComparison.Ordinal), source);
            Assert.True(File.Exists(Path.Combine(SourceTree.Src, "MatBiz", "wwwroot", path.TrimStart('/'))), source + " is not in the web root");
        });
        Assert.Empty(InlineScript().Matches(html));
        Assert.DoesNotContain("<style", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" style=\"", html, StringComparison.OrdinalIgnoreCase);

        // every part of the toolkit in the order of the bundle, then the app's own stylesheet; the boot script before them, the script at the end
        var order = UiAssets.Stylesheets.Append("/css/app.css").Select(s => html.IndexOf("href=\"" + s, StringComparison.Ordinal)).ToList();
        Assert.All(order, i => Assert.True(i > 0));
        Assert.Equal(order.Order(), order);
        Assert.True(html.IndexOf(UiAssets.BootScript, StringComparison.Ordinal) < order[0]);
        Assert.True(html.LastIndexOf(UiAssets.Script, StringComparison.Ordinal) > html.IndexOf("</main>", StringComparison.Ordinal));

        // the sprite once inline, the skeleton of the shell, the skip link
        Assert.Single(SpriteSymbol("mat-i-home").Matches(html));
        Assert.Contains("class=\"mat-app\"", html, StringComparison.Ordinal);
        Assert.Contains("class=\"mat-nav\"", html, StringComparison.Ordinal);
        Assert.Contains("class=\"mat-topbar\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"main\"", html, StringComparison.Ordinal);
        Assert.Contains("Zum Inhalt springen", html, StringComparison.Ordinal);
        Assert.Contains("· MatBiz</title>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_shell_speaks_english_and_writes_letters_as_they_are()
    {
        await using var app = new TestApp(db: null, sample: true);
        await using var admin = app.As(Acting.Admin);
        var client = admin.CreateClient();

        var german = await client.GetStringAsync(new Uri("/", UriKind.Relative));
        Assert.Contains("data-period=\"month\">Monat</a>", german, StringComparison.Ordinal);
        Assert.Contains("Menü öffnen", german, StringComparison.Ordinal);

        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        var english = await client.GetStringAsync(new Uri("/", UriKind.Relative));
        Assert.Contains("lang=\"en\"", english, StringComparison.Ordinal);
        Assert.Contains("data-period=\"month\">Month</a>", english, StringComparison.Ordinal);
        Assert.Contains("data-dlg-cancel=\"Cancel\"", english, StringComparison.Ordinal);
        Assert.Contains("Skip to content", english, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_sample_shows_its_notes_as_a_table_in_the_shell()
    {
        await using var app = new BizFactory();
        var admin = TestActors.Admin(7);
        var note = await app.AsAsync(admin, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, "Erste Notiz", "Text"), null));

        var html = await app.ClientAs(admin).GetStringAsync(new Uri("/sample", UriKind.Relative));

        Assert.Contains("class=\"mat-table-wrap\"", html, StringComparison.Ordinal);
        Assert.Contains("<caption class=\"mat-sr-only\">Notizen</caption>", html, StringComparison.Ordinal);
        Assert.Contains($"data-label=\"Titel\" data-column=\"title\" class=\"mat-table__primary\"><a href=\"/sample/Edit?id={note.Id}\">Erste Notiz</a></td>", html, StringComparison.Ordinal);
        Assert.Contains("<title>Beispielnotizen · MatBiz</title>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void No_copy_of_the_toolkit_is_in_the_repository()
    {
        var copies = SourceTree.Files(SourceTree.Src)
            .Where(f => Path.GetFileName(f) is var name
                        && (name.Equals("matui-icons.svg", StringComparison.OrdinalIgnoreCase)
                            || (name.StartsWith("matui", StringComparison.OrdinalIgnoreCase)
                                && (name.EndsWith(".css", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".js", StringComparison.OrdinalIgnoreCase)))))
            .Select(SourceTree.Relative)
            .ToList();
        Assert.Empty(copies);

        // no folder of a copied bundle either (wwwroot/ui of generation 2, wwwroot/matui of MatDo)
        var folders = Directory.EnumerateDirectories(SourceTree.Src, "*", SearchOption.AllDirectories)
            .Where(d => Path.GetFileName(Path.GetDirectoryName(d)) == "wwwroot" && Path.GetFileName(d) is "ui" or "matui")
            .Select(SourceTree.Relative)
            .ToList();
        Assert.Empty(folders);
    }

    /// <summary>
    /// The accent is one line of app.css and the constant AppPlatform.Accent. The pictures (logo, favicon, word mark from the icon system of Matthix.Apps)
    /// are drawings, not code: they are not searched.
    /// </summary>
    [Fact]
    public void The_accent_is_one_line()
    {
        string[] text = [".cs", ".cshtml", ".css", ".js", ".mjs", ".json", ".html", ".csproj", ".props", ".md"];
        var found = SourceTree.Files(SourceTree.Src)
            .Where(f => text.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Where(f => File.ReadAllText(f).Contains("17b0a7", StringComparison.OrdinalIgnoreCase))
            .Select(SourceTree.Relative)
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.Equal(["src/MatBiz/Platform/AppPlatform.cs", "src/MatBiz/wwwroot/css/app.css"], found);

        var css = File.ReadAllText(Path.Combine(SourceTree.Src, "MatBiz", "wwwroot", "css", "app.css"));
        var rules = CssComment().Replace(css, string.Empty).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        // beside the accent only the height of a card of two rows (C-10: MatUi spans columns, not rows; no colour in it) and the button that looks like a
        // link, until MatUi has one (P-16); it uses MatUi's colours, never one of its own; and the size of an amount on "Heute" on a phone, which broke before
        // its sign of the currency (W-05; MatUi makes the value of a mat-stat smaller only inside mat-stats);
        // and the heading of a group of rows in the VAT return (S-01: the groups of MatUi, mat-group, fold and lose the cards of a phone; none only names what follows)
        // and the round corners of an item list at the end of a card (E-05: MatUi gives them to a table there, not to a mat-itemlist; no colour in it)
        Assert.Equal(
            [
                "[data-app=\"matbiz\"] { --mat-app-accent: #17b0a7; --mat-app-on-accent: #0b1020; --mat-app-accent-text: #0a7570; }",
                "@media (min-width: 601px) { .biz-tall { grid-row-end: span 2; } }",
                "@media (max-width: 480px) { [data-tile-kind=\"kpi\"] .mat-stat__value { font-size: var(--mat-fs-xl); } }",
                ".biz-link { appearance: none; margin: 0; padding: 0; border: 0; background: none; font: inherit; line-height: inherit; text-align: start; color: var(--mat-accent-text); cursor: pointer; }",
                ".biz-link:hover { text-decoration: underline; text-underline-offset: 3px; }",
                "@media (max-width: 720px) { .mat-table td.mat-table__primary .biz-link { color: inherit; } .mat-table td.mat-table__primary .biz-link:hover { text-decoration: none; } }",
                ".mat-table tr.biz-group, .mat-table tr.biz-group:hover { background: var(--mat-surface-2); }",
                ".mat-table tr.biz-group th { color: var(--mat-text-muted); }",
                "@media (max-width: 720px) { .mat-table tr.biz-group th { display: block; padding: 0; } }",
                ".mat-card > .mat-itemlist:last-child, .mat-card--flush > .mat-card__body:last-child > .mat-itemlist:only-child { border-bottom: 0; border-bottom-left-radius: calc(var(--mat-card-radius, var(--mat-radius-lg)) - 1px); border-bottom-right-radius: calc(var(--mat-card-radius, var(--mat-radius-lg)) - 1px); }",
                ":is(.mat-card > .mat-itemlist:last-child, .mat-card--flush > .mat-card__body:last-child > .mat-itemlist:only-child) > .mat-item:last-child { border-bottom-left-radius: inherit; border-bottom-right-radius: inherit; }",
            ],
            rules);
    }

    [GeneratedRegex("<html[^>]*>")]
    private static partial Regex HtmlTag();

    [GeneratedRegex("<script[^>]*\\ssrc=\"([^\"]+)\"")]
    private static partial Regex ScriptSource();

    [GeneratedRegex("<link[^>]*rel=\"stylesheet\"[^>]*href=\"([^\"]+)\"")]
    private static partial Regex Stylesheet();

    [GeneratedRegex("<script(?![^>]*\\ssrc=)[^>]*>")]
    private static partial Regex InlineScript();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex CssComment();

    private static Regex SpriteSymbol(string id) => new($"<symbol[^>]*id=\"{Regex.Escape(id)}\"");
}
