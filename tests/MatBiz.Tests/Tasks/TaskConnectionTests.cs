using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatBiz.Contracts;
using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Tasks;
using MatBiz.Host.Platform;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Tasks;
using MatBiz.Tests.Backup;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Tests.Tasks;

/// <summary>The connection of a company with MatDo (C-08): a code confirmed over there, one key per company nobody ever sees, a project, and what is said when something is wrong.</summary>
[Collection(TaskCollection.Name)]
public sealed class TaskConnectionTests(BizFactory app)
{
    [DatabaseFact]
    public async Task MatBiz_signs_in_at_MatDo_like_a_device_and_keeps_only_the_token_as_a_secret()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync();
        using var client = app.ClientAs(office.Admin);

        // an address first; a wrong one stays on the page
        Assert.Contains("name=\"Server\"", await client.AssertPageAsync(TaskKit.Page, "MatDo"), StringComparison.Ordinal);
        Assert.Contains("Gib die Adresse deines MatDo an", await client.PressAsync("Connect", new() { ["Server"] = "file:///etc/passwd" }), StringComparison.Ordinal);
        Assert.Empty(matDo.Asked);
        Assert.Empty(await client.PressAsync("Connect", new() { ["Server"] = matDo.Address + "/" }));

        // then the code, until somebody confirms it (428)
        var html = await client.AssertPageAsync(TaskKit.Page);
        Assert.Contains("WXYZ-1234", html, StringComparison.Ordinal);
        Assert.Contains($"href=\"{matDo.Address}/Account/Apps/Link?code=WXYZ-1234\"", html, StringComparison.Ordinal);
        Assert.Contains("Der Code ist noch nicht bestätigt.", await client.PressAsync("Poll"), StringComparison.Ordinal);
        Assert.Equal("Pending", JsonDocument.Parse(await client.GetStringAsync(new Uri(TaskKit.Page + "?handler=State", UriKind.Relative))).RootElement.GetProperty("state").GetString());
        var start = matDo.Bodies("POST device/start").Single();
        Assert.Equal("matbiz", start["client"]!.GetValue<string>());
        Assert.StartsWith("MatBiz · Aufgaben ", start["deviceName"]!.GetValue<string>(), StringComparison.Ordinal);

        matDo.Decide(allow: true);
        await client.PressAsync("Poll");
        html = await client.AssertPageAsync(TaskKit.Page);
        Assert.Contains(">Verbunden<", html, StringComparison.Ordinal);
        Assert.Contains("Anna 7", html, StringComparison.Ordinal);
        Assert.Contains(matDo.Projects, p => p.Name == "MatBiz");

        // what is kept is the key alone, encrypted; the code is nowhere
        var level = await LevelAsync(office);
        var token = Assert.Single(matDo.Keys);
        Assert.True(level.Values[TaskSettings.Key].IsSecret);
        Assert.NotEqual(token, level.Values[TaskSettings.Key].Value);
        var code = matDo.Bodies("POST device/poll")[0]["deviceCode"]!.GetValue<string>();
        Assert.DoesNotContain(level.Values.Values, v => v.Value is { } value && (value.Contains(token, StringComparison.Ordinal) || value.Contains(code, StringComparison.Ordinal)));

        // the sign-in itself carries no key, everything after it does
        Assert.All(matDo.Asked, a => Assert.Equal(a.Request.StartsWith("POST device/", StringComparison.Ordinal) ? string.Empty : "Bearer " + token, a.Authorization));
    }

    [DatabaseFact]
    public async Task The_code_is_asked_about_without_anybody_on_the_page()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync();
        await office.TasksAsync(t => t.StartConnectAsync(matDo.Address));
        matDo.Decide(allow: true);
        for (var i = 0; i < 100 && (await office.StatusAsync()).State != TaskBoardState.Connected; i++)
        {
            app.Clock.Advance(TimeSpan.FromSeconds(3));
            await Task.Delay(50);
        }

        Assert.Equal((TaskBoardState.Connected, "Anna 7"), await StateAsync(office));
        Assert.Single(matDo.Keys);
    }

    [DatabaseFact]
    public async Task A_refused_an_expired_and_a_cancelled_code_leave_no_connection()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync();
        await office.TasksAsync(t => t.StartConnectAsync(matDo.Address));
        matDo.Decide(allow: false);
        var status = await office.TasksAsync(t => t.PollAsync());
        Assert.Equal((TaskBoardState.NotConnected, "Die Anmeldung wurde in MatDo abgelehnt. Verbinde noch einmal."), (status.State, status.Problem));

        // the address is there again, nobody types it twice
        Assert.Equal(matDo.Address, status.Address);
        await office.TasksAsync(t => t.StartConnectAsync(matDo.Address));
        app.Clock.Advance(TimeSpan.FromMinutes(11));
        status = await office.StatusAsync();
        Assert.Equal((TaskBoardState.NotConnected, "Der Code ist abgelaufen. Verbinde noch einmal."), (status.State, status.Problem));

        // cancelled here, confirmed there: the key is not taken
        await office.TasksAsync(t => t.StartConnectAsync(matDo.Address));
        await office.TasksAsync(t =>
        {
            t.CancelConnect();
            return Task.CompletedTask;
        });
        matDo.Decide(allow: true);
        status = await office.TasksAsync(t => t.PollAsync());
        Assert.Equal((TaskBoardState.NotConnected, null), (status.State, status.Problem));
        Assert.False((await LevelAsync(office)).Values.ContainsKey(TaskSettings.Key));
    }

    [DatabaseFact]
    public async Task An_address_without_the_interface_says_so()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync();
        using var client = app.ClientAs(office.Admin);
        foreach (var (answer, words) in new (Func<HttpContext, IResult?>, string)[]
        {
            (_ => Results.StatusCode(404), "antwortet kein MatDo, das Apps verbinden kann"),
            (_ => FakeMatDo.Error(404, "not_found", "raw words"), "antwortet kein MatDo, das Apps verbinden kann"),
            (_ => Results.Text("<html>raw words</html>", "text/html"), "antwortet kein MatDo, das Apps verbinden kann"),
            (_ => Results.Json(new { deviceCode = "x", userCode = "A", verificationUrl = "javascript:alert(1)" }), "antwortet kein MatDo, das Apps verbinden kann"),
            (_ => Results.StatusCode(503), "MatDo hat gerade ein Problem."),
            (_ => FakeMatDo.Error(429, "rate_limited", "raw words"), "MatDo bekommt gerade zu viele Anfragen."),
        })
        {
            matDo.Answer = answer;
            var html = await client.PressAsync("Connect", new() { ["Server"] = matDo.Address });
            Assert.Contains(words, html, StringComparison.Ordinal);
            Assert.DoesNotContain("raw words", html, StringComparison.Ordinal);
            Assert.DoesNotContain("javascript:alert", html, StringComparison.Ordinal);
        }

        Assert.Equal(TaskBoardState.NotConnected, (await office.StatusAsync()).State);
    }

    [DatabaseFact]
    public async Task The_token_is_never_shown_logged_or_answered()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var log = new CapturedLog();
        app.Services.GetRequiredService<ILoggerFactory>().AddProvider(log);
        var office = await app.OfficeAsync();
        using var client = app.ClientAs(office.Admin);
        await client.PressAsync("Connect", new() { ["Server"] = matDo.Address });
        var seen = new List<string> { await client.AssertPageAsync(TaskKit.Page) };
        var code = "dc_";
        matDo.Decide(allow: true);
        await client.PressAsync("Poll");
        var token = Assert.Single(matDo.Keys);
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key()));
        await office.WorkAsync();

        // MatDo repeats the key in its answers: in a sentence, in a name
        matDo.Projects.Add(new FakeProject { Id = "900", Name = "Projekt " + token });
        seen.Add(await client.AssertPageAsync(TaskKit.Page + "?project=true"));
        matDo.Answer = http => http.Request.Method == "POST" ? FakeMatDo.Error(422, "invalid", "Bad key " + token, "content") : null;
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key()));
        await office.WorkAsync();
        Assert.Equal(1, (await office.StatusAsync()).Failed);
        seen.Add(await client.AssertPageAsync(TaskKit.Page));
        Assert.Contains("Bad key ***", seen[^1], StringComparison.Ordinal);
        matDo.Answer = _ => Results.StatusCode(500);
        await client.PressAsync("Check");
        seen.Add(await client.AssertPageAsync(TaskKit.Page));
        seen.Add(await client.AssertPageAsync("/Settings/Connections"));
        seen.Add(await client.GetStringAsync(new Uri("/api/apps/v1/settings", UriKind.Relative)));
        seen.Add(JsonSerializer.Serialize(await app.AsAsync(office.Admin, sp => sp.GetRequiredService<AuditTrail>().SearchAsync(new AuditQuery("tasks.key")))));
        seen.Add(new TaskTarget(matDo.Address, token).ToString());
        seen.Add(new TaskSignInAnswer(TaskSignInResult.Granted, token).ToString());
        seen.Add(new TaskSignIn("dc_1", "A", matDo.Address, TimeSpan.Zero, TimeSpan.Zero).ToString());
        seen.AddRange(log.Lines);
        Assert.Contains(seen, s => s.Contains("tasks.key", StringComparison.Ordinal));
        Assert.Contains(log.Lines, l => l.Contains("MatDo did not do it: Busy", StringComparison.Ordinal));
        Assert.DoesNotContain(seen, s => s.Contains(token, StringComparison.Ordinal) || s.Contains("only-for-this-test", StringComparison.Ordinal) || s.Contains(code, StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task The_key_goes_nowhere_but_to_its_address()
    {
        await using var elsewhere = await FakeMatDo.StartAsync();
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key()));

        // a redirect is not followed, whatever is asked
        matDo.Answer = http => Results.Redirect(elsewhere.Address + http.Request.Path, preserveMethod: true);
        await office.WorkAsync();
        Assert.Equal("tasks.Problem.NoMatDo", await office.TasksAsync(t => t.CheckAsync()));
        Assert.Empty(elsewhere.Asked);
        matDo.Answer = null;

        // while it is connected another address counts for nothing: "Neu verbinden" goes to the stored one
        await office.TasksAsync(t => t.StartConnectAsync(elsewhere.Address));
        Assert.Empty(elsewhere.Asked);
        Assert.Equal(matDo.Address, (await office.StatusAsync()).Address);
        await office.TasksAsync(t =>
        {
            t.CancelConnect();
            return Task.CompletedTask;
        });

        // and no other form of the settings changes it
        var saved = await app.AsAsync(office.Admin, sp => sp.GetRequiredService<SettingsService>().SaveAsync(
            "kernel", SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { [TaskSettings.Address] = elsewhere.Address })));
        Assert.NotEmpty(saved.Errors);

        // "Trennen" forgets the key; the next MatDo gives one of its own
        var old = Assert.Single(matDo.Keys);
        await office.TasksAsync(t => t.DisconnectAsync());
        Assert.All(new[] { TaskSettings.Address, TaskSettings.Key }, k => Assert.Null(LevelAsync(office).GetAwaiter().GetResult().Values[k].Value));
        var before = matDo.Asked.Count;
        await office.ConnectAsync(elsewhere);
        await office.WorkAsync();
        Assert.Equal(before, matDo.Asked.Count);
        Assert.Single(elsewhere.Live);
        Assert.DoesNotContain(elsewhere.Asked, a => a.Authorization.Contains(old, StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task What_goes_wrong_is_said_in_words_of_ours()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        using var client = app.ClientAs(office.Admin);
        foreach (var (answer, words) in new (IResult, string)[]
        {
            (Results.StatusCode(404), "Unter der Adresse antwortet kein MatDo."),
            (FakeMatDo.Error(429, "rate_limited", "raw words"), "MatDo bekommt gerade zu viele Anfragen."),
            (Results.Text("raw words", statusCode: 503), "MatDo hat gerade ein Problem."),
            (Results.Text("<html>raw words</html>", "text/html"), "Unter der Adresse antwortet kein MatDo."),
            (Results.Text("""{"name":"raw words"}""", "application/json"), "Unter der Adresse antwortet kein MatDo."),
            (FakeMatDo.Error(403, "forbidden", "raw words"), "MatDo hat die Anfrage abgelehnt."),
        })
        {
            matDo.Answer = _ => answer;
            await client.PressAsync("Check");
            var html = await client.AssertPageAsync(TaskKit.Page);
            Assert.Contains(words, html, StringComparison.Ordinal);
            Assert.DoesNotContain("raw words", html, StringComparison.Ordinal);
        }

        matDo.Answer = null;
        await client.PressAsync("Check");
        Assert.Contains("Die Verbindung mit MatDo funktioniert.", await client.AssertPageAsync(TaskKit.Page), StringComparison.Ordinal);
        Assert.Null((await office.StatusAsync()).Problem);
    }

    [DatabaseFact]
    public async Task A_project_of_the_name_is_not_taken_without_asking()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var mine = matDo.AddProject("matbiz");
        var team = matDo.AddProject("Büro", "Klang");
        matDo.AddProject("Altes").IsArchived = true;
        var office = await app.OfficeAsync();
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key()));
        await office.ConnectAsync(matDo);
        var status = await office.StatusAsync();
        Assert.Equal((true, null, "Ein Projekt „MatBiz“ gibt es in MatDo schon. Wähle, wohin die Aufgaben sollen."), (status.NeedsProject, status.Project, status.Problem));

        // nothing goes out before somebody chose
        await office.WorkAsync();
        Assert.Empty(matDo.Tasks);
        using var client = app.ClientAs(office.Admin);
        var html = await client.AssertPageAsync(TaskKit.Page);
        Assert.Contains($"value=\"{mine.Id}\"", Assert.Single(Regex.Matches(html, "<input[^>]*name=\"ProjectId\"[^>]*>")).Value, StringComparison.Ordinal);
        Assert.Contains("Büro (Team Klang)", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Altes", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">Eingang<", html, StringComparison.Ordinal);

        // a new one needs a name nobody has, one that is not there cannot be chosen
        Assert.Contains("Bitte gib dem neuen Projekt einen Namen.", await client.PressAsync("Project", new() { ["ProjectId"] = "new" }), StringComparison.Ordinal);
        Assert.Contains("gibt es in MatDo schon. Wähle einen anderen Namen.", await client.PressAsync("Project", new() { ["ProjectId"] = "new", ["ProjectName"] = "MATBIZ" }), StringComparison.Ordinal);
        Assert.Contains("Dieses Projekt gibt es in MatDo nicht mehr.", await client.PressAsync("Project", new() { ["ProjectId"] = "4711" }), StringComparison.Ordinal);
        await client.PressAsync("Project", new() { ["ProjectId"] = team.Id });
        await office.WorkAsync();
        Assert.Equal(team.Id, Assert.Single(matDo.Tasks).ProjectId);
        Assert.Contains("Büro (Team Klang)", await client.AssertPageAsync(TaskKit.Page), StringComparison.Ordinal);

        // another one later: the open task moves, it is not made again
        await client.PressAsync("Project", new() { ["ProjectId"] = "new", ["ProjectName"] = "ERP" });
        await office.WorkAsync();
        Assert.Equal(matDo.Projects.Single(p => p.Name == "ERP").Id, Assert.Single(matDo.Tasks).ProjectId);
        Assert.Equal(["projectId"], matDo.Bodies("PATCH tasks").Single().AsObject().Select(f => f.Key));
    }

    [DatabaseFact]
    public async Task Every_company_has_its_own_connection_and_a_right_is_enough()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var other = await app.OfficeAsync("Aufgaben");
        Assert.Equal(TaskBoardState.NotConnected, (await other.StatusAsync()).State);

        // the same person connects both with the same account: two devices, and the first key goes on working
        await other.ConnectAsync(matDo);
        Assert.Equal(2, matDo.Keys.Count);
        Assert.All(new[] { office, other }, o => Assert.Single(matDo.Devices, d => d.EndsWith(" · " + o.Company.AppId.ToString("N")[^4..], StringComparison.Ordinal)));
        Assert.Null(await office.TasksAsync(t => t.CheckAsync()));
        Assert.True((await other.StatusAsync()).NeedsProject);

        // whoever may manage the connections of the company, and nobody else
        var manager = TestActors.Person(office.Company.Id, KernelRights.ConnectionsManage);
        using (var client = app.ClientAs(manager))
        {
            await client.AssertPageAsync(TaskKit.Page);
        }

        using (var client = app.ClientAs(TestActors.Person(office.Company.Id, KernelRights.SettingsManage)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(new Uri(TaskKit.Page, UriKind.Relative))).StatusCode);
        }

        var nobody = TestActors.Person(office.Company.Id);
        foreach (var call in new Func<TaskBoardService, Task>[]
        {
            t => t.StatusAsync(), t => t.StartConnectAsync(matDo.Address), t => t.PollAsync(), t => t.CheckAsync(), t => t.DisconnectAsync(), t => t.ProjectsAsync(), t => t.SetProjectAsync("1"),
            t => t.CreateProjectAsync("X"), t => t.SetPushAsync(false), t => t.PushOpenAsync(), t => t.RunDueAsync(),
        })
        {
            Assert.Equal("forbidden", await TaskKit.CodeAsync(() => app.AsAsync(nobody, sp => call(sp.GetRequiredService<TaskBoardService>()))));
        }

        // MatBiz itself connects nobody: nobody's points would go out
        Assert.Equal("forbidden", await TaskKit.CodeAsync(() => app.AsAsync(TestActors.System(office.Company.Id), sp => sp.GetRequiredService<TaskBoardService>().StartConnectAsync(matDo.Address))));

        // the card is the one of the company, and its forms are checked against it
        var card = await CardAsync(office.Admin);
        Assert.Equal(("Connected", "Anna 7", "Projekt MatBiz", "0 offene Aufgaben"), (card.State.ToString(), card.Facts[0].Text, card.Facts[1].Text, card.Facts[2].Text));
        Assert.Equal("NotConnected", (await CardAsync(TestActors.Administrator())).State.ToString());
        Assert.Contains(TaskKit.Page, FormCompanyGuard.WithCompany);
    }

    [DatabaseFact]
    public async Task When_the_one_who_connected_leaves_nothing_goes_out_and_nothing_is_ticked_off()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync();
        var person = await app.CreatePersonAsync(office.Company.Id, "manager");
        var manager = await Notifications.NotificationKit.ActorAsync(app, person, office.Company);
        var theirs = office with { Admin = manager };
        await theirs.ConnectAsync(matDo);
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key()));
        await office.WorkAsync();
        Assert.Single(matDo.Live);

        await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<Kernel.Companies.CompanyMemberService>().SetCompaniesAsync(person.PersonId, []));
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key()));
        app.Clock.Advance(TaskSync.PlanEvery + TimeSpan.FromMinutes(1));
        Assert.Equal(0, await office.WorkAsync());
        Assert.False(Assert.Single(matDo.Tasks).IsCompleted);
        var status = await office.StatusAsync();
        Assert.Equal((TaskBoardState.Reconnect, "Wer MatDo verbunden hat, arbeitet nicht mehr in dieser Firma. Verbinde neu."), (status.State, status.Problem));

        // somebody else connects the same account: the tasks go on, none is made twice
        await office.ConnectAsync(matDo);
        await office.WorkAsync();
        Assert.Equal(2, matDo.Tasks.Count);
    }

    private Task<Contracts.Connections.ConnectionCardDto> CardAsync(Kernel.Hosting.BizActor actor) =>
        app.AsAsync(actor, sp => sp.GetServices<IConnectionCard>().Single(c => c.Id == TaskBoardService.ConnectionId).DescribeAsync());

    private Task<StoredLevel> LevelAsync(TaskOffice office) =>
        app.AsAsync(office.Admin, sp => sp.GetRequiredService<SettingsStore>().LevelAsync(office.Company.Id, "kernel", CancellationToken.None));

    private static async Task<(TaskBoardState State, string? Account)> StateAsync(TaskOffice office) => await office.StatusAsync() is var s ? (s.State, s.Account) : default;
}
