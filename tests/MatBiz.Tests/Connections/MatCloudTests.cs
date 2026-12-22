using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Contracts;
using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Tests.Backup;
using MatBiz.Tests.Support;
using MatPlatform;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Connections;

/// <summary>Connecting the installation with MatCloud (C-04) against <see cref="FakeMatCloud"/>: the page, the services, what is kept and what never shows.</summary>
[Collection(CloudCollection.Name)]
public sealed class MatCloudTests(CloudFactory app)
{
    private const string Overview = "/Settings/Connections";
    private const string Page = "/Settings/Connections/MatCloud";

    [DatabaseFact]
    public async Task MatBiz_signs_in_as_matbiz_on_a_server()
    {
        var client = await app.FreshAsync();
        var audit = await app.LastAuditAsync();

        var html = await client.AssertPageAsync(Page, "MatCloud");
        Assert.Contains("value=\"https://matcloud.info\"", html, StringComparison.Ordinal);
        Assert.Contains("Mit MatCloud verbinden", html, StringComparison.Ordinal);

        using (var started = await client.PostFormAsync(Page, new Dictionary<string, string> { ["Server"] = FakeMatCloud.Server + "/" }, Page + "?handler=Connect"))
        {
            Assert.Equal((HttpStatusCode.Redirect, Page), (started.StatusCode, started.Headers.Location?.ToString()));
        }

        Assert.Equal(("matbiz", "server"), (app.Cloud.App, app.Cloud.Platform));

        // waiting: the code, the way to MatCloud, the script that waits; the overview says so too
        html = await client.AssertPageAsync(Page);
        Assert.Contains(">WXYZ-1234<", html, StringComparison.Ordinal);
        Assert.Contains("href=\"https://cloud.test/Connect?code=WXYZ-1234\" target=\"_blank\" rel=\"noopener noreferrer\"", html, StringComparison.Ordinal);
        Assert.Contains("/js/cloud-link.js", html, StringComparison.Ordinal);
        Assert.Equal("Pending", (await client.GetJsonAsync<StateAnswer>(Page + "?handler=State")).State);
        Assert.Contains("Wartet auf Bestätigung", await client.AssertPageAsync(Overview), StringComparison.Ordinal);

        // nobody confirmed yet
        using (var waiting = await client.PostFormAsync(Page, new Dictionary<string, string>(), Page + "?handler=Poll"))
        {
            Assert.Equal(HttpStatusCode.OK, waiting.StatusCode);
            Assert.Contains("Der Code ist noch nicht bestätigt.", WebUtility.HtmlDecode(await waiting.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        app.Cloud.Approve();
        using (var polled = await client.PostFormAsync(Page, new Dictionary<string, string>(), Page + "?handler=Poll"))
        {
            Assert.Equal(HttpStatusCode.Redirect, polled.StatusCode);
        }

        html = await client.AssertPageAsync(Page);
        Assert.Contains("Muster GmbH (firma)", html, StringComparison.Ordinal);
        Assert.Contains(">https://cloud.test<", html, StringComparison.Ordinal);
        Assert.Contains("Verbunden seit", html, StringComparison.Ordinal);
        Assert.Contains(">Prüfen<", html, StringComparison.Ordinal);
        Assert.Contains(">Trennen<", html, StringComparison.Ordinal);
        Assert.DoesNotContain("cloud-link.js", html, StringComparison.Ordinal);

        html = await client.AssertPageAsync(Overview, "Verbindungen");
        Assert.Contains("1 von 1 verbunden", html, StringComparison.Ordinal);
        Assert.Contains("Muster GmbH · cloud.test", html, StringComparison.Ordinal);
        Assert.True(await app.InScopeAsync(sp => Task.FromResult(sp.GetRequiredService<ICloudAccount>().IsConnected)));

        // one entry in the audit log, of the person who started it
        var entry = Assert.Single(await app.AuditAsync(audit));
        Assert.Equal(("connections.matcloud.connected", TestActors.AdminId, "Mit MatCloud verbunden: Muster GmbH (firma), cloud.test"), (entry.Action, entry.ActorId, entry.Summary));
    }

    [DatabaseFact]
    public async Task The_sign_in_is_found_without_anybody_on_the_page_and_noted_once()
    {
        await app.FreshAsync();
        var audit = await app.LastAuditAsync();
        await app.CloudAsync(c => c.StartConnectAsync(FakeMatCloud.Server));

        // an overloaded MatCloud for a moment does not end the sign-in
        app.Cloud.Answer = r => r.RequestUri!.AbsolutePath.EndsWith("/poll", StringComparison.Ordinal) ? FakeMatCloud.Refusal(HttpStatusCode.ServiceUnavailable) : null;
        await RoundsAsync(() => Task.FromResult(app.Cloud.Count("/link/poll") >= 2));
        Assert.Equal(CloudState.Pending, (await app.CloudAsync(c => c.StatusAsync())).State);

        app.Cloud.Answer = null;
        app.Cloud.Approve();
        await RoundsAsync(async () => (await app.CloudAsync(c => c.StatusAsync())).State == CloudState.Connected);

        // asked again by hand at the same moment: nothing more to note
        Assert.Equal(CloudState.Connected, (await app.CloudAsync(c => c.PollAsync())).State);
        var entry = Assert.Single(await app.AuditAsync(audit));
        Assert.Equal(TestActors.AdminId, entry.ActorId);
    }

    [DatabaseFact]
    public async Task A_device_removed_in_MatCloud_makes_the_connection_lost()
    {
        var client = await app.ConnectedAsync();
        app.Cloud.DeviceRemoved = true;

        using (var check = await client.PostFormAsync(Page, new Dictionary<string, string>(), Page + "?handler=Check"))
        {
            Assert.Equal(HttpStatusCode.Redirect, check.StatusCode);
        }

        Assert.Equal(CloudState.Lost, (await app.CloudAsync(c => c.StatusAsync())).State);
        Assert.False(await app.InScopeAsync(sp => Task.FromResult(sp.GetRequiredService<ICloudAccount>().IsConnected)));
        var html = await client.AssertPageAsync(Page);
        Assert.Contains("Verbindung verloren", html, StringComparison.Ordinal);
        Assert.Contains("MatCloud kennt dieses Gerät nicht mehr.", html, StringComparison.Ordinal);
        Assert.Contains(">Neu verbinden<", html, StringComparison.Ordinal);
        Assert.Contains(">Trennen<", html, StringComparison.Ordinal);
        Assert.Contains("0 von 1 verbunden", await client.AssertPageAsync(Overview), StringComparison.Ordinal);

        // "Neu verbinden" goes to the old address and needs nothing typed; a problem stands on the page
        app.Cloud.Unreachable = true;
        using (var refused = await client.PostFormAsync(Page, new Dictionary<string, string> { ["Server"] = FakeMatCloud.Server }, Page + "?handler=Connect"))
        {
            Assert.Contains("MatCloud (cloud.test) ist nicht erreichbar.", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        app.Cloud.Reset();
        using (var again = await client.PostFormAsync(Page, new Dictionary<string, string> { ["Server"] = FakeMatCloud.Server }, Page + "?handler=Connect"))
        {
            Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        }

        app.Cloud.Approve();
        Assert.Equal(CloudState.Connected, (await app.CloudAsync(c => c.PollAsync())).State);
    }

    [DatabaseFact]
    public async Task An_app_switched_off_in_MatCloud_keeps_the_token_and_says_so()
    {
        var client = await app.ConnectedAsync();
        var signIns = app.Cloud.Count("/devices/link");
        var kept = await File.ReadAllTextAsync(app.FilePath);
        app.Cloud.AppSwitchedOff = true;

        Assert.Equal(CloudState.SwitchedOff, (await app.CloudAsync(c => c.CheckAsync())).State);
        var html = await client.AssertPageAsync(Page);
        Assert.Contains("MatBiz ist in MatCloud ausgeschaltet.", html, StringComparison.Ordinal);
        Assert.Contains(">Prüfen<", html, StringComparison.Ordinal);
        Assert.Contains(">Trennen<", html, StringComparison.Ordinal);
        Assert.Contains("Ausgeschaltet", await client.AssertPageAsync(Overview), StringComparison.Ordinal);

        // the key is kept, but the way is not open for mail and backups
        Assert.Equal(kept, await File.ReadAllTextAsync(app.FilePath));
        Assert.False(await app.InScopeAsync(sp => Task.FromResult(sp.GetRequiredService<ICloudAccount>().IsConnected)));

        // nobody answers meanwhile: that says nothing new
        app.Cloud.Unreachable = true;
        Assert.Equal(CloudState.SwitchedOff, (await app.CloudAsync(c => c.CheckAsync())).State);
        app.Cloud.Unreachable = false;

        // switched on again: "Prüfen" is enough
        app.Cloud.AppSwitchedOff = false;
        Assert.Equal(CloudState.Connected, (await app.CloudAsync(c => c.CheckAsync())).State);
        Assert.True(await app.InScopeAsync(sp => Task.FromResult(sp.GetRequiredService<ICloudAccount>().IsConnected)));
        Assert.Equal(signIns, app.Cloud.Count("/devices/link"));
    }

    [DatabaseFact]
    public async Task Disconnect_signs_the_device_out_and_forgets_the_token()
    {
        var client = await app.ConnectedAsync();
        await app.CloudAsync(c => c.CheckAsync());
        var audit = await app.LastAuditAsync();
        Assert.Contains("data-confirm=\"MatBiz von MatCloud trennen? Die Sicherungen in MatCloud bleiben.\"", await client.AssertPageAsync(Page), StringComparison.Ordinal);

        using (var ended = await client.PostFormAsync(Page, new Dictionary<string, string>(), Page + "?handler=Disconnect"))
        {
            Assert.Equal(HttpStatusCode.Redirect, ended.StatusCode);
        }

        Assert.Equal(1, app.Cloud.Count("/api/v1/devices/logout"));
        Assert.False(File.Exists(app.FilePath));
        var status = await app.CloudAsync(c => c.StatusAsync());
        Assert.Equal((CloudState.NotConnected, (string?)null, (DateTimeOffset?)null), (status.State, status.Server, status.CheckedAt));
        Assert.Null(await app.InScopeAsync(sp => sp.GetRequiredService<ConnectionChecks>().LastAsync("matcloud")));
        Assert.Contains("Mit MatCloud verbinden", await client.AssertPageAsync(Page), StringComparison.Ordinal);
        var entry = Assert.Single(await app.AuditAsync(audit));
        Assert.Equal(("connections.matcloud.disconnected", "Von MatCloud getrennt: Muster GmbH (firma), cloud.test"), (entry.Action, entry.Summary));

        // a second click (another window) ends nothing and notes nothing
        Assert.Equal(CloudState.NotConnected, (await app.CloudAsync(c => c.DisconnectAsync())).State);
        Assert.Single(await app.AuditAsync(audit));

        // without MatCloud the key is forgotten all the same
        await app.ConnectedAsync();
        app.Cloud.Unreachable = true;
        Assert.Equal(CloudState.NotConnected, (await app.CloudAsync(c => c.DisconnectAsync())).State);
        Assert.False(File.Exists(app.FilePath));
    }

    [DatabaseFact]
    public async Task An_expired_code_says_so_and_offers_to_connect_again()
    {
        var client = await app.FreshAsync();
        await app.CloudAsync(c => c.StartConnectAsync(FakeMatCloud.Server));
        app.Clock.Advance(TimeSpan.FromMinutes(11));

        var html = await client.AssertPageAsync(Page);

        Assert.Contains("Der Code ist abgelaufen.", html, StringComparison.Ordinal);
        Assert.Contains("Mit MatCloud verbinden", html, StringComparison.Ordinal);
        Assert.DoesNotContain("WXYZ-1234", html, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_refused_code_says_so_and_a_cancelled_one_is_forgotten()
    {
        var client = await app.FreshAsync();
        var audit = await app.LastAuditAsync();
        await app.CloudAsync(c => c.StartConnectAsync(FakeMatCloud.Server));
        app.Cloud.Deny();
        Assert.Equal(CloudState.NotConnected, (await app.CloudAsync(c => c.PollAsync())).State);
        Assert.Contains("Die Anmeldung wurde in MatCloud abgelehnt.", await client.AssertPageAsync(Page), StringComparison.Ordinal);

        await app.CloudAsync(c => c.StartConnectAsync(FakeMatCloud.Server));
        using (var cancelled = await client.PostFormAsync(Page, new Dictionary<string, string>(), Page + "?handler=Cancel"))
        {
            Assert.Equal(HttpStatusCode.Redirect, cancelled.StatusCode);
        }

        app.Cloud.Approve();
        var status = await app.CloudAsync(c => c.PollAsync());
        Assert.Equal((CloudState.NotConnected, (string?)null), (status.State, status.MessageKey));
        Assert.Empty(await app.AuditAsync(audit));
    }

    [DatabaseFact]
    public async Task The_token_is_never_in_the_database_a_page_or_an_answer()
    {
        var client = await app.ConnectedAsync();
        await app.CloudAsync(c => c.CheckAsync());
        var seen = new List<string>
        {
            await client.TextAsync(Overview),
            await client.TextAsync(Page),
            await client.GetStringAsync(new Uri(Page + "?handler=State", UriKind.Relative)),
            await client.TextAsync("/Settings/General?level=global"),
        };

        // the answers of the platform and of the settings
        var platform = app.ApiClient();
        platform.DefaultRequestHeaders.Add("X-Api-Key", CloudFactory.ApiKey);
        foreach (var path in new[] { "/api", "/api/connections", "/api/configure", "/api/state" })
        {
            seen.Add(await platform.GetStringAsync(new Uri(path, UriKind.Relative)));
        }

        var form = await app.AsAsync(TestActors.Administrator(), sp => sp.GetRequiredService<SettingsService>().FormAsync("kernel", SettingScope.Global));
        seen.Add(string.Join('\n', form.Values.Select(v => $"{v.Key}={v.Value}")));

        // a MatCloud that sends the key back in its refusals, at a check, at the sign-out and at the next sign-in
        app.Cloud.Answer = _ => FakeMatCloud.Refusal(HttpStatusCode.InternalServerError, "kaputt: " + FakeMatCloud.Token);
        await app.CloudAsync(c => c.CheckAsync());
        seen.Add(await client.TextAsync(Page));
        seen.Add(await client.TextAsync(Overview));
        var file = await File.ReadAllTextAsync(app.FilePath);
        await app.CloudAsync(c => c.DisconnectAsync());
        using (var refused = await client.PostFormAsync(Page, new Dictionary<string, string> { ["Server"] = FakeMatCloud.Server }, Page + "?handler=Connect"))
        {
            seen.Add(await refused.Content.ReadAsStringAsync());
        }

        seen.Add((await Assert.ThrowsAsync<BizException>(() => app.CloudAsync(c => c.StartConnectAsync(FakeMatCloud.Server)))).ToString());

        Assert.All(seen, text => Assert.DoesNotContain(FakeMatCloud.Token, text, StringComparison.Ordinal));
        var rows = await app.EveryRowAsync();
        Assert.Contains(rows, r => r.Contains("connections.matcloud.connected", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Contains("connections.matcloud.checkState", StringComparison.Ordinal));
        Assert.DoesNotContain(rows, r => r.Contains(FakeMatCloud.Token, StringComparison.Ordinal));

        // the log has the calls with their headers, and the key in none of them
        Assert.Contains(app.Log.Lines, l => l.Contains("LogicalHandler", StringComparison.Ordinal) && l.Contains("Authorization: *", StringComparison.Ordinal));
        Assert.DoesNotContain(app.Log.Lines, l => l.Contains(FakeMatCloud.Token, StringComparison.Ordinal));

        // it is in one place only: protected in the data folder
        Assert.Contains("\"token\"", file, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(FakeMatCloud.Token, file, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_address_that_is_none_is_refused_before_anybody_is_asked()
    {
        var client = await app.FreshAsync();
        foreach (var address in new[] { "matcloud.info", "ftp://cloud.test", "https://admin:geheim@cloud.test", "https://cloud.test/?next=x", string.Empty })
        {
            using var response = await client.PostFormAsync(Page, new Dictionary<string, string> { ["Server"] = address }, Page + "?handler=Connect");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
            Assert.Contains("Gib eine Adresse mit https:// an", html, StringComparison.Ordinal);
        }

        Assert.Empty(app.Cloud.Requests);
    }

    [DatabaseFact]
    public async Task A_problem_stands_at_the_field_in_the_words_of_MatBiz()
    {
        var client = await app.FreshAsync();
        HttpResponseMessage Html(HttpStatusCode status) => new(status) { Content = new StringContent($"<html>{FakeMatCloud.RawMessage}</html>", null, "text/html") };
        HttpResponseMessage Start(string code, string url) => new(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"code":"{{code}}","verificationUrl":"{{url}}","pollToken":"p","expiresInSeconds":600,"intervalSeconds":2}""", null, "application/json"),
        };
        var cases = new (string Code, string Text, Func<HttpResponseMessage> Answer)[]
        {
            ("cloud_unreachable", "MatCloud (cloud.test) ist nicht erreichbar.", () => throw new HttpRequestException("reset")),
            ("cloud_unreachable", "MatCloud (cloud.test) ist nicht erreichbar.", () => throw new TaskCanceledException("too slow")),
            ("cloud_unreachable", "MatCloud (cloud.test) ist nicht erreichbar.", () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('x', (1024 * 1024) + 1), null, "application/json") }),
            ("cloud_refused", "Unter cloud.test antwortet keine MatCloud.", () => Html(HttpStatusCode.OK)),
            ("cloud_refused", "Unter cloud.test antwortet keine MatCloud.", () => Html(HttpStatusCode.NotFound)),
            ("cloud_refused", "Unter cloud.test antwortet keine MatCloud.", () => Html(HttpStatusCode.Found)),
            ("cloud_refused", "Unter cloud.test antwortet keine MatCloud.", () => Start("<b>x</b>", "https://cloud.test/Connect")),
            ("cloud_refused", "Unter cloud.test antwortet keine MatCloud.", () => Start("WXYZ-1234", "javascript:alert(1)")),
            ("cloud_refused", "Die MatCloud unter cloud.test lässt MatBiz nicht zu.", () => FakeMatCloud.Refusal(HttpStatusCode.BadRequest)),
            ("cloud_refused", "Die MatCloud unter cloud.test lässt MatBiz nicht zu.", () => FakeMatCloud.Refusal(HttpStatusCode.Forbidden)),
            ("cloud_refused", "Die MatCloud unter cloud.test hat gerade ein Problem.", () => FakeMatCloud.Refusal(HttpStatusCode.TooManyRequests)),
            ("cloud_refused", "Die MatCloud unter cloud.test hat gerade ein Problem.", () => FakeMatCloud.Refusal(HttpStatusCode.BadGateway)),
        };

        foreach (var (code, text, answer) in cases)
        {
            app.Cloud.Answer = _ => answer();
            using var response = await client.PostFormAsync(Page, new Dictionary<string, string> { ["Server"] = FakeMatCloud.Server }, Page + "?handler=Connect");
            var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Matches("class=\"mat-error\" id=\"[^\"]*-error\"[^>]*>[^<]*" + Regex.Escape(text), html);
            Assert.DoesNotContain(FakeMatCloud.RawMessage, html, StringComparison.Ordinal);
            Assert.Contains("value=\"" + FakeMatCloud.Server + "\"", html, StringComparison.Ordinal);

            var problem = await Assert.ThrowsAsync<BizException>(() => app.CloudAsync(c => c.StartConnectAsync(FakeMatCloud.Server)));
            Assert.Equal((code, "Server"), (problem.Code, problem.Field));
            Assert.Null(problem.InnerException);
            Assert.Equal(CloudState.NotConnected, (await app.CloudAsync(c => c.StatusAsync())).State);
        }

        Assert.DoesNotContain(app.Log.Lines, l => l.Contains(FakeMatCloud.RawMessage, StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task Only_an_administrator_of_the_installation_gets_in()
    {
        await app.ConnectedAsync();
        var calls = app.Cloud.Requests.Count;

        // a person with every right there is in the company, and no administrator
        var person = Random.Shared.NextInt64(10_000, 1_000_000_000);
        var company = await app.CreateCompanyAsync("Alle Rechte " + person, person);
        var rights = app.Services.GetRequiredService<IModules>().AllContributions<RightDefinition>().Select(r => r.Key).ToArray();
        Assert.Contains(KernelRights.SettingsManage, rights);
        var actor = TestActors.Person(company.Id, rights) with { PersonId = person };
        var client = app.ClientAs(actor);

        foreach (var path in new[] { Overview, Page, Page + "?handler=State" })
        {
            using var response = await client.GetAsync(new Uri(path, UriKind.Relative));
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"GET {path}: {(int)response.StatusCode}");
        }

        foreach (var path in new[] { Overview + "?handler=Check" }.Concat(new[] { "Connect", "Poll", "Cancel", "Check", "Disconnect" }.Select(h => $"{Page}?handler={h}")))
        {
            // with a valid form of a page the person may open: it is the right that is missing
            using var response = await client.PostFormAsync("/Settings/Mail", new Dictionary<string, string> { ["Server"] = FakeMatCloud.Server }, path);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"POST {path}: {(int)response.StatusCode}");
        }

        // the services stop the same person, whoever calls them
        await app.AsAsync(actor, async sp =>
        {
            var cloud = sp.GetRequiredService<ICloudAccount>();
            var connections = sp.GetRequiredService<ConnectionsService>();
            var checks = sp.GetRequiredService<ConnectionChecks>();
            foreach (var call in new Func<Task>[]
                     {
                         () => cloud.StatusAsync(), () => cloud.StartConnectAsync(FakeMatCloud.Server), () => cloud.PollAsync(), () => cloud.CancelConnectAsync(),
                         () => cloud.DisconnectAsync(), () => cloud.CheckAsync(), () => connections.ListAsync(), () => connections.CheckAllAsync(),
                         () => checks.SaveAsync("matcloud", "Connected"), () => checks.ClearAsync("matcloud"),
                     })
            {
                Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(call)).Code);
            }
        });

        Assert.Equal(calls, app.Cloud.Requests.Count);
        Assert.Equal(CloudState.Connected, (await app.CloudAsync(c => c.StatusAsync())).State);
    }

    [DatabaseFact]
    public async Task The_last_check_is_kept_and_is_no_setting_of_a_person()
    {
        var client = await app.ConnectedAsync();
        var admin = TestActors.Administrator();
        var form = await app.AsAsync(admin, sp => sp.GetRequiredService<SettingsService>().FormAsync("kernel", SettingScope.Global));

        app.Clock.Advance(TimeSpan.FromMinutes(5));
        var checkedAt = app.Clock.GetUtcNow();
        using (var all = await client.PostFormAsync(Overview, new Dictionary<string, string>(), Overview + "?handler=Check"))
        {
            Assert.Equal((HttpStatusCode.Redirect, Overview), (all.StatusCode, all.Headers.Location?.ToString()));
        }

        // opening the pages later asks nobody
        var calls = app.Cloud.Requests.Count;
        Assert.Matches("Geprüft [0-9]", await client.AssertPageAsync(Overview));
        Assert.Contains("Zuletzt geprüft", await client.AssertPageAsync(Page), StringComparison.Ordinal);
        Assert.Equal(checkedAt, (await app.CloudAsync(c => c.StatusAsync())).CheckedAt);
        Assert.Equal(calls, app.Cloud.Requests.Count);

        // on no form and in no answer; a check in between is no conflict for the one who saves the form
        Assert.DoesNotContain(form.Definitions, d => d.Key.StartsWith("connections.", StringComparison.Ordinal));
        Assert.DoesNotContain("connections.matcloud", await client.TextAsync("/Settings/General?level=global"), StringComparison.Ordinal);
        var after = await app.AsAsync(admin, sp => sp.GetRequiredService<SettingsService>().FormAsync("kernel", SettingScope.Global));
        Assert.Equal(form.Revision, after.Revision);
        await app.AsAsync(admin, async sp =>
        {
            var settings = sp.GetRequiredService<SettingsService>();
            var saved = await settings.SaveAsync("kernel", SettingScope.Global, new SettingsInput(new Dictionary<string, string?> { [KernelSettings.PublicUrl] = "https://biz.example.test" }, null, form.Revision));
            Assert.True(saved.Saved);
            var refused = await settings.SaveAsync("kernel", SettingScope.Global, new SettingsInput(new Dictionary<string, string?> { ["connections.matcloud.checkState"] = "Connected" }, null));
            Assert.Equal(SettingRules.Unknown, refused.Errors["connections.matcloud.checkState"].TextKey);
        });

        // the public address names the device at the next sign-in
        await app.ConnectedAsync();
        Assert.Equal("MatBiz (biz.example.test)", app.Cloud.DeviceName);
        await app.AsAsync(admin, sp => sp.GetRequiredService<SettingsService>().SaveAsync("kernel", SettingScope.Global, new SettingsInput(new Dictionary<string, string?> { [KernelSettings.PublicUrl] = null }, null)));
    }

    [DatabaseFact]
    public async Task A_check_without_an_answer_keeps_the_connection_and_says_so()
    {
        var client = await app.ConnectedAsync();
        app.Cloud.Unreachable = true;

        var status = await app.CloudAsync(c => c.CheckAsync());

        Assert.Equal((CloudState.Connected, "connections.MatCloud.Check.Unreachable"), (status.State, status.MessageKey));
        Assert.Contains("MatCloud hat bei der letzten Prüfung nicht geantwortet.", await client.AssertPageAsync(Page), StringComparison.Ordinal);
        Assert.Contains("Nicht erreichbar", await client.AssertPageAsync(Overview), StringComparison.Ordinal);

        app.Cloud.Unreachable = false;
        status = await app.CloudAsync(c => c.CheckAsync());
        Assert.Equal((CloudState.Connected, (string?)null), (status.State, status.MessageKey));
    }

    [DatabaseFact]
    public async Task The_fixed_words_stand_on_the_pages_in_every_state()
    {
        var client = await app.FreshAsync();
        var pages = new List<string> { await client.TextAsync(Overview), await client.TextAsync(Page) };
        await app.CloudAsync(c => c.StartConnectAsync(FakeMatCloud.Server));
        pages.Add(await client.TextAsync(Page));
        app.Cloud.Approve();
        await app.CloudAsync(c => c.PollAsync());
        pages.AddRange([await client.TextAsync(Overview), await client.TextAsync(Page)]);
        app.Cloud.AppSwitchedOff = true;
        await app.CloudAsync(c => c.CheckAsync());
        pages.AddRange([await client.TextAsync(Overview), await client.TextAsync(Page)]);
        app.Cloud.AppSwitchedOff = false;
        app.Cloud.DeviceRemoved = true;
        await app.CloudAsync(c => c.CheckAsync());
        pages.AddRange([await client.TextAsync(Overview), await client.TextAsync(Page)]);

        var together = string.Join('\n', pages);
        Assert.All(new[] { ">Verbindungen<", ">Mit MatCloud verbinden<", ">Prüfen<", ">Alle prüfen<", ">Neu verbinden<", ">Trennen<" }, word => Assert.Contains(word, together, StringComparison.Ordinal));
        Assert.All(new[] { "ThixCloud", "Entfernen", ">Cloud<" }, word => Assert.DoesNotContain(word, together, StringComparison.Ordinal));

        // in English too, without a German word left
        var english = app.ClientAs(TestActors.Administrator() with { Language = "en" });
        english.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        var en = await english.AssertPageAsync(Page);
        Assert.Contains(">Connect again<", en, StringComparison.Ordinal);
        Assert.DoesNotContain("Verbindung", en, StringComparison.Ordinal);
    }

    /// <summary>Moves the clock of the app in steps of the sign-in until <paramref name="done"/>; a counted number of rounds, never the time of the machine.</summary>
    private async Task RoundsAsync(Func<Task<bool>> done)
    {
        for (var round = 0; round < 100; round++)
        {
            if (await done())
            {
                return;
            }

            app.Clock.Advance(TimeSpan.FromSeconds(3));
            await Task.Delay(50);
        }

        Assert.Fail("The sign-in was not asked about in time.");
    }

    private sealed record StateAnswer(string State);
}
