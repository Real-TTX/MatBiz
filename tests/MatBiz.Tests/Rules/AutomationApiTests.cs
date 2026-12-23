using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Automation;
using MatBiz.Automation.Business;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Data;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Filing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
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
        var reader = app.ClientAs(TestActors.Person(company.Id, AutomationModule.Read, MatBiz.Sample.SampleModule.NotesRead));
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
        Assert.Contains(triggers.EnumerateArray(), t => t.GetProperty("type").GetString() == "kernel.import.completed");
        Assert.DoesNotContain(triggers.EnumerateArray(), t => t.GetProperty("type").GetString()!.StartsWith("kernel.todo.", StringComparison.Ordinal));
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

    [DatabaseFact]
    public async Task A_rule_needs_the_rights_of_its_event_and_its_actions()
    {
        // E-14-security-3: the rule runs as the system later, so whoever saves or switches it on must be allowed what it does
        var company = await app.CompanyAsync("Regeln Rechte Aktionen");
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Staff, withRequirements: true));
        var manager = app.ClientAs(TestActors.Person(company.Id, AutomationModule.Read, AutomationModule.Manage, MatBiz.Sample.SampleModule.NotesRead));
        using (var staff = await manager.PostAsJsonAsync(new Uri(Api + "/rules", UriKind.Relative), Rule("Personal", MatBiz.Staff.StaffModule.EmployeeCreatedEvent)))
        {
            Assert.Equal((HttpStatusCode.Forbidden, "EventType"), (staff.StatusCode, (await DocumentsKit.ProblemAsync(staff)).GetProperty("field").GetString()));
        }

        var hook = new { name = "Nach draussen", eventType = AutomationFactory.NoteSaved, actions = new[] { new { id = "webhook", parameters = new { url = "https://out.test/x" } } } };
        using (var denied = await manager.PostAsJsonAsync(new Uri(Api + "/rules", UriKind.Relative), hook))
        {
            Assert.Equal((HttpStatusCode.Forbidden, "Actions[0].Id"), (denied.StatusCode, (await DocumentsKit.ProblemAsync(denied)).GetProperty("field").GetString()));
        }

        var webhooks = app.ClientAs(TestActors.Person(company.Id, AutomationModule.Read, AutomationModule.Manage, MatBiz.Sample.SampleModule.NotesRead, KernelRights.WebhooksManage));
        Guid id;
        using (var allowed = await webhooks.PostAsJsonAsync(new Uri(Api + "/rules", UriKind.Relative), hook with { }))
        {
            Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
            id = (await allowed.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json)).GetProperty("rule").GetProperty("id").GetGuid();
        }

        // switched off and on again: only by somebody who may send outside
        Assert.Equal(HttpStatusCode.OK, (await webhooks.PostAsync(new Uri($"{Api}/rules/{id}/deactivate", UriKind.Relative), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync(new Uri($"{Api}/rules/{id}/activate", UriKind.Relative), null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await webhooks.PostAsync(new Uri($"{Api}/rules/{id}/activate", UriKind.Relative), null)).StatusCode);

        // the form leaves out what the person may not use
        var actions = await manager.GetJsonAsync<JsonElement>(Api + "/actions");
        Assert.False(actions.EnumerateArray().Single(a => a.GetProperty("id").GetString() == "webhook").GetProperty("available").GetBoolean());
        Assert.DoesNotContain((await manager.GetJsonAsync<JsonElement>(Api + "/triggers")).EnumerateArray(), t => t.GetProperty("module").GetString() == ModuleIds.Staff);
    }

    [DatabaseFact]
    public async Task A_dry_run_shows_no_event_the_reader_may_not_read()
    {
        // E-14-engine-7, E-14-security-4: the protocol, the recent events and the dry run against a real event need the right of its record
        var company = await app.CompanyAsync("Regeln Lesen");
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Staff, withRequirements: true));
        await app.RuleAsync(company, new RuleInput { Name = "Abwesend", EventType = MatBiz.Staff.StaffModule.AbsenceDecidedEvent, Actions = [AutomationFactory.Todo("Vertretung")] });
        var envelope = app.Envelope(company, MatBiz.Staff.StaffModule.AbsenceDecidedEvent, ModuleIds.Staff,
            new MatBiz.Contracts.Staff.AbsenceEvent(Guid.CreateVersion7(), Guid.CreateVersion7(), "Lena Brandt", null, new DateOnly(2026, 7, 6), new DateOnly(2026, 7, 10), 5m, MatBiz.Domain.Staff.AbsenceStatus.Approved));
        await app.HandleAsync(company, envelope);
        var dry = new { name = "Probe", eventType = MatBiz.Staff.StaffModule.AbsenceDecidedEvent, actions = new[] { new { id = "todo", parameters = new { title = "x" } } } };

        var reader = app.ClientAs(TestActors.Person(company.Id, AutomationModule.Read));
        Assert.Empty(await app.AsAsync(TestActors.Person(company.Id, AutomationModule.Read), sp => sp.GetRequiredService<RuleService>().RecentEventsAsync(MatBiz.Staff.StaffModule.AbsenceDecidedEvent)));
        using (var denied = await reader.PostAsJsonAsync(new Uri($"{Api}/rules/dry-run?eventId={envelope.Id}", UriKind.Relative), dry))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.DoesNotContain("Lena", await denied.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Equal(0, (await reader.GetJsonAsync<JsonElement>(Api + "/runs")).GetProperty("total").GetInt32());

        var staffReader = app.ClientAs(TestActors.Person(company.Id, AutomationModule.Read, MatBiz.Staff.StaffModule.Read));
        using (var allowed = await staffReader.PostAsJsonAsync(new Uri($"{Api}/rules/dry-run?eventId={envelope.Id}", UriKind.Relative), dry))
        {
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
            Assert.Contains("Lena Brandt", await allowed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Equal(1, (await staffReader.GetJsonAsync<JsonElement>(Api + "/runs")).GetProperty("total").GetInt32());
    }

    [DatabaseFact]
    public async Task Tasks_are_no_triggers()
    {
        // E-14-security-4: the events of tasks carry titles only the people of each task may see: no rule waits for them, also not one stored
        // from before, and none of their events shows in the recent events, the dry run or the protocol
        var company = await app.CompanyAsync("Regeln Aufgaben");
        var admin = app.ClientAs(TestActors.Admin(company.Id));
        Assert.DoesNotContain((await admin.GetJsonAsync<JsonElement>(Api + "/triggers")).EnumerateArray(), t => t.GetProperty("type").GetString()!.StartsWith("kernel.todo.", StringComparison.Ordinal));
        var body = new { name = "Aufgaben nach draussen", eventType = "kernel.todo.created", actions = new[] { new { id = "todo", parameters = new { title = "{title}" } } } };
        foreach (var path in new[] { "/rules", "/rules/dry-run" })
        {
            using var refused = await admin.PostAsJsonAsync(new Uri(Api + path, UriKind.Relative), body);
            var problem = await DocumentsKit.ProblemAsync(refused);
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "invalid_trigger", "EventType"), (refused.StatusCode, problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }

        // a rule and a run from before: the rule cannot be switched on, runs for no task, and nothing of the task shows
        var envelope = app.Envelope(company, "kernel.todo.created", "kernel", new { id = Guid.CreateVersion7(), title = "Abwesenheit von Lena Brandt entscheiden" });
        var (rule, run) = await app.StoreDirectlyAsync(company, "kernel.todo.created", envelope);
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<MatBiz.Kernel.Todos.ITodos>().CreateAsync(new MatBiz.Contracts.Todos.TodoInput("Lena Brandt anrufen")));
        await app.DeliverAsync();
        Assert.Equal([run.AppId], (await app.RunsAsync(company, rule.AppId)).Select(r => r.AppId));
        await app.HandleAsync(company, app.Envelope(company, "kernel.todo.created", "kernel", new { id = Guid.CreateVersion7(), title = "Lena Brandt" }));
        Assert.Single(await app.RunsAsync(company, rule.AppId));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsync(new Uri($"{Api}/rules/{rule.AppId}/activate", UriKind.Relative), null)).StatusCode);
        Assert.Empty(await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().RecentEventsAsync("kernel.todo.created")));
        Assert.Equal(0, (await admin.GetJsonAsync<JsonElement>(Api + "/runs")).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(new Uri($"{Api}/runs/{run.AppId}", UriKind.Relative))).StatusCode);
        using (var retry = await admin.PostAsync(new Uri($"{Api}/runs/{run.AppId}/retry", UriKind.Relative), null))
        {
            Assert.Equal(HttpStatusCode.NotFound, retry.StatusCode);
        }

        using (var dry = await admin.PostAsJsonAsync(new Uri($"{Api}/rules/dry-run?eventId={envelope.Id}", UriKind.Relative), body))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, dry.StatusCode);
            Assert.DoesNotContain("Lena", await dry.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task The_secret_never_lands_in_the_store_of_repeats()
    {
        // E-14-security-6: the answer with a new secret is kept for a repeat without it
        var company = await app.CompanyAsync("Regeln Wiederholung API");
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var key = Guid.NewGuid().ToString("N");
        var body = new { name = "Geheim", eventType = AutomationFactory.NoteSaved, actions = new[] { new { id = "webhook", parameters = new { url = "https://out.test/s" } } } };
        string secret;
        using (var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Api + "/rules", UriKind.Relative)) { Content = JsonContent.Create(body) })
        {
            request.Headers.Add("Idempotency-Key", key);
            using var first = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
            secret = (await first.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json)).GetProperty("secrets")[0].GetProperty("secret").GetString()!;
        }

        var stored = await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<KernelDbContext>().Set<IdempotencyKey>().AsNoTracking().Select(k => k.Response).ToListAsync());
        Assert.DoesNotContain(stored, r => r != null && r.Contains(secret, StringComparison.Ordinal));

        using (var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Api + "/rules", UriKind.Relative)) { Content = JsonContent.Create(body) })
        {
            request.Headers.Add("Idempotency-Key", key);
            using var again = await client.SendAsync(request);
            Assert.Equal("true", again.Headers.GetValues("Idempotent-Replayed").Single());
            var replay = await again.Content.ReadAsStringAsync();
            Assert.DoesNotContain(secret, replay, StringComparison.Ordinal);
            Assert.Contains("Geheim", replay, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task Entries_that_are_empty_or_too_many_answer_at_their_field()
    {
        // E-14-security-9, E-14-security-10, E-14-engine-5
        var company = await app.CompanyAsync("Regeln Eingaben");
        var client = app.ClientAs(TestActors.Admin(company.Id));
        using (var dry = await client.PostAsJsonAsync(new Uri(Api + "/rules/dry-run", UriKind.Relative), new { eventType = AutomationFactory.NoteSaved, actions = new[] { new { id = "todo" } } }))
        {
            Assert.Equal(HttpStatusCode.OK, dry.StatusCode);
        }

        using (var nulls = await client.PostAsJsonAsync(new Uri(Api + "/rules", UriKind.Relative), new { name = "Leer", eventType = AutomationFactory.NoteSaved, conditions = new object?[] { null }, actions = new[] { new { id = "todo", parameters = new { title = "x" } } } }))
        {
            var problem = await DocumentsKit.ProblemAsync(nulls);
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "invalid", "Conditions[0]"), (nulls.StatusCode, problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }

        using (var many = await client.PostAsJsonAsync(new Uri(Api + "/rules/dry-run", UriKind.Relative), new { eventType = AutomationFactory.NoteSaved, actions = Enumerable.Range(0, 6).Select(_ => new { id = "todo", parameters = new { title = "x" } }).ToArray() }))
        {
            var problem = await DocumentsKit.ProblemAsync(many);
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "too_many"), (many.StatusCode, problem.GetProperty("code").GetString()));
        }

        // a number field compares with numbers only, written as the company writes them
        var rows = new { name = "Viele Zeilen", eventType = "kernel.import.completed", conditions = new[] { new { field = "rows", @operator = "GreaterThan", value = "viel" } }, actions = new[] { new { id = "todo", parameters = new { title = "x" } } } };
        using (var notNumber = await client.PostAsJsonAsync(new Uri(Api + "/rules", UriKind.Relative), rows))
        {
            var problem = await DocumentsKit.ProblemAsync(notNumber);
            Assert.Equal(("invalid", "Conditions[0].Value"), (problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }

        using (var thousand = await client.PostAsJsonAsync(new Uri(Api + "/rules", UriKind.Relative), rows with { conditions = new[] { new { field = "rows", @operator = "GreaterThan", value = "1.000" } } }))
        {
            Assert.Equal(HttpStatusCode.Created, thousand.StatusCode);
        }

        // the id of a rule somebody deleted is gone, not new
        Guid id;
        using (var created = await client.PostAsJsonAsync(new Uri(Api + "/rules", UriKind.Relative), Rule("Bald weg")))
        {
            id = (await created.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json)).GetProperty("rule").GetProperty("id").GetGuid();
        }

        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().DeleteAsync(id));
        using (var again = await client.PostAsJsonAsync(new Uri(Api + "/rules", UriKind.Relative), new { id, name = "Wieder", eventType = AutomationFactory.NoteSaved, actions = new[] { new { id = "todo", parameters = new { title = "x" } } } }))
        {
            Assert.Equal((HttpStatusCode.NotFound, "not_found"), (again.StatusCode, (await DocumentsKit.ProblemAsync(again)).GetProperty("code").GetString()));
        }
    }
}
