using System.Buffers.Binary;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatBiz.Host;
using MatBiz.Host.Shell;
using MatBiz.Tests.Accounts;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Pwa;

/// <summary>MatBiz as an installable app (K-23): manifest, icons, the service worker, the offline page and what the layouts say about them.</summary>
public sealed partial class PwaTests
{
    private static readonly string[] Pwa = ["/manifest.webmanifest", "/sw.js", "/js/pwa.js", "/img/icon-192.png", "/img/icon-512.png", "/img/icon-maskable-512.png", "/img/apple-touch-icon.png", "/img/favicon-32.png"];

    [Fact]
    public async Task The_manifest_is_valid_json_with_its_icons_and_the_right_type()
    {
        await using var app = new TestApp(db: null, sample: false);
        var client = Anonymous(app);

        using var response = await client.GetAsync(new Uri("/manifest.webmanifest", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(PwaFiles.ManifestType, response.Content.Headers.ContentType?.MediaType);

        using var manifest = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = manifest.RootElement;
        Assert.Equal("/", root.GetProperty("id").GetString());
        Assert.Equal("/", root.GetProperty("scope").GetString());
        Assert.Equal("/?source=pwa", root.GetProperty("start_url").GetString());
        Assert.Equal("MatBiz", root.GetProperty("name").GetString());
        Assert.Equal("MatBiz", root.GetProperty("short_name").GetString());
        Assert.Equal("de", root.GetProperty("lang").GetString());
        Assert.Equal("Modulares ERP: Belege, Lager, Steuer", root.GetProperty("description").GetString());
        Assert.Equal("standalone", root.GetProperty("display").GetString());
        Assert.Equal(["window-controls-overlay", "standalone"], root.GetProperty("display_override").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["business", "finance", "productivity"], root.GetProperty("categories").EnumerateArray().Select(e => e.GetString()));
        Assert.Matches("^#[0-9a-f]{6}$", root.GetProperty("background_color").GetString());
        Assert.Matches("^#[0-9a-f]{6}$", root.GetProperty("theme_color").GetString());

        // no shortcuts: modules hang on the company and may be off
        Assert.False(root.TryGetProperty("shortcuts", out _));

        // every icon answers with the size it names; one of them is maskable, one is the drawing
        var icons = root.GetProperty("icons").EnumerateArray().ToList();
        Assert.Contains(icons, i => i.GetProperty("purpose").GetString() == "maskable" && i.GetProperty("sizes").GetString() == "512x512");
        Assert.Contains(icons, i => i.GetProperty("src").GetString() == "/favicon.svg" && i.GetProperty("sizes").GetString() == "any");
        foreach (var icon in icons)
        {
            var src = icon.GetProperty("src").GetString()!;
            var sizes = icon.GetProperty("sizes").GetString()!;
            var type = icon.GetProperty("type").GetString();
            using var file = await client.GetAsync(new Uri(src, UriKind.Relative));
            Assert.True(file.StatusCode == HttpStatusCode.OK, $"{src} answers {(int)file.StatusCode}");
            Assert.Equal(type, file.Content.Headers.ContentType?.MediaType);
            if (type == "image/png")
            {
                Assert.Equal(sizes, PngSize(await file.Content.ReadAsByteArrayAsync()));
            }
        }

        // the icons of the head: the apple-touch-icon 180, the favicon 32
        Assert.Equal("180x180", PngSize(await client.GetByteArrayAsync(new Uri("/img/apple-touch-icon.png", UriKind.Relative))));
        Assert.Equal("32x32", PngSize(await client.GetByteArrayAsync(new Uri("/img/favicon-32.png", UriKind.Relative))));
    }

    [Fact]
    public async Task Worker_and_manifest_are_never_cached_by_the_browser()
    {
        await using var app = new TestApp(db: null, sample: false);
        var client = Anonymous(app);

        foreach (var address in new[] { "/sw.js", "/manifest.webmanifest" })
        {
            using var response = await client.GetAsync(new Uri(address, UriKind.Relative));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoCache == true, $"{address}: Cache-Control {response.Headers.CacheControl}");
        }

        using var worker = await client.GetAsync(new Uri("/sw.js?v=1.0.0-abc", UriKind.Relative));
        Assert.Equal("text/javascript", worker.Content.Headers.ContentType?.MediaType);
        Assert.Equal(await File.ReadAllTextAsync(WebRoot("sw.js")), await worker.Content.ReadAsStringAsync());

        // the other files keep their usual caching (they carry ?v= of their content)
        using var icon = await client.GetAsync(new Uri("/img/icon-192.png", UriKind.Relative));
        Assert.NotEqual(true, icon.Headers.CacheControl?.NoCache);
    }

    [DatabaseFact]
    public async Task Both_answer_without_sign_in_and_before_the_setup()
    {
        await using var app = new BizFactory();
        var client = app.NewClient();

        // no administrator yet: a page leads to the sign-in, the sign-in to the setup
        Assert.Equal((HttpStatusCode.Redirect, "/Account/Login?returnUrl=%2F"), await client.VisitAsync("/"));
        Assert.Equal((HttpStatusCode.Redirect, "/Account/Setup"), await client.VisitAsync("/Account/Login"));

        // the worker, the manifest, the files of the app and the offline page answer anyway
        foreach (var address in Pwa.Append("/Offline").Append("/favicon.svg").Append("/logo.svg"))
        {
            var (status, location) = await client.VisitAsync(address);
            Assert.True(status == HttpStatusCode.OK, $"{address} answers {(int)status} {location}");
        }
    }

    [DatabaseFact]
    public async Task The_offline_page_is_anonymous_and_holds_no_data()
    {
        await using var app = new BizFactory();
        var person = await app.CreateAccountAsync("offline-person@example.test");
        var signedIn = await app.LoginAsync(person.Email);

        var anonymous = await app.NewClient().AssertPageAsync("/Offline");
        var html = await signedIn.AssertPageAsync("/Offline");

        foreach (var page in new[] { anonymous, html })
        {
            Assert.Contains("data-offline-page", page, StringComparison.Ordinal);
            Assert.Contains("<h1>Keine Verbindung</h1>", page, StringComparison.Ordinal);
            Assert.Contains("data-reconnect", page, StringComparison.Ordinal);
            Assert.Contains("Erneut versuchen", page, StringComparison.Ordinal);

            // nothing of anybody: no name, no address, no form, no token, no menu, no company
            Assert.DoesNotContain("offline-person", page, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<form", page, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("__RequestVerificationToken", page, StringComparison.Ordinal);
            Assert.DoesNotContain("mat-nav", page, StringComparison.Ordinal);
            Assert.DoesNotContain("data-company", page, StringComparison.Ordinal);
            Assert.DoesNotContain("data-clear-kept", page, StringComparison.Ordinal);
        }

        // in English too
        var english = app.NewClient();
        english.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        var en = await english.AssertPageAsync("/Offline");
        Assert.Contains("<h1>No connection</h1>", en, StringComparison.Ordinal);
        Assert.Contains("Try again", en, StringComparison.Ordinal);

        // the sign-in page clears the kept pages of the person before
        Assert.Contains("data-clear-kept", HtmlTag().Match(await app.NewClient().AssertPageAsync("/Account/Login")).Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_page_of_the_layout_links_the_manifest_and_names_data_sw()
    {
        await using var app = new TestApp(db: null, sample: true);
        await using var admin = app.As(Acting.Admin);
        var version = AppInfo.Version + "-" + admin.Services.GetRequiredService<Assets>().Hash;
        Assert.Matches("^[0-9a-f]{10}$", admin.Services.GetRequiredService<Assets>().Hash);

        var pages = new List<(string Address, string Html, bool Shell)>();
        foreach (var address in new[] { "/", "/sample", "/Settings/Connections" })
        {
            pages.Add((address, await admin.CreateClient().GetStringAsync(new Uri(address, UriKind.Relative)), true));
        }

        pages.Add(("/Offline", await Anonymous(app).GetStringAsync(new Uri("/Offline", UriKind.Relative)), false));

        foreach (var (address, html, shell) in pages)
        {
            var root = HtmlTag().Match(html).Value;
            Assert.True(root.Contains($"data-sw=\"{version}\"", StringComparison.Ordinal), $"{address}: {root}");
            Assert.Contains("data-net-not-saved=\"Keine Verbindung: Es wurde nichts gespeichert.", root, StringComparison.Ordinal);
            Assert.Contains("data-net-copy=\"Das ist eine gespeicherte Kopie vom {0}, {1} Uhr.", root, StringComparison.Ordinal);
            Assert.DoesNotContain("data-clear-kept", root, StringComparison.Ordinal);

            var head = html[..html.IndexOf("</head>", StringComparison.Ordinal)];
            Assert.Contains("<link rel=\"manifest\" href=\"/manifest.webmanifest\" />", head, StringComparison.Ordinal);
            Assert.Contains("<link rel=\"apple-touch-icon\" href=\"/img/apple-touch-icon.png\" />", head, StringComparison.Ordinal);
            Assert.Contains("<link rel=\"icon\" type=\"image/png\" sizes=\"32x32\" href=\"/img/favicon-32.png\" />", head, StringComparison.Ordinal);
            Assert.Matches("<meta name=\"theme-color\" content=\"#[0-9a-f]{6}\" media=\"\\(prefers-color-scheme: light\\)\" />", head);
            Assert.Matches("<meta name=\"theme-color\" content=\"#[0-9a-f]{6}\" media=\"\\(prefers-color-scheme: dark\\)\" />", head);
            Assert.Contains("<meta name=\"apple-mobile-web-app-capable\" content=\"yes\" />", head, StringComparison.Ordinal);
            Assert.Contains("<meta name=\"apple-mobile-web-app-title\" content=\"MatBiz\" />", head, StringComparison.Ordinal);
            Assert.Matches("<script src=\"/js/pwa\\.js\\?v=[^\"]+\" defer></script>", head);

            // the banner "Keine Verbindung" in the frame, hidden until pwa.js shows it
            Assert.Equal(shell, html.Contains("data-offline-banner hidden", StringComparison.Ordinal));
        }

        // the colours of the status bar are the ones of the manifest
        var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(WebRoot("manifest.webmanifest"))).RootElement;
        Assert.Contains($"<meta name=\"theme-color\" content=\"{manifest.GetProperty("theme_color").GetString()}\" media=\"(prefers-color-scheme: light)\"", pages[0].Html, StringComparison.Ordinal);
    }

    /// <summary>A text check of sw.js (as in MatBill): what it never answers from a cache and never keeps, and how it keeps pages.</summary>
    [Fact]
    public void The_worker_never_keeps_api_account_files_or_non_html()
    {
        var worker = File.ReadAllText(WebRoot("sw.js"));

        var never = Quoted(ListOf(worker, "NEVER"));
        foreach (var path in new[] { "/api", "/Account", "/Files", "/openapi", "/signout-backchannel", "/sw.js", "/Offline" })
        {
            Assert.Contains(path, never);
        }

        // the paths are checked first, before the static files and the pages, and only GET of the own origin is looked at
        var fetch = worker[worker.IndexOf("addEventListener('fetch'", StringComparison.Ordinal)..];
        Assert.True(fetch.IndexOf("request.method !== 'GET'", StringComparison.Ordinal) < fetch.IndexOf("isNever(url)", StringComparison.Ordinal));
        Assert.True(fetch.IndexOf("isNever(url)", StringComparison.Ordinal) < fetch.IndexOf("isStatic(url)", StringComparison.Ordinal));
        Assert.Contains("url.origin !== self.location.origin || isNever(url)) { return; }", fetch, StringComparison.Ordinal);
        Assert.Contains("request.mode !== 'navigate'", fetch, StringComparison.Ordinal);

        // a page is kept only when it is an HTML page that loaded normally: no redirect, no error, no PDF, XML or CSV
        var isPage = worker[worker.IndexOf("function isPage", StringComparison.Ordinal)..worker.IndexOf("function networkFirst", StringComparison.Ordinal)];
        Assert.Contains("response.ok", isPage, StringComparison.Ordinal);
        Assert.Contains("!response.redirected", isPage, StringComparison.Ordinal);
        Assert.Contains("response.type === 'basic'", isPage, StringComparison.Ordinal);
        Assert.Contains("indexOf('text/html') === 0", isPage, StringComparison.Ordinal);

        // the static files of the plan, the caches by name, the limits
        Assert.Equal(["/_content/MatUi/", "/_content/MatBiz.Web/", "/css/", "/js/", "/img/"], Quoted(ListOf(worker, "STATIC_FOLDERS")));
        Assert.Contains("var STATIC_PREFIX = 'mbz-static-';", worker, StringComparison.Ordinal);
        Assert.Contains("var PAGES = 'mbz-pages';", worker, StringComparison.Ordinal);
        Assert.Contains("var MAX_PAGES = 60;", worker, StringComparison.Ordinal);
        Assert.Contains("var NETWORK_TIMEOUT = 6000;", worker, StringComparison.Ordinal);
        Assert.Contains("data-offline-copy=", worker, StringComparison.Ordinal);
        Assert.Contains("data.type === 'clear-pages'", worker, StringComparison.Ordinal);

        // the routes of the app that answer files or data lie under a path the worker never keeps
        foreach (var page in Directory.EnumerateFiles(Path.Combine(SourceTree.Src, "MatBiz.Web", "Pages", "Files"), "*.cshtml"))
        {
            Assert.DoesNotContain("@page \"/", File.ReadAllText(page).Replace("@page \"/Files/", "@page \"", StringComparison.Ordinal), StringComparison.Ordinal);
        }

        // pwa.js clears the same cache, on the sign-in page, before signing out and before another company
        var script = File.ReadAllText(WebRoot("js/pwa.js"));
        Assert.Contains("var PAGES = 'mbz-pages';", script, StringComparison.Ordinal);
        Assert.Contains("data-clear-kept", script, StringComparison.Ordinal);
        Assert.Contains("'/account/logout'", script, StringComparison.Ordinal);
        Assert.Contains("'/company/switch'", script, StringComparison.Ordinal);
        Assert.Contains("'/company/resume'", script, StringComparison.Ordinal);
        Assert.DoesNotContain("new URL(form.action", script, StringComparison.Ordinal); // a field named "action" would hide the address
        Assert.Contains("type: 'clear-pages'", script, StringComparison.Ordinal);

        // a link of the desktop client that opens another company meets no script of a page: the worker clears the cache itself, but only
        // once the server answered with a redirect: an error and a missing connection switched nothing (what it does: flow 95-pwa)
        Assert.Contains("var OPENS_COMPANY = '/Company/Open';", worker, StringComparison.Ordinal);
        var opens = fetch.IndexOf("startsWithSegment(url.pathname, OPENS_COMPANY)) { openCompany(event); return; }", StringComparison.Ordinal);
        Assert.InRange(opens, 0, fetch.IndexOf("isNever(url)", StringComparison.Ordinal));
        var open = worker[worker.IndexOf("function openCompany", StringComparison.Ordinal)..worker.IndexOf("function offlinePage", StringComparison.Ordinal)];
        Assert.InRange(open.IndexOf("caches.delete(PAGES)", StringComparison.Ordinal), open.IndexOf("'opaqueredirect'", StringComparison.Ordinal), open.Length);
        Assert.Contains("catch(offlinePage)", open, StringComparison.Ordinal);
        Assert.Contains("'/company/resume'", script, StringComparison.Ordinal);
    }

    private static HttpClient Anonymous(WebApplicationFactory<Program> app) =>
        app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static string WebRoot(string file) => Path.Combine(SourceTree.Src, "MatBiz", "wwwroot", file);

    /// <summary>The width and height of a PNG from its header: "192x192".</summary>
    private static string PngSize(byte[] png)
    {
        Assert.True(png.Length > 24 && png[1] == 'P' && png[2] == 'N' && png[3] == 'G', "not a PNG");
        return $"{BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4))}x{BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4))}";
    }

    private static string ListOf(string script, string name)
    {
        var match = Regex.Match(script, "var " + name + @" = \[([^\]]*)\];");
        Assert.True(match.Success, $"sw.js has no list {name}");
        return match.Groups[1].Value;
    }

    private static List<string> Quoted(string list) => [.. Regex.Matches(list, "'([^']*)'").Select(m => m.Groups[1].Value)];

    [GeneratedRegex("<html[^>]*>")]
    private static partial Regex HtmlTag();
}
