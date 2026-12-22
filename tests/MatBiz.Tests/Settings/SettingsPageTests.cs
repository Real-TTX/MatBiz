using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Rights;
using MatBiz.Sample;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Settings;

/// <summary>The pages "Settings" (<c>/Settings</c>), "General" and "Module": entries by right, the form drawn from the definitions.</summary>
[Collection(SettingsCollection.Name)]
public sealed partial class SettingsPageTests(SettingsFactory app)
{
    [DatabaseFact]
    public async Task The_page_settings_shows_only_the_entries_the_actor_may_open()
    {
        var (company, _) = await app.CompanyAsync("Verzeichnis");

        // the audit log only
        using (var auditor = app.ClientAs(TestActors.Person(company.Id, KernelRights.AuditRead)))
        {
            var html = await auditor.AssertPageAsync("/Settings", "Einstellungen");
            Assert.Contains("href=\"/Settings/Audit\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("href=\"/Settings/General\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("href=\"/Company\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("href=\"/Settings/Companies\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("Technik", html, StringComparison.Ordinal);
        }

        // the settings of the company and its modules
        using (var manager = app.ClientAs(TestActors.Person(company.Id, KernelRights.SettingsManage)))
        {
            var html = await manager.AssertPageAsync("/Settings");
            Assert.Contains("href=\"/Settings/General\"", html, StringComparison.Ordinal);
            Assert.Contains("href=\"/Settings/Module?id=sample\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("href=\"/Settings/Audit\"", html, StringComparison.Ordinal);
        }

        // an administrator sees the installation too; a page that is not there yet (webhooks, K-07) shows to nobody
        using (var admin = app.ClientAs(TestActors.Admin(company.Id)))
        {
            var html = await admin.AssertPageAsync("/Settings");
            foreach (var href in new[] { "/Company", "/Settings/General", "/Settings/Audit", "/Settings/Companies", "/Settings/Users", "/Settings/Security", "/Settings/Connections" })
            {
                Assert.Contains($"href=\"{href}\"", html, StringComparison.Ordinal);
            }

            Assert.Contains("Technik", html, StringComparison.Ordinal);
            Assert.Contains("href=\"/Settings/Numbers\"", html, StringComparison.Ordinal);
            if (!Directory.Exists(Path.Combine(SourceTree.Root, "src", "MatBiz.Web", "Pages", "Settings", "Webhooks")))
            {
                Assert.DoesNotContain("href=\"/Settings/Webhooks\"", html, StringComparison.Ordinal);
            }
        }

        // no right to any entry: 403
        using (var nobody = app.ClientAs(TestActors.Person(company.Id)))
        using (var refused = await nobody.GetAsync(new Uri("/Settings", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task The_form_of_a_module_saves_a_dependent_field_and_sets_and_removes_a_secret()
    {
        var (_, manager) = await app.CompanyAsync("Formular");
        using var client = app.ClientAs(manager);
        const string Url = "/Settings/Module?id=sample";

        // only the level of the company for a manager: no tabs, the installation's value as placeholder, the dependent field marked
        var html = await client.AssertPageAsync(Url, "Beispielmodul");
        Assert.Contains("data-show-if=\"s_sample.forward\"", html, StringComparison.Ordinal);
        Assert.Contains("name=\"s_sample.apiKey\"", html, StringComparison.Ordinal);
        Assert.Contains("Nicht gesetzt.", html, StringComparison.Ordinal);
        Assert.Contains("Wie alle Firmen (Karten)", html, StringComparison.Ordinal);
        Assert.DoesNotContain("level=global", html, StringComparison.Ordinal);
        Assert.DoesNotContain("s_sample.maxNotes", html, StringComparison.Ordinal);

        using (var saved = await client.PostFormAsync(Url, new Dictionary<string, string>
               {
                   ["Id"] = "sample",
                   ["Level"] = "company",
                   ["Revision"] = Revision(html),
                   ["s_sample.forward"] = "true",
                   ["s_sample.forwardTo"] = "notizen@klangwerk.test",
                   ["s_sample.layout"] = "table",
                   ["s_sample.apiKey"] = "seiten-geheim",
               }))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            Assert.Equal(Url + "&level=company", saved.Headers.Location?.OriginalString);
        }

        html = await client.AssertPageAsync(Url);
        Assert.Contains("value=\"notizen@klangwerk.test\"", html, StringComparison.Ordinal);
        Assert.Contains("Gesetzt. Leer lassen, um den Wert zu behalten.", html, StringComparison.Ordinal);
        Assert.Contains("name=\"c_sample.apiKey\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("seiten-geheim", html, StringComparison.Ordinal);

        // a stale revision says so
        using (var stale = await client.PostFormAsync(Url, new Dictionary<string, string> { ["Id"] = "sample", ["Revision"] = "1", ["s_sample.layout"] = "cards" }))
        {
            Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
            Assert.Contains("Jemand hat das inzwischen ge\u00e4ndert.", WebUtility.HtmlDecode(await stale.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        // a wrong address at its field; nothing saved
        using (var wrong = await client.PostFormAsync(Url, new Dictionary<string, string> { ["Id"] = "sample", ["s_sample.forwardTo"] = "kein at" }))
        {
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.Contains("Das ist keine g\u00fcltige E-Mail-Adresse.", WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        // remove the secret
        using (var removed = await client.PostFormAsync(Url, new Dictionary<string, string> { ["Id"] = "sample", ["c_sample.apiKey"] = "true" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, removed.StatusCode);
        }

        html = await client.AssertPageAsync(Url);
        Assert.Contains("Nicht gesetzt.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"c_sample.apiKey\"", html, StringComparison.Ordinal);
        Assert.Contains("value=\"notizen@klangwerk.test\"", html, StringComparison.Ordinal);

        // the level of the installation is not for a manager
        using (var global = await client.GetAsync(new Uri(Url + "&level=global", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, global.StatusCode);
        }

    }

    /// <summary>The app as it is: "General" shows to a manager of the company exactly when a package has a setting of the company for it.</summary>
    [DatabaseFact]
    public async Task General_shows_to_a_manager_only_with_something_to_change()
    {
        await using var plain = new BizFactory();
        var company = await plain.CreateCompanyAsync("Allgemein");
        using var manager = plain.ClientAs(TestActors.Person(company.Id, KernelRights.SettingsManage));
        var entry = (await manager.AssertPageAsync("/Settings")).Contains("href=\"/Settings/General\"", StringComparison.Ordinal);
        using var page = await manager.GetAsync(new Uri("/Settings/General", UriKind.Relative));
        Assert.Equal(entry ? HttpStatusCode.OK : HttpStatusCode.Forbidden, page.StatusCode);

        // an administrator always has the installation's settings there
        using var admin = plain.ClientAs(TestActors.Admin(company.Id));
        Assert.Contains("href=\"/Settings/General\"", await admin.AssertPageAsync("/Settings"), StringComparison.Ordinal);
        Assert.Contains("name=\"s_publicUrl\"", await admin.AssertPageAsync("/Settings/General?level=global"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task On_the_level_of_the_installation_a_shown_dependent_field_is_required()
    {
        var (company, _) = await app.CompanyAsync("Installation");
        using var admin = app.ClientAs(TestActors.Admin(company.Id));

        // both levels as tabs for an administrator; "General" for the kernel
        var html = await admin.AssertPageAsync("/Settings/Module?id=sample&level=global");
        Assert.Contains("Alle Firmen", html, StringComparison.Ordinal);
        Assert.Contains("Diese Firma", html, StringComparison.Ordinal);
        Assert.Contains("name=\"s_sample.maxNotes\"", html, StringComparison.Ordinal);
        var general = await admin.AssertPageAsync("/Settings/General?level=global", "Allgemein");
        Assert.Contains("name=\"s_files.maxSizeMb\"", general, StringComparison.Ordinal);
        Assert.Contains("name=\"s_publicUrl\"", general, StringComparison.Ordinal);

        using (var missing = await admin.PostFormAsync("/Settings/Module?id=sample&level=global", new Dictionary<string, string>
               {
                   ["Id"] = "sample",
                   ["Level"] = "global",
                   ["s_sample.forward"] = "true",
                   ["s_sample.forwardTo"] = string.Empty,
               }))
        {
            Assert.Equal(HttpStatusCode.OK, missing.StatusCode);
            Assert.Contains("Bitte gib einen Wert ein.", WebUtility.HtmlDecode(await missing.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        // an unknown module and the kernel as a "module": 404
        using (var unknown = await admin.GetAsync(new Uri("/Settings/Module?id=nothing", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        using (var kernel = await admin.GetAsync(new Uri("/Settings/Module?id=kernel", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, kernel.StatusCode);
        }
    }

    [GeneratedRegex("name=\"Revision\" value=\"(\\d+)\"")]
    private static partial Regex RevisionField();

    private static string Revision(string html) => RevisionField().Match(html).Groups[1].Value;
}
