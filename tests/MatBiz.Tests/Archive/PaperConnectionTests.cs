using System.Net;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Shell;
using MatBiz.Kernel.Archive;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Shell;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Archive;

/// <summary>The connection of a company with MatPaper (C-07): entered by hand, one per company, and a key nobody ever sees again.</summary>
[Collection(PaperCollection.Name)]
public sealed class PaperConnectionTests(InvoicingFactory app)
{
    private static readonly Dictionary<string, string> Nothing = [];

    [DatabaseFact]
    public async Task The_settings_page_shows_and_saves_the_connection()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        using var client = app.ClientAs(admin);

        // the first form asks for two things only
        var html = await client.AssertPageAsync(PaperKit.Page, "MatPaper");
        Assert.Contains("Lege in MatPaper einen Benutzer \u201eMatBiz\u201c an", html, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"PullTag\"", html, StringComparison.Ordinal);
        Assert.Contains("Gib die Adresse deines MatPaper an", await PostAsync(client, new() { ["Server"] = "file:///etc/passwd", ["Key"] = FakePaper.Key }), StringComparison.Ordinal);
        Assert.Contains("Bitte gib den Schl\u00fcssel an.", await PostAsync(client, new() { ["Server"] = paper.Address }), StringComparison.Ordinal);
        Assert.Empty(paper.Asked);

        await PostAsync(client, new() { ["Server"] = paper.Address + "/", ["Key"] = FakePaper.Key });
        html = await client.AssertPageAsync(PaperKit.Page);
        Assert.Contains("Die Verbindung mit MatPaper funktioniert.", html, StringComparison.Ordinal);
        Assert.Contains("<dd>MatBiz</dd>", html, StringComparison.Ordinal);
        Assert.Contains("<dd>ERP</dd>", html, StringComparison.Ordinal);
        Assert.Contains("Das Modul Dokumente kannst du ausschalten; seine Dateien bleiben.", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/Settings/Modules\"", html, StringComparison.Ordinal);

        // connecting changed none of the choices
        var status = await app.PaperStatusAsync(admin);
        Assert.Equal(["Lokal", "NAS"], status.Locations.Select(l => l.Name));
        Assert.Matches("<option[^>]*value=\"3\"[^>]*>\\s*NAS\\s*</option>", html);
        Assert.Equal((true, true, "Rechnung", "MatBiz", "MatBiz", 0, false), (status.Connected, status.IsFiling, status.Type, status.Tag, status.PullTag, status.PullHours, status.Common));

        await PostAsync(client, new()
        {
            ["Server"] = paper.Address, ["FileInvoices"] = "true", ["DocumentType"] = "Ausgangsrechnung", ["Tag"] = "ERP", ["StorageLocation"] = "3", ["Common"] = "true", ["PullTag"] = "Buchen", ["PullType"] = "Vertrag",
            ["PullHours"] = "12",
        });
        status = await app.PaperStatusAsync(admin);
        Assert.Equal(("Ausgangsrechnung", "ERP", 3L, true, "Buchen", "Vertrag", 12), (status.Type, status.Tag, status.StorageLocation!.Value, status.Common, status.PullTag, status.PullType, status.PullHours));
        Assert.Contains("Die Dokumentart \u201eAusgangsrechnung\u201c gibt es in MatPaper nicht.", await client.AssertPageAsync(PaperKit.Page), StringComparison.Ordinal);

        // empty is empty, not the default again
        await PostAsync(client, new() { ["Server"] = paper.Address, ["PullHours"] = "0" });
        status = await app.PaperStatusAsync(admin);
        Assert.Equal((false, null, null, null), (status.Files, status.Type, status.Tag, status.PullTag));
        Assert.Equal("archive_no_tag", await InvoicingFactory.CodeAsync(() => app.PullAsync(admin)));

        // two people at once: the later one sees what is stored
        await app.ConnectPaperAsync(admin, paper, i => i with { Tag = "Anders" });
        using (var stale = await client.PostFormAsync(PaperKit.Page, new Dictionary<string, string> { ["Server"] = paper.Address, ["Tag"] = "Alt", ["Revision"] = "1" }))
        {
            Assert.Contains("inzwischen ge\u00e4ndert", WebUtility.HtmlDecode(await stale.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        Assert.Equal("Anders", (await app.PaperStatusAsync(admin)).Tag);

        // checked, then ended: address and key are gone, the choices stay
        using (await client.PostFormAsync(PaperKit.Page, Nothing, PaperKit.Page + "?handler=Check"))
        {
            Assert.Contains("Die Verbindung mit MatPaper funktioniert.", await client.AssertPageAsync(PaperKit.Page), StringComparison.Ordinal);
        }

        using (await client.PostFormAsync(PaperKit.Page, Nothing, PaperKit.Page + "?handler=Disconnect"))
        {
            Assert.Contains("MatPaper ist getrennt. Die Dokumente dort bleiben.", await client.AssertPageAsync(PaperKit.Page), StringComparison.Ordinal);
        }

        status = await app.PaperStatusAsync(admin);
        Assert.Equal((false, null, false, "Anders", null), (status.Connected, status.Address, status.HasKey, status.Tag, status.LastCheck));

        // with the module off there is nothing to replace
        await app.ConnectPaperAsync(admin, paper);
        await app.WhileOffAsync(company, ModuleIds.Documents, async () =>
            Assert.DoesNotContain("Das Modul Dokumente", await client.AssertPageAsync(PaperKit.Page), StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task The_key_is_never_shown_logged_or_answered()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        var log = app.Listen();
        using var client = app.ClientAs(admin);
        await PostAsync(client, new() { ["Server"] = paper.Address, ["Key"] = FakePaper.Key });
        await app.InvoiceAsync(admin);
        paper.Put();
        await app.WorkAsync(company);
        await app.PullAsync(admin);

        // MatPaper repeats the key in its answers: in a sentence, in a title
        paper.Put("Titel " + FakePaper.Key);
        await app.PullAsync(admin);
        await app.InvoiceAsync(admin);
        paper.Answer = http => http.Request.Method == "POST" ? FakePaper.Error(400, "file", "Bad key " + FakePaper.Key) : null;
        await app.WorkAsync(company);
        paper.Answer = _ => Results.StatusCode(500);
        await app.AsAsync(admin, sp => sp.GetRequiredService<PaperConnectionService>().CheckAsync());

        // on a form that comes back, on every page, in every answer of the API, in the audit log and in the log
        var seen = new List<string> { await PostAsync(client, new() { ["Server"] = "nope", ["Key"] = FakePaper.Key }) };
        foreach (var url in new[] { "", "/Jobs", "/Receipts" })
        {
            seen.Add(await client.AssertPageAsync(PaperKit.Page + url));
        }

        foreach (var url in new[] { "status", "jobs", "receipts" })
        {
            seen.Add(await client.GetStringAsync(new Uri(PaperKit.Api + url, UriKind.Relative)));
        }

        seen.Add(await client.GetStringAsync(new Uri("/api/apps/v1/settings", UriKind.Relative)));
        seen.Add(JsonSerializer.Serialize(await app.AsAsync(admin, sp => sp.GetRequiredService<AuditTrail>().SearchAsync(new AuditQuery("paper.key")))));
        seen.Add(new PaperConnectionInput(paper.Address, FakePaper.Key).ToString());
        seen.Add(new PaperTarget(paper.Address, FakePaper.Key).ToString());
        seen.AddRange(log.Lines);
        Assert.Contains(seen, s => s.Contains("paper.key", StringComparison.Ordinal));
        Assert.Contains(log.Lines, l => l.Contains("MatPaper gave no answer to use", StringComparison.Ordinal));
        Assert.DoesNotContain(seen, s => s.Contains(FakePaper.Key, StringComparison.Ordinal) || s.Contains("only-for-this-test", StringComparison.Ordinal));

        // it is stored as a secret
        var row = await app.AsAsync(admin, sp => sp.GetRequiredService<SettingsStore>().LevelAsync(company, "kernel", CancellationToken.None));
        Assert.True(row.Values[PaperSettings.Key].IsSecret);
        Assert.DoesNotContain(FakePaper.Key, row.Values[PaperSettings.Key].Value, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_key_goes_nowhere_but_to_its_address()
    {
        await using var elsewhere = await FakePaper.StartAsync();
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        await app.InvoiceAsync(admin);
        await app.DispatchAsync();

        // a redirect is not followed, whatever is asked
        paper.Answer = http => Results.Redirect(elsewhere.Address + http.Request.Path, preserveMethod: true);
        Assert.Equal("archive.Problem.NoPaper", await CheckAsync(admin));
        await app.SendAsync(company);
        Assert.False((await app.PullAsync(admin)).Complete);
        Assert.Empty(elsewhere.Asked);
        paper.Answer = null;

        // another address needs the key anew; the settings of the page do not offer a way around
        using var client = app.ClientAs(admin);
        Assert.Contains("Gib f\u00fcr die neue Adresse auch den Schl\u00fcssel ein.", await PostAsync(client, new() { ["Server"] = elsewhere.Address }), StringComparison.Ordinal);
        var saved = await app.AsAsync(admin, sp => sp.GetRequiredService<SettingsService>().SaveAsync(
            "kernel", SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { [PaperSettings.Address] = elsewhere.Address })));
        Assert.NotEmpty(saved.Errors);
        Assert.Equal(paper.Address, (await app.PaperStatusAsync(admin)).Address);
        Assert.Empty(elsewhere.Asked);

        // with a key of its own it starts anew: what the first one said is forgotten
        await app.ConnectPaperAsync(admin, elsewhere.Address, "mp_other", check: false);
        var status = await app.PaperStatusAsync(admin);
        Assert.Equal((null, null, null, 0), (status.Person, status.CanWrite, status.LastCheck, status.Locations.Count));
        await CheckAsync(admin);
        Assert.All(elsewhere.Asked, a => Assert.Equal("Bearer mp_other", a.Authorization));
        Assert.All(paper.Asked, a => Assert.Equal("Bearer " + FakePaper.Key, a.Authorization));
        status = await app.PaperStatusAsync(admin);
        Assert.Equal("archive.Problem.KeyRefused", status.LastCheck!.MessageKey);
    }

    [DatabaseFact]
    public async Task What_goes_wrong_is_said_in_words_of_ours()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        using var client = app.ClientAs(admin);
        foreach (var (answer, words) in new (IResult, string)[]
        {
            (Results.StatusCode(401), "MatPaper nimmt den Schl\u00fcssel nicht an."),
            (Results.StatusCode(404), "Unter der Adresse antwortet kein MatPaper."),
            (Results.StatusCode(429), "MatPaper bekommt gerade zu viele Anfragen."),
            (Results.Text("raw words", statusCode: 503), "MatPaper hat gerade ein Problem."),
            (Results.Text("<html>raw words</html>", "text/html"), "Unter der Adresse antwortet kein MatPaper."),
            (Results.Text("""{"displayName":"raw words"}""", "application/json"), "Unter der Adresse antwortet kein MatPaper."),
            (Results.Text(new string(' ', PaperClient.MaxAnswerBytes + 1), "application/json"), "Unter der Adresse antwortet kein MatPaper."),
        })
        {
            paper.Answer = _ => answer;
            using (await client.PostFormAsync(PaperKit.Page, Nothing, PaperKit.Page + "?handler=Check"))
            {
                var html = await client.AssertPageAsync(PaperKit.Page);
                Assert.Contains(words, html, StringComparison.Ordinal);
                Assert.DoesNotContain("raw words", html, StringComparison.Ordinal);
            }
        }

        // an older MatPaper without the two lists is one all the same
        paper.Answer = http => http.Request.Path != "/api/v1/me" ? Results.StatusCode(404) : null;
        Assert.Null(await CheckAsync(admin));
    }

    [DatabaseFact]
    public async Task Without_a_binding_no_handler_runs_no_page_links_and_the_api_says_not_connected()
    {
        var (company, admin) = await app.PaperCompanyAsync();
        await app.InvoiceAsync(admin);
        Assert.Equal(0, await app.WorkAsync(company));
        Assert.Empty(await app.JobsAsync(admin));
        using var client = app.ClientAs(admin);
        foreach (var url in new[] { "/", "/Settings", PaperKit.Page })
        {
            var html = await client.AssertPageAsync(url);
            Assert.DoesNotContain(PaperKit.Page + "/Jobs", html, StringComparison.Ordinal);
            Assert.DoesNotContain(PaperKit.Page + "/Receipts", html, StringComparison.Ordinal);
            Assert.DoesNotContain(PaperKit.Page + "/Backfill", html, StringComparison.Ordinal);
        }

        Assert.False(JsonDocument.Parse(await client.GetStringAsync(new Uri(PaperKit.Api + "status", UriKind.Relative))).RootElement.GetProperty("connected").GetBoolean());
        var id = Guid.NewGuid();
        foreach (var (method, url) in new[]
        {
            ("GET", "jobs"), ("POST", $"jobs/{id}/retry"), ("GET", "receipts"), ("GET", $"receipts/{id}/file"), ("POST", "receipts/pull"), ("PUT", $"receipts/{id}/status"), ("POST", $"receipts/{id}/take"),
        })
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), PaperKit.Api + url);
            request.Content = method == "PUT" ? new StringContent("""{"status":"Done"}""", System.Text.Encoding.UTF8, "application/json") : null;
            using var answer = await client.SendAsync(request);
            Assert.True(answer.StatusCode == HttpStatusCode.Conflict, $"{method} {url} answered {(int)answer.StatusCode}");
            Assert.Equal(ArchiveErrors.NotConnected, JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());
        }

        // connected, the menu has the receipts with their count, for whoever may read them
        await using var paper = await FakePaper.StartAsync();
        await app.ConnectPaperAsync(admin, paper);
        paper.Put();
        await app.PullAsync(admin);
        var entry = await MenuAsync(admin);
        Assert.Equal(("Belege aus MatPaper", "1"), (entry!.Title, entry.Badge!.Text));
        Assert.Null(await MenuAsync(TestActors.Person(company)));
        using var api = await client.PostAsync(new Uri(PaperKit.Api + "receipts/pull", UriKind.Relative), null);
        Assert.Equal(HttpStatusCode.OK, api.StatusCode);
        Assert.Equal(1, JsonDocument.Parse(await client.GetStringAsync(new Uri(PaperKit.Api + "status", UriKind.Relative))).RootElement.GetProperty("newReceipts").GetInt32());
    }

    [DatabaseFact]
    public async Task Every_company_has_its_own_connection_and_a_right_is_enough()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        var (other, otherAdmin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        Assert.False((await app.PaperStatusAsync(otherAdmin)).Connected);
        Assert.Null((await app.PaperStatusAsync(otherAdmin)).LastCheck);

        // whoever may manage the connections of the company, and nobody else
        var manager = TestActors.Person(company, KernelRights.ConnectionsManage);
        Assert.Null(await CheckAsync(manager));
        using (var client = app.ClientAs(manager))
        {
            await client.AssertPageAsync(PaperKit.Page);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(new Uri(PaperKit.Page + "/Receipts", UriKind.Relative))).StatusCode);
        }

        using (var client = app.ClientAs(TestActors.Person(company, KernelRights.ArchiveRead, KernelRights.ArchiveManage, KernelRights.SettingsManage)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(new Uri(PaperKit.Page, UriKind.Relative))).StatusCode);
        }

        Assert.Equal("forbidden", await InvoicingFactory.CodeAsync(() => app.PaperStatusAsync(TestActors.Person(company))));

        // the right of a company says nothing about a connection of the installation
        Assert.Equal("forbidden", await InvoicingFactory.CodeAsync(() => app.AsAsync(manager, sp => sp.GetRequiredService<ConnectionChecks>().SaveAsync("mail", "Connected", null))));
        Assert.NotEqual(company, other);

        // the card is the one of the company the administrator works in, without one it is not connected
        var card = await app.AsAsync(admin, sp => sp.GetServices<IConnectionCard>().Single(c => c.Id == PaperConnectionService.ConnectionId).DescribeAsync());
        Assert.Equal(("Connected", "Ersetzt das Modul Dokumente"), (card.State.ToString(), card.Facts[2].Text));
        card = await app.AsAsync(TestActors.Administrator(), sp => sp.GetServices<IConnectionCard>().Single(c => c.Id == PaperConnectionService.ConnectionId).DescribeAsync());
        Assert.Equal("NotConnected", card.State.ToString());
    }

    private Task<string?> CheckAsync(BizActor actor) => app.AsAsync(actor, sp => sp.GetRequiredService<PaperConnectionService>().CheckAsync());

    private async Task<MenuItemDto?> MenuAsync(BizActor actor) =>
        (await app.AsAsync(actor, sp => sp.GetRequiredService<MenuService>().BuildAsync())).AllItems.SingleOrDefault(i => i.Href == PaperKit.Page + "/Receipts");

    /// <summary>Sends the form of the page with the revision it shows; the answer as text, empty after a redirect.</summary>
    private async Task<string> PostAsync(HttpClient client, Dictionary<string, string> fields)
    {
        var html = await client.AssertPageAsync(PaperKit.Page);
        var marker = "name=\"Revision\" value=\"";
        var start = html.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        fields["Revision"] = html[start..html.IndexOf('"', start)];
        using var answer = await client.PostFormAsync(PaperKit.Page, fields);
        return WebUtility.HtmlDecode(await answer.Content.ReadAsStringAsync());
    }
}
