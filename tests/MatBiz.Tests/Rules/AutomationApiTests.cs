using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Automation;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Filing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Rules;

/// <summary>Every endpoint of <c>/api/apps/v1/automation</c> by the rules of every module (K-16): rights, revisions, the module switched off.</summary>
[Collection(AutomationCollection.Name)]
public sealed class AutomationApiTests(AutomationFactory app)
{
    private const string Api = "/api/apps/v1/automation";

    private static object Rule(string name, string eventType = AutomationFactory.NoteSaved, long? revision = null) => new
    {
        name,
        eventType,
        isActive = true,
        conditions = new[] { new { field = "title", @operator = "Contains", value = "Werft" } },
        actions = new[] { new { id = "todo", parameters = new Dictionary<string, string> { ["title"] = "Anruf zu {title}" } } },
        revision,
    };

    [DatabaseFact]
    public async Task Rules_are_created_changed_switched_and_deleted_with_their_revision()
    {
        var company = await app.CompanyAsync("Regeln API");
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var id = Guid.CreateVersion7();

        JsonElement created;
        using (var post = await client.PostAsJsonAsync(new Uri(Api + "/rules", UriKind.Relative), new { id, name = "Werften", eventType = AutomationFactory.NoteSaved, actions = new[] { new { id = "todo", parameters = new { title = "Anruf" } } } }))
        {
            Assert.Equal(HttpStatusCode.Created, post.StatusCode);
            created = (await post.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json)).GetProperty("rule");
            Assert.Equal(id, created.GetProperty("id").GetGuid());
        }

        // the same id again answers the rule
        using (var again = await client.PostAsJsonAsync(new Uri(Api + "/rules", UriKind.Relative), new { id, name = "Anders", eventType = AutomationFactory.NoteSaved, actions = new[] { new { id = "todo", parameters = new { title = "Anruf" } } } }))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            Assert.Equal("Werften", (await again.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json)).GetProperty("rule").GetProperty("name").GetString());
        }

        var old = created.GetProperty("revision").GetInt64();
        using (var put = await client.SendJsonAsync(HttpMethod.Put, $"{Api}/rules/{id}", Rule("Werften (neu)", revision: old)))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            var rule = (await put.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json)).GetProperty("rule");
            Assert.Equal("Contains", rule.GetProperty("conditions")[0].GetProperty("operator").GetString());
        }

        // an old revision: 409 with the rule as it is now, nothing saved
        using (var stale = await client.SendJsonAsync(HttpMethod.Put, $"{Api}/rules/{id}", Rule("Veraltet", revision: old)))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            var problem = await DocumentsKit.ProblemAsync(stale);
            Assert.Equal("conflict", problem.GetProperty("code").GetString());
            Assert.Equal("Werften (neu)", problem.GetProperty("current").GetProperty("name").GetString());
        }

        using (var staleDelete = await client.SendJsonAsync(HttpMethod.Delete, $"{Api}/rules/{id}", new { revision = old }))
        {
            Assert.Equal(HttpStatusCode.Conflict, staleDelete.StatusCode);
        }

        // rules at their field
        using (var noAction = await client.PostAsJsonAsync(new Uri(Api + "/rules", UriKind.Relative), new { name = "Leer", eventType = AutomationFactory.NoteSaved }))
        {
            var problem = await DocumentsKit.ProblemAsync(noAction);
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "required", "Actions"), (noAction.StatusCode, problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }

        using (var badUrl = await client.PostAsJsonAsync(new Uri(Api + "/rules", UriKind.Relative), new { name = "Haken", eventType = AutomationFactory.NoteSaved, actions = new[] { new { id = "webhook", parameters = new { url = "ftp://x" } } } }))
        {
            var problem = await DocumentsKit.ProblemAsync(badUrl);
            Assert.Equal(("invalid", "Actions[0].url"), (problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }

        var off = await client.PostAsync(new Uri($"{Api}/rules/{id}/deactivate", UriKind.Relative), null);
        Assert.False((await off.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json)).GetProperty("isActive").GetBoolean());
        var on = await client.PostAsync(new Uri($"{Api}/rules/{id}/activate", UriKind.Relative), null);
        var current = await on.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json);
        Assert.True(current.GetProperty("isActive").GetBoolean());

        using (var delete = await client.SendJsonAsync(HttpMethod.Delete, $"{Api}/rules/{id}", new { revision = current.GetProperty("revision").GetInt64() }))
        {
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri($"{Api}/rules/{id}", UriKind.Relative))).StatusCode);
    }

    [DatabaseFact]
    public async Task Reading_is_not_managing()
    {
        var company = await app.CompanyAsync("Regeln Rechte");
        var reader = app.ClientAs(TestActors.Person(company.Id, AutomationModule.Read));
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(new Uri(Api + "/rules", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(new Uri(Api + "/runs", UriKind.Relative))).StatusCode);
        using (var dry = await reader.PostAsJsonAsync(new Uri(Api + "/rules/dry-run", UriKind.Relative), Rule("Probe")))
        {
            Assert.Equal(HttpStatusCode.OK, dry.StatusCode);
        }

        using (var post = await reader.PostAsJsonAsync(new Uri(Api + "/rules", UriKind.Relative), Rule("Verboten")))
        {
            Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        }

        var nobody = app.ClientAs(TestActors.Person(company.Id));
        Assert.Equal(HttpStatusCode.Forbidden, (await nobody.GetAsync(new Uri(Api + "/rules", UriKind.Relative))).StatusCode);
    }

    [DatabaseFact]
    public async Task The_module_off_answers_404_module_off_and_an_event_of_a_module_that_is_off_cannot_be_chosen()
    {
        var company = await app.CompanyAsync("Regeln Aus");
        var client = app.ClientAs(TestActors.Admin(company.Id));

        // the sample module off: its events are no triggers
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Sample));
        var triggers = await client.GetJsonAsync<JsonElement>(Api + "/triggers");
        Assert.DoesNotContain(triggers.EnumerateArray(), t => t.GetProperty("type").GetString()!.StartsWith("sample.", StringComparison.Ordinal));
        Assert.DoesNotContain(triggers.EnumerateArray(), t => t.GetProperty("type").GetString()!.StartsWith("automation.", StringComparison.Ordinal));
        Assert.Contains(triggers.EnumerateArray(), t => t.GetProperty("type").GetString() == "kernel.todo.created");
        using (var post = await client.PostAsJsonAsync(new Uri(Api + "/rules", UriKind.Relative), Rule("Notizen")))
        {
            var problem = await DocumentsKit.ProblemAsync(post);
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "invalid_trigger", "EventType"), (post.StatusCode, problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }

        var actions = await client.GetJsonAsync<JsonElement>(Api + "/actions");
        Assert.Equal(["todo", "mail", "webhook", "todo.close"], actions.EnumerateArray().Select(a => a.GetProperty("id").GetString()!));

        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Automation));
        using var gone = await client.GetAsync(new Uri(Api + "/rules", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Equal("module_off", (await DocumentsKit.ProblemAsync(gone)).GetProperty("code").GetString());
    }
}
