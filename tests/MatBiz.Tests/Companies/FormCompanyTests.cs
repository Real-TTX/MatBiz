using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatBiz.Contacts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Documents;
using MatBiz.Host.Platform;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Modules;
using MatBiz.Payments;
using MatBiz.Tests.Contacts;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Companies;

/// <summary>A form is saved in the company it was drawn for or not at all, whatever company the browser changed to meanwhile (D-04).</summary>
[Collection(AppCollection.Name)]
public sealed partial class FormCompanyTests(BizFactory app)
{
    private static readonly string[] Rights =
        [KernelRights.CompanyManage, ContactsModule.Read, ContactsModule.Write, DocumentsModule.Read, DocumentsModule.Write, PaymentsModule.Read, PaymentsModule.Dunning];

    [GeneratedRegex("<input type=\"hidden\" name=\"([^\"]*)\" value=\"([^\"]*)\" />")]
    private static partial Regex HiddenField();

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenField();

    [DatabaseFact]
    public async Task A_form_of_another_company_saves_nothing_and_goes_on_in_its_own()
    {
        var (first, second, tag, client) = await TwoCompaniesAsync(app);
        await OpenAsync(client, first);
        var token = await client.TokenAsync("/contacts/Edit");
        await OpenAsync(client, second); // a click in the desktop client, or the switch in another tab

        List<KeyValuePair<string, string>> typed =
        [
            new("Kind", "Company"), new("Status", "Active"), new("Name", $"Hotel \"Seeblick\" <{tag}> & S\u00f6hne"), new("IsCustomer", "true"), new("IsCustomer", "false"),
            new("Remarks", "Zeile 1\r\nZeile 2"),
        ];
        const string address = "/contacts/Edit?kind=Company";
        string html;
        using (var refused = await PostAsync(client, address, [.. typed, Token(token)]))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.True(refused.Headers.CacheControl?.NoStore);
            html = await refused.Content.ReadAsStringAsync();
        }

        Assert.Contains($"Nicht gespeichert: Das Formular geh\u00f6rt zu Formular {tag} Eins.", html, StringComparison.Ordinal);
        Assert.Contains(">Wechseln und weitermachen<", html, StringComparison.Ordinal);
        Assert.Equal(0, await ContactsAsync(first));
        Assert.Equal(0, await ContactsAsync(second));

        // the button: the browser changes to the company of the form and sends what was typed, unchanged, to the page it belongs to
        var target = PageKit.TargetOf(html, "id=\"resume-form\"", "/");
        Assert.Equal($"/Company/Resume?company={first.AppId}&to={Uri.EscapeDataString(address)}", target);
        var fields = FieldsOf(html);
        Assert.Equal(typed, fields.Where(f => f.Key != "__RequestVerificationToken"));
        using (var resumed = await PostAsync(client, target, fields))
        {
            Assert.Equal((HttpStatusCode.TemporaryRedirect, address), (resumed.StatusCode, resumed.Headers.Location?.OriginalString));
            Assert.Contains(resumed.Headers.GetValues("Set-Cookie"), c => c.StartsWith($"{CompanyResolver.CookieName}={first.AppId:D}", StringComparison.Ordinal));
        }

        using (var saved = await PostAsync(client, address, fields))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        Assert.Equal(1, await ContactsAsync(first));
        Assert.Equal(0, await ContactsAsync(second));
    }

    [DatabaseFact]
    public async Task The_refusal_comes_before_the_locks_of_modules_and_rights_and_speaks_english()
    {
        var (first, second, tag, client) = await TwoCompaniesAsync(app);
        await OpenAsync(client, first);
        var token = await client.TokenAsync("/documents/Upload");
        await app.AsAsync(TestActors.Admin(second.Id), sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync("documents"));
        await OpenAsync(client, second);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");

        using var refused = await PostAsync(client, "/documents/Upload", [new("Title", "X"), Token(token)]);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var html = await refused.Content.ReadAsStringAsync();
        Assert.Contains($"Not saved: this form belongs to Formular {tag} Eins.", html, StringComparison.Ordinal);
        Assert.Contains(">Switch and continue<", html, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_script_gets_the_sentence_as_a_problem()
    {
        var (first, second, tag, client) = await TwoCompaniesAsync(app);
        await OpenAsync(client, first);
        var token = await client.TokenAsync("/contacts/Edit");
        await OpenAsync(client, second);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");

        // as documents.js sends the page of a document: fetch with new FormData(form)
        using var form = new MultipartFormDataContent { { new StringContent(token), "__RequestVerificationToken" }, { new StringContent("X"), "Name" } };
        using var refused = await client.PostAsync(new Uri("/contacts/Edit", UriKind.Relative), form);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(FormCompanyGuard.Code, problem.GetProperty("code").GetString());
        Assert.Contains($"Formular {tag} Eins", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, await ContactsAsync(second));
    }

    [DatabaseFact]
    public async Task An_upload_is_a_form_too_and_its_page_asks_for_the_file_again()
    {
        var (first, second, tag, client) = await TwoCompaniesAsync(app);
        await OpenAsync(client, first);
        var token = await client.TokenAsync("/documents/Upload");
        await OpenAsync(client, second);

        string html;
        using (var form = new MultipartFormDataContent
               {
                   { new StringContent(token), "__RequestVerificationToken" },
                   { new StringContent("Vertrag " + tag), "Title" },
                   { new StringContent("contract"), "Kind" },
                   { new ByteArrayContent(Encoding.UTF8.GetBytes("Inhalt")), "file", "vertrag.txt" },
               })
        using (var refused = await client.PostAsync(new Uri("/documents/Upload", UriKind.Relative), form))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            html = await refused.Content.ReadAsStringAsync();
        }

        var fields = FieldsOf(html);
        using (var resumed = await PostAsync(client, PageKit.TargetOf(html, "id=\"resume-form\"", "/"), fields))
        {
            Assert.Equal((HttpStatusCode.TemporaryRedirect, "/documents/Upload"), (resumed.StatusCode, resumed.Headers.Location?.OriginalString));
        }

        // without the file nothing is stored; the page shows the rest as it was typed
        using var again = await PostAsync(client, "/documents/Upload", fields);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var page = WebUtility.HtmlDecode(await again.Content.ReadAsStringAsync());
        Assert.Contains($"value=\"Vertrag {tag}\"", page, StringComparison.Ordinal);
        Assert.Contains("id=\"file-error\"", page, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_long_form_keeps_the_limit_of_its_page_on_every_way()
    {
        var (first, second, _, member) = await TwoCompaniesAsync(app);
        member.Dispose();
        using var client = app.ClientAs(TestActors.Administrator());
        await OpenAsync(client, first);
        var html = await client.GetStringAsync(new Uri("/payments/Dunning", UriKind.Relative));
        var token = WebUtility.HtmlDecode(TokenField().Match(html).Groups[1].Value);

        // more fields than ASP.NET Core reads unless the page says so (1024)
        List<KeyValuePair<string, string>> fields = [.. Enumerable.Range(0, 1500).Select(i => new KeyValuePair<string, string>("x" + i, "1")), Token(token)];
        using (var read = await PostAsync(client, "/payments/Dunning", fields))
        {
            Assert.True(read.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect, $"answered {(int)read.StatusCode}");
        }

        await OpenAsync(client, second);
        using var refused = await PostAsync(client, "/payments/Dunning", fields);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        html = await refused.Content.ReadAsStringAsync();
        var held = FieldsOf(html);
        Assert.Equal(1501, held.Count);
        using var resumed = await PostAsync(client, PageKit.TargetOf(html, "id=\"resume-form\"", "/"), held);
        Assert.Equal(HttpStatusCode.TemporaryRedirect, resumed.StatusCode);
    }

    [DatabaseFact]
    public async Task A_form_of_a_company_that_is_closed_to_the_person_now_leads_nowhere_and_names_none()
    {
        var (first, second, tag, client) = await TwoCompaniesAsync(app);
        await OpenAsync(client, first);
        var token = await client.TokenAsync("/contacts/Edit");
        await app.AsAsync(TestActors.System(null), sp => CompanyTests.Companies(sp).SetActiveAsync(first.AppId, false));
        await OpenAsync(client, second);

        using var refused = await PostAsync(client, "/contacts/Edit", [new("Name", "X"), Token(token)]);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var html = await refused.Content.ReadAsStringAsync();
        Assert.Contains("Das Formular geh\u00f6rt zu einer Firma, in der du nicht arbeiten darfst.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("resume-form", html, StringComparison.Ordinal);
        Assert.DoesNotContain($"Formular {tag} Eins", html, StringComparison.Ordinal);

        // nor does the way back switch into it
        using var resumed = await PostAsync(client, $"/Company/Resume?company={first.AppId}&to=/contacts/Edit", [Token(token)]);
        Assert.Equal(HttpStatusCode.Forbidden, resumed.StatusCode);
        Assert.False(resumed.Headers.Contains("Set-Cookie"));
    }

    [DatabaseFact]
    public async Task The_way_back_leads_only_to_an_address_of_MatBiz_and_needs_a_token()
    {
        var (first, _, _, client) = await TwoCompaniesAsync(app);
        await OpenAsync(client, first);
        var token = await client.TokenAsync("/contacts/Edit");
        foreach (var to in new[] { "https://evil.example/", "//evil.example/", "/\\evil.example", string.Empty })
        {
            using var away = await PostAsync(client, $"/Company/Resume?company={first.AppId}&to={Uri.EscapeDataString(to)}", [Token(token)]);
            Assert.Equal((to, HttpStatusCode.Redirect, "/"), (to, away.StatusCode, away.Headers.Location?.OriginalString));
        }

        using var bare = await PostAsync(client, $"/Company/Resume?company={first.AppId}&to=/", []);
        Assert.Equal(HttpStatusCode.BadRequest, bare.StatusCode);

        // the page of the refusal opened on its own
        using var page = await client.GetAsync(new Uri(FormCompanyGuard.Page, UriKind.Relative));
        Assert.Equal((HttpStatusCode.Redirect, "/"), (page.StatusCode, page.Headers.Location?.OriginalString));
    }

    [DatabaseFact]
    public async Task A_form_from_before_the_update_asks_only_whoever_has_several_companies()
    {
        await using var old = BizFactory.With(s => s.AddSingleton<IAntiforgeryAdditionalDataProvider, OldTabs>());
        var (first, second, tag, client) = await TwoCompaniesAsync(old);
        await OpenAsync(client, first);
        var token = await OldTokenAsync(client);
        await OpenAsync(client, second);

        // several companies: nobody knows which one the form was meant for, so it asks and says where it would go
        string html;
        using (var refused = await PostAsync(client, "/contacts/Edit", [new("Kind", "Company"), new("Name", "Alt " + tag), Token(token)]))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            html = await refused.Content.ReadAsStringAsync();
        }

        Assert.Contains($"Nicht gespeichert: Gilt das Formular f\u00fcr Formular {tag} Zwei?", html, StringComparison.Ordinal);
        var fields = FieldsOf(html);
        using (var resumed = await PostAsync(client, PageKit.TargetOf(html, "id=\"resume-form\"", "/"), fields))
        {
            Assert.Equal(HttpStatusCode.TemporaryRedirect, resumed.StatusCode);
        }

        using (var saved = await PostAsync(client, "/contacts/Edit", fields))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        // one company: it can mean no other
        var person = Random.Shared.NextInt64(10_000, 1_000_000_000);
        await old.CreateCompanyAsync($"Formular {tag} Einzige", person);
        var single = old.ClientAs(TestActors.Member(person, Rights));
        using var passed = await PostAsync(single, "/contacts/Edit", [new("Kind", "Company"), new("Name", "Alt " + tag), Token(await OldTokenAsync(single))]);
        Assert.Equal(HttpStatusCode.Redirect, passed.StatusCode);
    }

    [DatabaseFact]
    public async Task What_belongs_to_no_company_works_from_every_tab()
    {
        var tag = CompanyTests.Tag();
        var account = await app.CreateAccountAsync();
        var first = await app.CreateCompanyAsync($"Formular {tag} Eins", account.PersonId);
        var second = await app.CreateCompanyAsync($"Formular {tag} Zwei", account.PersonId);
        var client = await app.LoginAsync(account.Email);
        await OpenAsync(client, first);
        var token = await client.TokenAsync("/Account/Profile");
        await OpenAsync(client, second);

        // the switch of the frame itself, the theme, signing out: each with the token of a tab of the first company
        using (var switched = await PostAsync(client, "/Company/Switch", [new("Id", second.AppId.ToString()), new("ReturnUrl", "/"), Token(token)]))
        {
            Assert.Equal(HttpStatusCode.Redirect, switched.StatusCode);
        }

        using (var profile = await PostAsync(client, "/Account/Profile", [Token(token)]))
        {
            Assert.NotEqual(HttpStatusCode.Conflict, profile.StatusCode);
        }

        using var gone = await PostAsync(client, "/Account/Logout", [Token(token)]);
        Assert.Equal(HttpStatusCode.Redirect, gone.StatusCode);
    }

    /// <summary>The list of the pages without a company names pages that are there, and no page gets around the check by reading no token.</summary>
    [DatabaseFact]
    public void Every_page_with_a_form_is_checked_or_named()
    {
        var pages = app.Services.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items.OfType<PageActionDescriptor>().ToList();
        foreach (var path in FormCompanyGuard.WithoutCompany)
        {
            Assert.Contains(pages, p => path.EndsWith('/') ? p.ViewEnginePath.StartsWith(path, StringComparison.Ordinal) : p.ViewEnginePath == path);
        }

        // the connections hold for the whole installation
        foreach (var name in new[] { "Index", "MatCloud", "Devices" })
        {
            Assert.False(FormCompanyGuard.Checks(new PageActionDescriptor { ViewEnginePath = "/Settings/Connections/" + name }, EndpointMetadataCollection.Empty));
        }

        // but every company has its own MatPaper (C-07)
        foreach (var name in new[] { "MatPaper", "MatPaper/Backfill", "MatPaper/Jobs", "MatPaper/Receipts" })
        {
            Assert.Contains(pages, p => p.ViewEnginePath == "/Settings/Connections/" + name);
            Assert.True(FormCompanyGuard.Checks(new PageActionDescriptor { ViewEnginePath = "/Settings/Connections/" + name }, EndpointMetadataCollection.Empty));
        }

        // but every company has its own MatDo (C-08)
        Assert.Contains(pages, p => p.ViewEnginePath == "/Settings/Connections/MatDo");
        Assert.True(FormCompanyGuard.Checks(new PageActionDescriptor { ViewEnginePath = "/Settings/Connections/MatDo" }, EndpointMetadataCollection.Empty));

        // a module's page is always checked, whatever its name
        Assert.True(FormCompanyGuard.Checks(new PageActionDescriptor { AreaName = "sample", ViewEnginePath = "/Account/Index" }, EndpointMetadataCollection.Empty));

        // these two draw an answer in place of another page and save nothing
        var unread = typeof(FormCompanyGuard).Assembly.GetTypes().Concat(typeof(MatBiz.Web.Hosting.MatBizWeb).Assembly.GetTypes())
            .Where(t => t.IsSubclassOf(typeof(PageModel)) && t.IsDefined(typeof(IgnoreAntiforgeryTokenAttribute), inherit: true))
            .Select(t => t.Name).Order(StringComparer.Ordinal);
        Assert.Equal(["ForbiddenModel", "OtherCompanyModel"], unread);
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private static async Task<(TestCompany First, TestCompany Second, string Tag, HttpClient Client)> TwoCompaniesAsync(BizFactory app)
    {
        var tag = CompanyTests.Tag();
        var person = Random.Shared.NextInt64(10_000, 1_000_000_000);
        var first = await app.CreateCompanyAsync($"Formular {tag} Eins", person);
        var second = await app.CreateCompanyAsync($"Formular {tag} Zwei", person);
        return (first, second, tag, app.ClientAs(TestActors.Member(person, Rights)));
    }

    private static async Task OpenAsync(HttpClient client, TestCompany company)
    {
        using var opened = await client.GetAsync(new Uri($"/Company/Open/{company.AppId:D}?returnUrl=/", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string address, IReadOnlyList<KeyValuePair<string, string>> fields)
    {
        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync(new Uri(address, UriKind.Relative), content);
    }

    private static KeyValuePair<string, string> Token(string value) => new("__RequestVerificationToken", value);

    /// <summary>What the form of the refusal sends: its hidden fields in their order, then its token.</summary>
    private static List<KeyValuePair<string, string>> FieldsOf(string html)
    {
        var from = html.IndexOf("id=\"resume-form\"", StringComparison.Ordinal);
        Assert.True(from >= 0, "the page has no form to go on with");
        var form = html[from..html.IndexOf("</form>", from, StringComparison.Ordinal)];
        return
        [
            .. HiddenField().Matches(form).Select(m => new KeyValuePair<string, string>(WebUtility.HtmlDecode(m.Groups[1].Value), WebUtility.HtmlDecode(m.Groups[2].Value)))
                .Where(f => f.Key != "__RequestVerificationToken"),
            Token(WebUtility.HtmlDecode(TokenField().Match(form).Groups[1].Value)),
        ];
    }

    private Task<int> ContactsAsync(TestCompany company) =>
        app.ContactsAsync(TestActors.Admin(company.Id), async c => (await c.ListAsync(new ListRequest())).Matching);

    private static async Task<string> OldTokenAsync(HttpClient client)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/contacts/Edit", UriKind.Relative));
        request.Headers.Add(OldTabs.Header, "1");
        using var response = await client.SendAsync(request);
        return WebUtility.HtmlDecode(TokenField().Match(await response.Content.ReadAsStringAsync()).Groups[1].Value);
    }

    /// <summary>Draws the forms of a request with <see cref="Header"/> as MatBiz drew them before it wrote the company.</summary>
    private sealed class OldTabs : IAntiforgeryAdditionalDataProvider
    {
        public const string Header = "X-MatBiz-Test-Old-Tab";

        private readonly FormCompanyStamp _now = new();

        public string GetAdditionalData(HttpContext context) => context.Request.Headers.ContainsKey(Header) ? string.Empty : _now.GetAdditionalData(context);

        public bool ValidateAdditionalData(HttpContext context, string additionalData) => _now.ValidateAdditionalData(context, additionalData);
    }
}
