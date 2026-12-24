using System.Net;
using System.Net.Http.Headers;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Companies;
using MatBiz.Sample;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Companies;

/// <summary>The pages of the company (<c>/Company…</c>, <c>/Settings/Companies</c>): change, bank account, logo, switch, rights.</summary>
[Collection(AppCollection.Name)]
public sealed class CompanyPageTests(BizFactory app)
{
    [DatabaseFact]
    public async Task The_pages_change_the_master_data_add_a_bank_account_and_upload_a_logo()
    {
        var tag = CompanyTests.Tag();
        var company = await app.CreateCompanyAsync($"Seite {tag}");
        var client = app.ClientAs(TestActors.Person(company.Id, KernelRights.CompanyManage));

        // general
        var general = await client.AssertPageAsync("/Company", "Firma");
        Assert.Contains($"value=\"Seite {tag}\"", general, StringComparison.Ordinal);
        Assert.Contains("href=\"/Company/Tax\"", general, StringComparison.Ordinal);
        using (var saved = await client.PostFormAsync("/Company", new Dictionary<string, string>
               {
                   ["Name"] = $"Seite {tag} GmbH",
                   ["Street"] = "Speicherstra\u00dfe 12",
                   ["PostalCode"] = "20457",
                   ["City"] = "Hamburg",
                   ["Country"] = "DE",
                   ["Currency"] = "EUR",
                   ["Language"] = "de",
                   ["TimeZone"] = "Europe/Berlin",
                   ["Revision"] = "1",
               }))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        Assert.Contains($"value=\"Seite {tag} GmbH\"", await client.TextAsync("/Company"), StringComparison.Ordinal);

        // a stale revision and a wrong field say so on the page
        using (var stale = await client.PostFormAsync("/Company", new Dictionary<string, string> { ["Name"] = "Alt", ["Revision"] = "1" }))
        {
            Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
            Assert.Contains("Jemand hat das inzwischen ge\u00e4ndert.", WebUtility.HtmlDecode(await stale.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        // tax: the hint while both numbers are missing, gone afterwards
        Assert.Contains("Es fehlen Steuernummer und USt-IdNr.", await client.AssertPageAsync("/Company/Tax"), StringComparison.Ordinal);
        using (var wrong = await client.PostFormAsync("/Company/Tax", new Dictionary<string, string> { ["VatId"] = "DE123", ["SmallBusiness"] = "false", ["Revision"] = "2" }))
        {
            Assert.Contains("Das ist keine USt-IdNr.", WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var tax = await client.PostFormAsync("/Company/Tax", new Dictionary<string, string> { ["VatId"] = "de 318 204 667", ["SmallBusiness"] = "true", ["Revision"] = "2" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, tax.StatusCode);
        }

        var taxPage = await client.TextAsync("/Company/Tax");
        Assert.Contains("value=\"DE318204667\"", taxPage, StringComparison.Ordinal);
        Assert.DoesNotContain("Es fehlen Steuernummer", taxPage, StringComparison.Ordinal);

        // bank: empty, then one account, shown in groups of four and as the default
        Assert.Contains("Noch keine Bankverbindung", await client.AssertPageAsync("/Company/Bank"), StringComparison.Ordinal);
        using (var badIban = await client.PostFormAsync("/Company/Bank/Edit", new Dictionary<string, string> { ["Iban"] = "DE00 1234", ["IsDefault"] = "false" }))
        {
            Assert.Contains("Diese IBAN stimmt nicht", WebUtility.HtmlDecode(await badIban.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var bank = await client.PostFormAsync("/Company/Bank/Edit", new Dictionary<string, string>
               {
                   ["Label"] = "Gesch\u00e4ftskonto",
                   ["Iban"] = "de34 2005 0550 1234 5678 90",
                   ["Bic"] = "HASPDEHHXXX",
                   ["BankName"] = "Hamburger Sparkasse",
                   ["IsDefault"] = "false",
               }))
        {
            Assert.Equal(HttpStatusCode.Redirect, bank.StatusCode);
        }

        var banks = await client.AssertPageAsync("/Company/Bank");
        Assert.Contains("DE34 2005 0550 1234 5678 90", banks, StringComparison.Ordinal);
        Assert.Contains("Gesch\u00e4ftskonto", banks, StringComparison.Ordinal);
        Assert.Contains("Standard", banks, StringComparison.Ordinal);

        // logo: upload a PNG (the file name says SVG: only the bytes count), then the page shows it and serves it
        Assert.Contains("Noch kein Logo", await client.AssertPageAsync("/Company/Logo"), StringComparison.Ordinal);
        using (var upload = await PostFileAsync(client, "/Company/Logo", "Logo", "logo.svg", CompanyTests.Png(200, 80)))
        {
            Assert.Equal(HttpStatusCode.Redirect, upload.StatusCode);
        }

        Assert.Contains("src=\"/Company/Logo?handler=Image\"", await client.AssertPageAsync("/Company/Logo"), StringComparison.Ordinal);
        using (var image = await client.GetAsync(new Uri("/Company/Logo?handler=Image", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, image.StatusCode);
            Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);
            Assert.Equal(CompanyTests.Png(200, 80), await image.Content.ReadAsByteArrayAsync());
        }

        using (var script = await PostFileAsync(client, "/Company/Logo", "Logo", "logo.png", "<svg><script>alert(1)</script></svg>"u8.ToArray()))
        {
            Assert.Equal(HttpStatusCode.OK, script.StatusCode);
            Assert.Contains("Dieses SVG enth\u00e4lt ein Skript.", WebUtility.HtmlDecode(await script.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task The_list_of_companies_shows_the_page_asked_for()
    {
        var tag = CompanyTests.Tag();
        var company = await app.CreateCompanyAsync($"Seite {tag} 01");
        for (var i = 2; i <= 26; i++)
        {
            await app.CreateCompanyAsync($"Seite {tag} {i:00}");
        }

        var client = app.ClientAs(TestActors.Admin(company.Id));

        var first = await client.AssertPageAsync($"/Settings/Companies?q={tag}");
        Assert.Contains($"Seite {tag} 25", first, StringComparison.Ordinal);
        Assert.DoesNotContain($"Seite {tag} 26", first, StringComparison.Ordinal);
        var second = await client.AssertPageAsync($"/Settings/Companies?q={tag}&page=2");
        Assert.Contains($"Seite {tag} 26", second, StringComparison.Ordinal);
        Assert.DoesNotContain($"Seite {tag} 25", second, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Switching_sets_the_cookie_and_the_next_page_shows_the_other_company()
    {
        var tag = CompanyTests.Tag();
        var person = Random.Shared.NextInt64(10_000, 1_000_000_000);
        var first = await app.CreateCompanyAsync($"Wechsel {tag} Eins", person);
        var second = await app.CreateCompanyAsync($"Wechsel {tag} Zwei", person);
        var foreign = await app.CreateCompanyAsync($"Wechsel {tag} Fremd");
        // the form of the switch is posted with the token of the sample's page, which needs its right (K-04)
        var client = app.ClientAs(TestActors.Member(person, KernelRights.CompanyManage, SampleModule.NotesRead));

        // two companies and none chosen yet: no company, so no master data
        using (var none = await client.GetAsync(new Uri("/Company", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        }

        using (var switched = await Switch(client, second.AppId, "/Company"))
        {
            Assert.Equal(HttpStatusCode.Redirect, switched.StatusCode);
            Assert.Equal("/Company", switched.Headers.Location?.OriginalString);
            var cookie = Assert.Single(switched.Headers.GetValues("Set-Cookie"), c => c.StartsWith(CompanyResolver.CookieName + "=", StringComparison.Ordinal));
            Assert.Contains(second.AppId.ToString("D"), cookie, StringComparison.Ordinal);
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains($"value=\"Wechsel {tag} Zwei\"", await client.AssertPageAsync("/Company"), StringComparison.Ordinal);

        app.Clock.Advance(TimeSpan.FromSeconds(1)); // two choices of one instant have no last one
        using (var back = await Switch(client, first.AppId, "https://evil.example/"))
        {
            // a foreign return address goes to the start page
            Assert.Equal("/", back.Headers.Location?.OriginalString);
        }

        Assert.Contains($"value=\"Wechsel {tag} Eins\"", await client.AssertPageAsync("/Company"), StringComparison.Ordinal);

        // a company the person is no member of is refused, and the choice stays
        using (var refused = await Switch(client, foreign.AppId, "/Company"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        Assert.Contains($"value=\"Wechsel {tag} Eins\"", await client.AssertPageAsync("/Company"), StringComparison.Ordinal);

        // a new browser of the same person starts in the one used last
        var fresh = app.ClientAs(TestActors.Member(person, KernelRights.CompanyManage));
        Assert.Contains($"value=\"Wechsel {tag} Eins\"", await fresh.AssertPageAsync("/Company"), StringComparison.Ordinal);

        // a forged cookie of a foreign company is checked on every request and ignored
        var forged = app.ClientAs(TestActors.Member(person, KernelRights.CompanyManage));
        forged.DefaultRequestHeaders.Add("Cookie", $"{CompanyResolver.CookieName}={foreign.AppId:D}");
        Assert.Contains($"value=\"Wechsel {tag} Eins\"", await forged.AssertPageAsync("/Company"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_link_opens_a_page_in_the_company_it_names()
    {
        var tag = CompanyTests.Tag();
        var person = Random.Shared.NextInt64(10_000, 1_000_000_000);
        var first = await app.CreateCompanyAsync($"Link {tag} Eins", person);
        var second = await app.CreateCompanyAsync($"Link {tag} Zwei", person);
        var client = app.ClientAs(TestActors.Member(person, KernelRights.CompanyManage));

        // what the desktop client opens: the page, with its own query, in the company of the link
        using (var opened = await Open(client, second.AppId, "/Company?tab=1&q=a b"))
        {
            Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
            Assert.Equal("/Company?tab=1&q=a b", opened.Headers.Location?.OriginalString);
            Assert.True(opened.Headers.CacheControl?.NoStore);
            var cookie = Assert.Single(opened.Headers.GetValues("Set-Cookie"), c => c.StartsWith(CompanyResolver.CookieName + "=", StringComparison.Ordinal));
            Assert.Contains(second.AppId.ToString("D"), cookie, StringComparison.Ordinal);
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains($"value=\"Link {tag} Zwei\"", await client.AssertPageAsync("/Company"), StringComparison.Ordinal);

        // it counts as used, as after the switch of the shell: a new browser of the same person starts there
        var fresh = app.ClientAs(TestActors.Member(person, KernelRights.CompanyManage));
        Assert.Contains($"value=\"Link {tag} Zwei\"", await fresh.AssertPageAsync("/Company"), StringComparison.Ordinal);

        // a typed address (none), a link of MatBiz itself and one of a sibling (same-site) open it too
        foreach (var (site, company, name) in new[] { ("none", first, "Eins"), ("same-origin", second, "Zwei"), ("same-site", first, "Eins") })
        {
            using var opened = await Open(client, company.AppId, "/Company", site);
            Assert.Equal((site, "/Company"), (site, opened.Headers.Location?.OriginalString));
            Assert.Contains($"value=\"Link {tag} {name}\"", await client.AssertPageAsync("/Company"), StringComparison.Ordinal);
        }

        // the switch happens, but the way on is only an address of MatBiz
        foreach (var returnUrl in new[] { null, "", "Company", "//evil.example/", "/\\evil.example/", "\\\\evil.example", "https://evil.example/", "javascript:alert(1)", "/\t/evil.example", "/Company\r\nX-Evil: 1" })
        {
            using var opened = await Open(client, second.AppId, returnUrl);
            Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
            Assert.Equal((returnUrl, "/"), (returnUrl, opened.Headers.Location?.OriginalString));
        }

        Assert.Contains($"value=\"Link {tag} Zwei\"", await client.AssertPageAsync("/Company"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_link_leaves_no_line_behind_and_writes_nothing_when_the_company_is_open()
    {
        var tag = CompanyTests.Tag();
        var person = Random.Shared.NextInt64(10_000, 1_000_000_000);
        var first = await app.CreateCompanyAsync($"Spur {tag} Eins", person);
        var second = await app.CreateCompanyAsync($"Spur {tag} Zwei", person);
        var client = app.ClientAs(TestActors.Member(person, KernelRights.CompanyManage));
        var before = await Traces();

        app.Clock.Advance(TimeSpan.FromMinutes(1));
        var chosen = app.Clock.GetUtcNow().UtcDateTime;
        using (var opened = await Open(client, second.AppId, "/Company"))
        {
            Assert.True(opened.Headers.Contains("Set-Cookie"));
        }

        Assert.Equal(chosen, await LastUsed());

        // the next link into the same company: no cookie, no new time
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        using (var again = await Open(client, second.AppId, "/Company"))
        {
            Assert.Equal("/Company", again.Headers.Location?.OriginalString);
            Assert.False(again.Headers.Contains("Set-Cookie"));
        }

        Assert.Equal(chosen, await LastUsed());

        // neither the history of a company nor the change log of the devices tells of a page somebody looked at
        Assert.Equal(before, await Traces());

        Task<DateTime?> LastUsed() => app.AsAsync(TestActors.System(null), async sp =>
            (await sp.GetRequiredService<CompanyMemberService>().MembersAsync(second.AppId)).Single(m => m.PersonId == person).LastUsedDate);

        Task<(int Audit, int Changes)> Traces() => app.AsAsync(TestActors.System(null), async sp =>
        {
            var db = sp.GetRequiredService<Kernel.Data.KernelDbContext>();
            long[] ids = [first.Id, second.Id];
            return (await db.Set<Kernel.Audit.AuditLog>().CountAsync(a => a.CompanyId != null && ids.Contains(a.CompanyId.Value)),
                await db.ChangeLog.CountAsync(c => c.CompanyId != null && ids.Contains(c.CompanyId.Value)));
        });
    }

    [DatabaseFact]
    public async Task A_link_into_a_company_that_is_not_open_to_the_person_answers_404_and_switches_nothing()
    {
        var tag = CompanyTests.Tag();
        var person = Random.Shared.NextInt64(10_000, 1_000_000_000);
        var own = await app.CreateCompanyAsync($"Link {tag} Eigene", person);
        var foreign = await app.CreateCompanyAsync($"Link {tag} Fremde");
        var archived = await app.CreateCompanyAsync($"Link {tag} Stillgelegt", person);
        await app.AsAsync(TestActors.System(null), sp => CompanyTests.Companies(sp).SetActiveAsync(archived.AppId, false));
        var client = app.ClientAs(TestActors.Member(person, KernelRights.CompanyManage));
        using (await Open(client, own.AppId, "/Company"))
        {
        }

        var answers = new List<string>();
        foreach (var id in new[] { foreign.AppId, Guid.NewGuid(), archived.AppId, Guid.Empty })
        {
            using var refused = await Open(client, id, "/Company");
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
            Assert.False(refused.Headers.Contains("Set-Cookie"), "a refused link sets no cookie");
            Assert.True(refused.Headers.CacheControl?.NoStore);
            answers.Add(await refused.Content.ReadAsStringAsync());
            Assert.Contains($"value=\"Link {tag} Eigene\"", await client.AssertPageAsync("/Company"), StringComparison.Ordinal);
        }

        // the same answer for each of them, and the name of none
        Assert.Single(answers.Distinct());
        Assert.DoesNotContain(tag, answers[0], StringComparison.Ordinal);

        // nor does a refused link count as used
        var fresh = app.ClientAs(TestActors.Member(person, KernelRights.CompanyManage));
        Assert.Contains($"value=\"Link {tag} Eigene\"", await fresh.AssertPageAsync("/Company"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_link_on_another_website_switches_nothing()
    {
        var tag = CompanyTests.Tag();
        var person = Random.Shared.NextInt64(10_000, 1_000_000_000);
        var first = await app.CreateCompanyAsync($"Fremdlink {tag} Eins", person);
        var second = await app.CreateCompanyAsync($"Fremdlink {tag} Zwei", person);
        var client = app.ClientAs(TestActors.Member(person, KernelRights.CompanyManage));
        using (await Open(client, first.AppId, "/Company"))
        {
        }

        using (var crossSite = await Open(client, second.AppId, "/Company", "cross-site"))
        {
            Assert.Equal(HttpStatusCode.Redirect, crossSite.StatusCode);
            Assert.Equal("/", crossSite.Headers.Location?.OriginalString);
            Assert.False(crossSite.Headers.Contains("Set-Cookie"), "a link on another website sets no cookie");
            Assert.True(crossSite.Headers.CacheControl?.NoStore);
        }

        Assert.Contains($"value=\"Fremdlink {tag} Eins\"", await client.AssertPageAsync("/Company"), StringComparison.Ordinal);

        // nor through the sign-in of somebody who is not signed in: that would come back as a call of MatBiz itself
        using var nobody = await Open(app.NewClient(), second.AppId, "/Company", "cross-site");
        Assert.Equal("/", nobody.Headers.Location?.OriginalString);
    }

    [DatabaseFact]
    public async Task A_link_leads_through_the_sign_in_into_its_company()
    {
        var tag = CompanyTests.Tag();
        var account = await app.CreateAccountAsync();
        await app.CreateCompanyAsync($"Anmeldung {tag} Eins", account.PersonId);
        var second = await app.CreateCompanyAsync($"Anmeldung {tag} Zwei", account.PersonId);
        await app.LoginAsync(account.Email); // the installation has its administrator now, so the sign-in is no setup
        var browser = app.NewClient();

        using var asked = await Open(browser, second.AppId, "/Account/Profile?tab=1");
        Assert.Equal(HttpStatusCode.Redirect, asked.StatusCode);
        Assert.False(asked.Headers.Contains("Set-Cookie"), "nobody switches nothing");
        Assert.True(asked.Headers.CacheControl?.NoStore);
        var signIn = asked.Headers.Location!.OriginalString;
        Assert.StartsWith("/Account/Login?returnUrl=", signIn, StringComparison.Ordinal);

        // the sign-in leads back to the address, the address into the company
        using var signedIn = await browser.PostFormAsync(signIn, new Dictionary<string, string> { ["Email"] = account.Email, ["Password"] = account.Password });
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        var back = signedIn.Headers.Location!.OriginalString;
        Assert.Equal(OpenAddress(second.AppId, "/Account/Profile?tab=1"), back);
        using var opened = await browser.GetAsync(new Uri(back, UriKind.Relative));
        Assert.Equal("/Account/Profile?tab=1", opened.Headers.Location?.OriginalString);
        Assert.Contains(opened.Headers.GetValues("Set-Cookie"), c => c.StartsWith($"{CompanyResolver.CookieName}={second.AppId:D}", StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task Without_the_right_the_pages_answer_403()
    {
        var company = await app.CreateCompanyAsync("Ohne Recht " + CompanyTests.Tag());
        var reader = app.ClientAs(TestActors.Person(company.Id));
        var manager = app.ClientAs(TestActors.Person(company.Id, KernelRights.CompanyManage));

        foreach (var page in new[] { "/Company", "/Company/Tax", "/Company/Bank", "/Company/Bank/Edit", "/Company/Logo", "/Company/Logo?handler=Image", "/Settings/Companies", "/Settings/Companies/Edit" })
        {
            using var response = await reader.GetAsync(new Uri(page, UriKind.Relative));
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{page} answered {(int)response.StatusCode}");
        }

        // the right of a company is not the administration of the installation
        foreach (var page in new[] { "/Settings/Companies", "/Settings/Companies/Edit" })
        {
            using var response = await manager.GetAsync(new Uri(page, UriKind.Relative));
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{page} answered {(int)response.StatusCode}");
        }

        // and nobody does not see master data: the page leads to the sign-in (K-03)
        using var nobody = await app.NewClient().GetAsync(new Uri("/Company", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, nobody.StatusCode);
    }

    [DatabaseFact]
    public async Task An_administrator_creates_lists_and_deactivates_companies()
    {
        var tag = CompanyTests.Tag();
        var admin = app.ClientAs(TestActors.Administrator());

        using (var created = await admin.PostFormAsync("/Settings/Companies/Edit", new Dictionary<string, string>
               {
                   ["Name"] = $"Verwaltung {tag}",
                   ["Slug"] = string.Empty,
                   ["City"] = "Kiel",
                   ["Country"] = "DE",
               }))
        {
            Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        }

        var list = await admin.AssertPageAsync($"/Settings/Companies?q={tag}", "Firmen");
        Assert.Contains($"Verwaltung {tag}", list, StringComparison.Ordinal);
        Assert.Contains($"verwaltung-{tag}", list, StringComparison.Ordinal);

        var id = await app.AsAsync(TestActors.System(null), async sp =>
            (await CompanyTests.Companies(sp).ListAsync(new Contracts.Companies.CompanyQuery(tag))).Items.Single().Id);
        var edit = $"/Settings/Companies/Edit?id={id}";
        Assert.Contains("Stilllegen", await admin.AssertPageAsync(edit), StringComparison.Ordinal);
        using (var off = await admin.PostFormAsync(edit, new Dictionary<string, string> { ["Id"] = id.ToString() }, edit + "&handler=Deactivate"))
        {
            Assert.Equal(HttpStatusCode.Redirect, off.StatusCode);
        }

        Assert.Contains("Diese Firma ist stillgelegt", await admin.AssertPageAsync(edit), StringComparison.Ordinal);
        Assert.Contains($"Verwaltung {tag}", await admin.TextAsync($"/Settings/Companies?q={tag}&status=inactive"), StringComparison.Ordinal);
        Assert.Contains("Keine Firma gefunden", await admin.TextAsync($"/Settings/Companies?q={tag}&status=active"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_pages_speak_english_when_asked()
    {
        var company = await app.CreateCompanyAsync("English " + CompanyTests.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");

        Assert.Contains("Name of the company", await client.AssertPageAsync("/Company", "Company"), StringComparison.Ordinal);
        Assert.Contains("No bank account yet", await client.AssertPageAsync("/Company/Bank"), StringComparison.Ordinal);
        Assert.Contains("Every company of this installation.", await client.AssertPageAsync("/Settings/Companies"), StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> Switch(HttpClient client, Guid id, string returnUrl) =>
        client.PostFormAsync("/sample/Edit", new Dictionary<string, string> { ["Id"] = id.ToString(), ["ReturnUrl"] = returnUrl }, "/Company/Switch");

    private static string OpenAddress(Guid id, string? returnUrl) =>
        $"/Company/Open/{id:D}" + (returnUrl is null ? string.Empty : "?returnUrl=" + Uri.EscapeDataString(returnUrl));

    /// <summary>What a browser asks for a link into a company; <paramref name="site"/>: what it says about where the link stood (null: a program, an old browser).</summary>
    private static async Task<HttpResponseMessage> Open(HttpClient client, Guid id, string? returnUrl, string? site = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(OpenAddress(id, returnUrl), UriKind.Relative));
        if (site is not null)
        {
            request.Headers.Add("Sec-Fetch-Site", site);
        }

        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> PostFileAsync(HttpClient client, string url, string field, string fileName, byte[] bytes)
    {
        var token = await client.TokenAsync(url);
        using var content = new MultipartFormDataContent
        {
            { new StringContent(token), "__RequestVerificationToken" },
        };
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(file, field, fileName);
        return await client.PostAsync(new Uri(url, UriKind.Relative), content);
    }
}
