using System.Net;
using MatBiz.Contracts;
using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Connections;
using MatBiz.Host.Connections.Ai;
using MatBiz.Kernel.Ai;
using MatBiz.Kernel.Audit;
using MatBiz.Tests.Documents.Editing;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Assistant;

/// <summary>The connection with a language model (C-06): the card, the page <c>/Settings/Connections/MatAi</c> and the way there (<see cref="MatAiGateway"/>).</summary>
[Collection(AssistantCollection.Name)]
public sealed class AiConnectionTests(PurchasingFactory app)
{
    private const string Page = "/Settings/Connections/MatAi";

    private static readonly Dictionary<string, string> Nothing = [];

    [DatabaseFact]
    public async Task An_administrator_connects_checks_and_disconnects()
    {
        await app.DisconnectAsync();
        await using var ai = await FakeAi.StartAsync("ok");
        using var client = app.ClientAs(TestActors.Administrator());
        Assert.Contains("data-connection=\"matai\" data-state=\"NotConnected\"", await client.AssertPageAsync("/Settings/Connections"), StringComparison.Ordinal);

        // a wrong address stands at its field; the right one is asked once, with one tiny question
        Assert.Contains("Bitte gib eine Adresse mit https:// ein.", await SaveAsync(client, "file:///etc/passwd", FakeAi.Key), StringComparison.Ordinal);
        await SaveAsync(client, ai.Address, FakeAi.Key, "klein");
        Assert.Equal("klein", Assert.Single(ai.Asked).Model);
        var html = await client.AssertPageAsync(Page);
        Assert.Contains("MatAi antwortet.", html, StringComparison.Ordinal);
        Assert.Contains("Hinterlegt. Leer lassen, um ihn zu behalten.", html, StringComparison.Ordinal);
        var card = await client.AssertPageAsync("/Settings/Connections");
        Assert.Contains("data-connection=\"matai\" data-state=\"Connected\"", card, StringComparison.Ordinal);
        Assert.Contains("Modell klein bei 127.0.0.1", card, StringComparison.Ordinal);
        Assert.Single(ai.Asked);

        // an empty key keeps the stored one, but another server never gets it
        await SaveAsync(client, ai.Address, null);
        Assert.Equal(("Bearer " + FakeAi.Key, "default"), (ai.Asked.Last().Authorization, ai.Asked.Last().Model));
        await using var other = await FakeAi.StartAsync("ok");
        Assert.Contains("Bitte gib den Schl\u00fcssel f\u00fcr den neuen Server ein.", await SaveAsync(client, other.Address, null), StringComparison.Ordinal);
        Assert.Empty(other.Asked);

        // what goes wrong is said in words of ours
        foreach (var (status, text) in new[] { (401, "MatAi lehnt den Schl\u00fcssel ab."), (429, "MatAi hat gerade zu viele Anfragen."), (503, "MatAi hat gerade ein Problem."), (404, "Unter der Adresse antwortet kein MatAi.") })
        {
            ai.Answer = (_, _) => Results.Text("raw words of the other side", statusCode: status);
            using (await client.PostFormAsync(Page, Nothing, Page + "?handler=Check"))
            {
                html = await client.AssertPageAsync(Page);
                Assert.Contains(text, html, StringComparison.Ordinal);
                Assert.DoesNotContain("raw words", html, StringComparison.Ordinal);
            }
        }

        // the log of the installation says that it changed, never to what
        var audit = await app.AsAsync(TestActors.Administrator(), sp => sp.GetRequiredService<AuditTrail>().SearchAsync(new AuditQuery("ai.address")));
        Assert.All(audit.Items, e => Assert.DoesNotContain("127.0.0.1", e.Summary, StringComparison.Ordinal));
        Assert.NotEmpty(audit.Items);

        using (await client.PostFormAsync(Page, Nothing, Page + "?handler=Disconnect"))
        {
            Assert.Contains("MatAi ist getrennt.", await client.AssertPageAsync(Page), StringComparison.Ordinal);
        }

        Assert.False(await app.InScopeAsync(sp => sp.GetRequiredService<IAiGateway>().IsAvailableAsync()));

        // nobody but an administrator of the installation gets there
        var (company, _) = await app.AssistedAsync();
        using var person = app.ClientAs(TestActors.Person(company.Id, "assistant.manage", "kernel.settings.manage"));
        Assert.Equal(HttpStatusCode.Forbidden, (await person.GetAsync(new Uri(Page, UriKind.Relative))).StatusCode);
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(TestActors.Person(company.Id), sp => sp.GetRequiredService<AiConnectionService>().GetAsync()))).Code);
    }

    [DatabaseFact]
    public async Task The_way_there_has_limits()
    {
        await using var elsewhere = await FakeAi.StartAsync();
        await using var ai = await FakeAi.StartAsync("Hallo.");
        await app.ConnectAsync(ai.Address);

        // a redirect is not followed: the key stays with the server it is for
        ai.Answer = (_, _) => Results.Redirect(elsewhere.Address + "/chat/completions", preserveMethod: true);
        Assert.Equal(AiProblem.Unusable, await ProblemAsync());
        Assert.Empty(elsewhere.Asked);

        // an answer without end, one of something else, and one that never comes
        ai.Answer = (_, _) => Results.Text(new string(' ', MatAiGateway.MaxAnswerBytes + 1));
        Assert.Equal(AiProblem.Unusable, await ProblemAsync());
        ai.Answer = (_, _) => Results.Text("<html>hello</html>", "text/html");
        Assert.Equal(AiProblem.Unusable, await ProblemAsync());
        ai.Answer = (_, _) => Results.Json(new { choices = Array.Empty<int>() });
        Assert.Equal(AiProblem.Unusable, await ProblemAsync());
        using (var never = new ManualResetEventSlim())
        {
            ai.Answer = (http, _) =>
            {
                never.Wait(TimeSpan.FromSeconds(20), http.RequestAborted);
                return null;
            };
            Assert.Equal(AiProblem.Unreachable, await ProblemAsync(TimeSpan.FromMilliseconds(300)));
            never.Set();
        }

        // whoever leaves the page is no trouble of the service
        ai.Answer = null;
        using (var gone = new CancellationTokenSource())
        {
            await gone.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.InScopeAsync(sp => sp.GetRequiredService<IAiGateway>().CompleteAsync(Question(null), gone.Token)));
        }

        // a model that does not take a form of the answer is asked once more without it
        ai.Asked.Clear();
        ai.Answer = (http, question) => question.Json.TryGetProperty("response_format", out _) ? Results.StatusCode(400) : null;
        var answer = await app.InScopeAsync(sp => sp.GetRequiredService<IAiGateway>().CompleteAsync(Question(null) with { Json = true }));
        Assert.Equal(("Hallo.", "test-model-7", 120, 30, false), (answer.Text, answer.Model, answer.TokensIn, answer.TokensOut, answer.Truncated));
        Assert.Equal(2, ai.Asked.Count);
        Assert.True(ai.Asked.Last().Json.TryGetProperty("max_completion_tokens", out _));
    }

    [DatabaseFact]
    public async Task What_the_environment_sets_wins_and_cannot_be_changed_here()
    {
        await using var fixedApp = new BoundFactory();
        using var client = fixedApp.ClientAs(TestActors.Administrator());
        var html = await client.AssertPageAsync(Page);
        Assert.Contains("id=\"ai-fixed\"", html, StringComparison.Ordinal);
        Assert.Contains("ai.test", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"ai-form\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain(BoundFactory.Key, html, StringComparison.Ordinal);
        Assert.Equal(new AiService("ai.test", "haus", true), await fixedApp.InScopeAsync(sp => sp.GetRequiredService<IAiGateway>().ServiceAsync()));
        Assert.Equal("fixed", (await Assert.ThrowsAsync<BizException>(() => fixedApp.AsAsync(TestActors.Administrator(), sp =>
            sp.GetRequiredService<AiConnectionService>().SaveAsync(new AiConnectionInput("https://elsewhere.test/v1", "x", null))))).Code);
    }

    [DatabaseFact]
    public async Task An_address_of_the_environment_alone_decides_too()
    {
        await using var entered = await FakeAi.StartAsync();
        await using var ai = await FakeAi.StartAsync("ok");
        await app.ConnectAsync(entered.Address);
        var log = app.Listen();
        var environment = app.Services.GetRequiredService<IConfiguration>();
        using var client = app.ClientAs(TestActors.Administrator());
        try
        {
            // without a key the question goes there without one, and never to the server that was entered here before
            foreach (var (address, usable) in new[] { (ai.Address, true), ("ai.local:8080/v1", false) })
            {
                environment["MATAI_URL"] = address;
                var html = await client.AssertPageAsync(Page);
                Assert.Contains("id=\"ai-fixed\"", html, StringComparison.Ordinal);
                Assert.DoesNotContain("id=\"ai-form\"", html, StringComparison.Ordinal);
                Assert.Equal(!usable, html.Contains("MATAI_URL ist keine Adresse.", StringComparison.Ordinal));
                Assert.Equal(usable, await app.InScopeAsync(sp => sp.GetRequiredService<IAiGateway>().IsAvailableAsync()));
                Assert.Contains($"data-connection=\"matai\" data-state=\"{(usable ? "Connected" : "Problem")}\"", await client.AssertPageAsync("/Settings/Connections"), StringComparison.Ordinal);
                Assert.Equal("fixed", (await Assert.ThrowsAsync<BizException>(() => app.ConnectAsync("https://elsewhere.test/v1"))).Code);
                if (usable)
                {
                    await app.InScopeAsync(sp => sp.GetRequiredService<IAiGateway>().CompleteAsync(Question(null)));
                    Assert.Equal((string.Empty, "default"), (Assert.Single(ai.Asked).Authorization, ai.Asked.Single().Model));
                }
                else
                {
                    Assert.Equal(AiProblem.NotConnected, await ProblemAsync());
                    Assert.Single(log.Lines, l => l.Contains("MATAI_URL is no address", StringComparison.Ordinal));
                }
            }

            Assert.Empty(entered.Asked);
        }
        finally
        {
            environment["MATAI_URL"] = null;
        }
    }

    [DatabaseFact]
    public async Task After_a_change_by_somebody_else_the_page_shows_it_and_saves_the_second_time()
    {
        await using var ai = await FakeAi.StartAsync("ok");
        await app.ConnectAsync(ai.Address, model: "alt");
        using var client = app.ClientAs(TestActors.Administrator());
        var mine = EditorForms.FormAt(await client.GetStringAsync(new Uri(Page, UriKind.Relative)), "id=\"ai-form\"");
        await app.ConnectAsync(ai.Address, model: "neu");

        mine["AiModel"] = "meins";
        using var refused = await client.PostFormAsync(Page, mine);
        var html = WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync());
        Assert.Contains("Die Verbindung wurde inzwischen ge\u00e4ndert.", html, StringComparison.Ordinal);
        var again = EditorForms.FormAt(html, "id=\"ai-form\"");
        Assert.Equal((ai.Address, "neu"), (again["Server"], again["AiModel"]));

        again["AiModel"] = "meins";
        using var saved = await client.PostFormAsync(Page, again);
        Assert.Equal("meins", (await app.AsAsync(TestActors.Administrator(), sp => sp.GetRequiredService<AiConnectionService>().GetAsync())).Model);
    }

    private static AiRequest Question(TimeSpan? timeout) => new("Say hello.", [new AiMessage("Hello?")]) { Timeout = timeout ?? TimeSpan.FromSeconds(20) };

    private async Task<AiProblem> ProblemAsync(TimeSpan? timeout = null) =>
        (await Assert.ThrowsAsync<AiException>(() => app.InScopeAsync(sp => sp.GetRequiredService<IAiGateway>().CompleteAsync(Question(timeout))))).Problem;

    /// <summary>Saves the form as the page has it now; the page that comes (the redirect followed).</summary>
    private async Task<string> SaveAsync(HttpClient client, string address, string? key, string? model = null)
    {
        var revision = (await app.AsAsync(TestActors.Administrator(), sp => sp.GetRequiredService<AiConnectionService>().GetAsync())).Revision;
        using var response = await client.PostFormAsync(Page, new Dictionary<string, string>
        {
            ["Server"] = address, ["Key"] = key ?? string.Empty, ["AiModel"] = model ?? string.Empty, ["Revision"] = revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    /// <summary>An installation whose environment names the service, as the platform does.</summary>
    private sealed class BoundFactory : BizFactory
    {
        public const string Key = "sk-of-the-environment-0815";

        protected override IReadOnlyDictionary<string, string?> StartVariables { get; } = new Dictionary<string, string?>
        {
            ["MATAI_URL"] = "http://ai.test/v1", ["MATAI_KEY"] = Key, ["MATAI_MODEL"] = "haus",
        };
    }
}
