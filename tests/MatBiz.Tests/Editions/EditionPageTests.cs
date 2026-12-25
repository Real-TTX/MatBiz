using System.Net;
using MatBiz.Contracts.Editions;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Editions;

/// <summary>The page "Module" and the preview of an industry (K-06), and the API of the industries.</summary>
[Collection(EditionsCollection.Name)]
public sealed class EditionPageTests(EditionsFactory app)
{
    private IModules Modules => app.Services.GetRequiredService<IModules>();

    [DatabaseFact]
    public async Task The_page_shows_the_industries_the_core_modules_and_the_extensions()
    {
        var company = await app.NewCompanyAsync("Seite");
        var client = app.ClientAs(EditionActors.Manager(company));
        var html = await client.AssertPageAsync("/Settings/Modules", "Module");

        Assert.Contains("Schalte ein, was diese Firma braucht.", html, StringComparison.Ordinal);
        Assert.Contains("data-edition=\"probe\"", html, StringComparison.Ordinal);
        Assert.Contains("data-edition=\"second\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-edition=\"broken\"", html, StringComparison.Ordinal);
        Assert.Contains("Eigene Auswahl", html, StringComparison.Ordinal);
        var core = 3 + ProductModules.Core.Count;
        Assert.Contains($"id=\"core-count\">{core} von {core} an", html, StringComparison.Ordinal);
        var extensions = 3 + ProductModules.Extensions.Count;
        Assert.Contains($"id=\"extensions-count\">0 von {extensions} an", html, StringComparison.Ordinal);
        Assert.Contains("id=\"menu-preview\"", html, StringComparison.Ordinal);

        // the button of the menu's preview stands beside the title, not in the header bar and not above the frame
        Assert.Matches("<div class=\"mat-actions\" id=\"page-actions\">\\s*<button type=\"button\" class=\"mat-btn mat-btn--secondary\" id=\"menu-preview-open\"", html);
        Assert.True(html.IndexOf("id=\"menu-preview-open\"", StringComparison.Ordinal) > html.IndexOf("<body", StringComparison.Ordinal));
        Assert.Contains("href=\"/Settings/Module?id=shop\"", html, StringComparison.Ordinal);

        // the filter of the extensions: only those that are on
        var on = await client.TextAsync("/Settings/Modules?filter=on");
        Assert.Contains("id=\"extensions-none\"", on, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Switching_on_asks_for_what_is_missing_and_switching_off_what_others_need_is_refused()
    {
        var company = await app.NewCompanyAsync("Schalten");
        var client = app.ClientAs(EditionActors.Manager(company));

        using (var asked = await client.PostFormAsync("/Settings/Modules", new Dictionary<string, string> { ["id"] = "till", ["on"] = "true" }, "/Settings/Modules?handler=Switch"))
        {
            Assert.Equal(HttpStatusCode.Redirect, asked.StatusCode);
            Assert.Equal("/Settings/Modules?ask=till", asked.Headers.Location?.OriginalString);
        }

        Assert.False(Modules.IsOn("till", company));
        var question = await client.TextAsync("/Settings/Modules?ask=till");
        Assert.Contains("till.Module.Name braucht pay.Module.Name. Beide einschalten?", question, StringComparison.Ordinal);

        using (var both = await client.PostFormAsync("/Settings/Modules?ask=till", new Dictionary<string, string> { ["id"] = "till", ["on"] = "true", ["withRequirements"] = "true" }, "/Settings/Modules?handler=Switch"))
        {
            Assert.Equal(HttpStatusCode.Redirect, both.StatusCode);
        }

        Assert.True(Modules.IsOn("till", company) && Modules.IsOn("pay", company));

        // pay is locked and says why; posting anyway is refused and it stays on
        var html = await client.TextAsync("/Settings/Modules");
        Assert.Contains("wird von till.Module.Name gebraucht", html, StringComparison.Ordinal);
        Assert.Matches("data-module=\"pay\"[\\s\\S]*?<input type=\"checkbox\" checked=\"checked\" disabled=\"disabled\"", html);
        using (var off = await client.PostFormAsync("/Settings/Modules", new Dictionary<string, string> { ["id"] = "pay", ["on"] = "false" }, "/Settings/Modules?handler=Switch"))
        {
            Assert.Equal(HttpStatusCode.Redirect, off.StatusCode);
        }

        Assert.True(Modules.IsOn("pay", company));

        // till off, then pay off
        using (await client.PostFormAsync("/Settings/Modules", new Dictionary<string, string> { ["id"] = "till", ["on"] = "false" }, "/Settings/Modules?handler=Switch"))
        {
        }

        using (await client.PostFormAsync("/Settings/Modules", new Dictionary<string, string> { ["id"] = "pay", ["on"] = "false" }, "/Settings/Modules?handler=Switch"))
        {
        }

        Assert.False(Modules.IsOn("pay", company) || Modules.IsOn("till", company));
    }

    [DatabaseFact]
    public async Task The_preview_page_lists_the_sections_and_applying_leads_back()
    {
        var company = await app.NewCompanyAsync("Vorschauseite");
        var client = app.ClientAs(EditionActors.Manager(company));
        var html = await client.AssertPageAsync("/Settings/Modules/Edition?id=probe", "Probe");

        Assert.Contains("data-change=\"till\" data-kind=\"SwitchOn\"", html, StringComparison.Ordinal);

        // the values of settings are words, as on the page of the settings
        Assert.Contains("<span class=\"mat-item__text\">Tabelle</span>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"mat-item__text\">Ja</span>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<span class=\"mat-item__text\">gross</span>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<span class=\"mat-item__text\">true</span>", html, StringComparison.Ordinal);

        // a module and a tile this installation does not know have no name for people: their ids do not show
        Assert.DoesNotContain("data-change=\"nothere\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<span class=\"mat-item__title\">nothere", html, StringComparison.Ordinal);
        Assert.Contains("noch nicht verfügbar", html, StringComparison.Ordinal);
        Assert.DoesNotContain("wird noch nicht angewendet", html, StringComparison.Ordinal); // every section has its step since S-01
        Assert.Contains("Von dieser Branche nicht gebraucht", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/Settings/Modules#module-extra\"", html, StringComparison.Ordinal);

        using (var missing = await client.GetAsync(new Uri("/Settings/Modules/Edition?id=nothing", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        using (var applied = await client.PostFormAsync("/Settings/Modules/Edition?id=probe", new Dictionary<string, string> { ["Id"] = "probe" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, applied.StatusCode);
            Assert.Equal("/Settings/Modules", applied.Headers.Location?.OriginalString);
        }

        Assert.True(Modules.IsOn("till", company));

        // the page of the company now: the card is active, the menu says the company's words, the recommendation is marked
        var after = await client.TextAsync("/Settings/Modules");
        Assert.Matches("class=\"mat-tile is-selected\" href=\"/Settings/Modules/Edition\\?id=probe\"", after);
        Assert.Contains("Kassenbons", after, StringComparison.Ordinal);
        Assert.Contains("Für Probe empfohlen", after, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Without_the_right_switching_and_applying_answer_403()
    {
        var company = await app.NewCompanyAsync("Ohne Recht");
        var member = app.ClientAs(EditionActors.Member(company));

        // reading is open to every member: the page and the list, without switches that work
        var html = await member.AssertPageAsync("/Settings/Modules", "Module");
        Assert.DoesNotContain("<noscript>", html, StringComparison.Ordinal);
        Assert.Equal(2, (await member.GetJsonAsync<List<EditionDto>>("/api/apps/v1/editions")).Count(e => e.Id is "probe" or "second"));

        using (var page = await member.PostFormAsync("/Settings/Modules", new Dictionary<string, string> { ["id"] = "bonus", ["on"] = "true" }, "/Settings/Modules?handler=Switch"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        }

        using (var apply = await member.PostFormAsync("/Settings/Modules/Edition?id=probe", new Dictionary<string, string> { ["Id"] = "probe" }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, apply.StatusCode);
        }

        using (var api = await member.PostAsync(new Uri("/api/apps/v1/editions/probe/apply", UriKind.Relative), null))
        {
            Assert.Equal(HttpStatusCode.Forbidden, api.StatusCode);
        }

        using (var clear = await member.DeleteAsync(new Uri("/api/apps/v1/editions/current", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, clear.StatusCode);
        }

        using (var enable = await member.PostJsonAsync("/api/apps/v1/modules/bonus/enable", new { withRequirements = true }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, enable.StatusCode);
        }

        Assert.False(Modules.IsOn("bonus", company));
    }

    [DatabaseFact]
    public async Task The_api_previews_applies_and_takes_back()
    {
        var company = await app.NewCompanyAsync("Schnittstelle");
        var client = app.ClientAs(EditionActors.Manager(company));

        // a company is made with its choice (K-22): here "own choice"
        Assert.True((await client.GetJsonAsync<CompanyEditionDto>("/api/apps/v1/editions/current")).IsOwnChoice);

        using (var unknown = await client.GetAsync(new Uri("/api/apps/v1/editions/nothing/preview", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.Contains("\"code\":\"edition_unknown\"", await unknown.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var preview = await client.GetJsonAsync<EditionPreviewDto>("/api/apps/v1/editions/probe/preview");
        Assert.Contains(preview.Sections, s => s.Section == "modules" && s.Changes.Any(c => c.Key == "till" && c.Kind == EditionChangeKind.SwitchOn));

        using (var applied = await client.PostAsync(new Uri("/api/apps/v1/editions/probe/apply", UriKind.Relative), null))
        {
            Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        }

        Assert.Equal("probe", (await client.GetJsonAsync<CompanyEditionDto>("/api/apps/v1/editions/current")).Id);
        Assert.True((await client.GetJsonAsync<List<EditionDto>>("/api/apps/v1/editions")).Single(e => e.Id == "probe").IsCurrent);

        using (var cleared = await client.DeleteAsync(new Uri("/api/apps/v1/editions/current", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        }

        Assert.True((await client.GetJsonAsync<CompanyEditionDto>("/api/apps/v1/editions/current")).IsOwnChoice);
    }
}
