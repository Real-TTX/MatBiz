using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Crm;
using MatBiz.Modules.Tasks;
using MatBiz.Modules.Tasks.Data;
using MatBiz.Modules.Tasks.Services;
using MatBiz.Sdk.Data;
using MatBiz.Web.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>The task module against a real PostgreSQL: the life of a task, its checks, and workflow rules fed by the events of other modules.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class TasksTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [DatabaseFact]
    public async Task A_task_is_created_done_reopened_and_a_cancellation_needs_a_reason()
    {
        var tenant = await app.CreateTenantAsync("Aufgaben A");
        var key = await app.CreateKeyAsync(tenant, TasksModule.Permissions.Read, TasksModule.Permissions.Write);
        var client = app.ApiClient(key);

        var created = await client.PostAsJsonAsync("/api/v1/tasks/tasks", new { title = "Angebot nachfassen", dueDate = "2020-01-31", priority = "High" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var task = await created.Content.ReadFromJsonAsync<JsonElement>(Json);
        var id = task.GetProperty("id").GetInt64();
        Assert.True(task.GetProperty("isOverdue").GetBoolean());

        var overdue = await client.GetFromJsonAsync<JsonElement>("/api/v1/tasks/tasks?overdue=true", Json);
        Assert.Contains(overdue.GetProperty("items").EnumerateArray(), t => t.GetProperty("id").GetInt64() == id);

        var done = await (await client.PostAsync($"/api/v1/tasks/tasks/{id}/done", null)).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("Done", done.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, done.GetProperty("completedDate").ValueKind);
        Assert.False(done.GetProperty("isOverdue").GetBoolean());

        var reopened = await (await client.PostAsync($"/api/v1/tasks/tasks/{id}/reopen", null)).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(JsonValueKind.Null, reopened.GetProperty("completedDate").ValueKind);

        var cancel = await client.PutAsJsonAsync($"/api/v1/tasks/tasks/{id}", new { title = "Angebot nachfassen", status = "Cancelled" });
        Assert.Equal(HttpStatusCode.BadRequest, cancel.StatusCode);
        Assert.True((await cancel.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("errors").TryGetProperty("cancelReason", out _));

        var stranger = await client.PostAsJsonAsync("/api/v1/tasks/tasks", new { title = "Für jemand Fremdes", assigneeUserId = 987654321 });
        Assert.Equal(HttpStatusCode.BadRequest, stranger.StatusCode);

        var comment = await client.PostAsJsonAsync($"/api/v1/tasks/tasks/{id}/comments", new { text = "Kunde ruft Freitag zurück." });
        Assert.Equal(HttpStatusCode.Created, comment.StatusCode);
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>($"/api/v1/tasks/tasks/{id}/comments", Json)).GetArrayLength());

        await app.AsAdminInAsync(tenant, async sp =>
        {
            var events = await sp.GetRequiredService<TasksDbContext>().OutboxMessage.Select(m => m.Type).ToListAsync();
            Assert.Contains(TasksModule.Events.TaskCreated, events);
            Assert.Contains(TasksModule.Events.TaskCompleted, events);
            return 0;
        });
    }

    [DatabaseFact]
    public async Task A_rule_turns_an_event_of_another_module_into_one_task()
    {
        var tenant = await app.CreateTenantAsync("Aufgaben Workflow");
        var ruleId = await app.AsAdminInAsync(tenant, async sp =>
        {
            var result = await sp.GetRequiredService<TaskService>().SaveRuleAsync(null, new RuleInput
            {
                Name = "Begrüßungsanruf", EventType = CrmModule.Events.CustomerCreated, TitleTemplate = "Begrüßungsanruf bei {name} ({number})",
                Priority = TaskPriority.High, DueInDays = 3,
            });
            Assert.True(result.Succeeded, string.Join(", ", result.Errors.Values));
            return result.Value!.Id;
        });

        var key = await app.CreateKeyAsync(tenant, CrmModule.Permissions.Write, TasksModule.Permissions.Read);
        var customer = await (await app.ApiClient(key).PostAsJsonAsync("/api/v1/crm/customers", new { name = "Werft Kranich" })).Content.ReadFromJsonAsync<JsonElement>(Json);
        var customerId = customer.GetProperty("id").GetInt64();
        var dispatcher = app.Services.GetRequiredService<EventDispatcher>();
        await dispatcher.DispatchOnceAsync(CancellationToken.None);
        await dispatcher.DispatchOnceAsync(CancellationToken.None);

        var list = await app.ApiClient(key).GetFromJsonAsync<JsonElement>($"/api/v1/tasks/tasks?referenceType=crm.customer&referenceId={customerId}", Json);
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        var task = list.GetProperty("items")[0];
        Assert.Equal($"Begrüßungsanruf bei Werft Kranich ({customer.GetProperty("number").GetString()})", task.GetProperty("title").GetString());
        Assert.Equal("High", task.GetProperty("priority").GetString());
        Assert.Equal(ruleId, task.GetProperty("ruleId").GetInt64());
        Assert.Equal("Werft Kranich", task.GetProperty("referenceLabel").GetString());

        // The same event once more (a second delivery) makes no second task; neither does a deleted task come back.
        await app.AsAdminInAsync(tenant, async sp =>
        {
            var crm = sp.GetRequiredService<MatBiz.Modules.Crm.Data.CrmDbContext>();
            var message = (await crm.OutboxMessage.Where(m => m.Type == CrmModule.Events.CustomerCreated && m.TenantId == tenant).ToListAsync()).Single(m => m.Payload.Contains("Werft Kranich"));
            var envelope = new MatBiz.Sdk.Events.EventEnvelope(message.EventId, message.Type, message.Version, message.CreateDate, tenant, null, "crm", null,
                JsonDocument.Parse(message.Payload).RootElement.Clone());
            var runner = sp.GetRequiredService<WorkflowRunner>();
            await runner.HandleAsync(envelope, CancellationToken.None);
            var db = sp.GetRequiredService<TasksDbContext>();
            Assert.Equal(1, await db.TaskItem.CountAsync(t => t.RuleId == ruleId));

            await sp.GetRequiredService<TaskService>().DeleteAsync((await db.TaskItem.SingleAsync(t => t.RuleId == ruleId)).Id);
            await runner.HandleAsync(envelope, CancellationToken.None);
            Assert.Equal(0, await db.TaskItem.CountAsync(t => t.RuleId == ruleId));
            Assert.Equal(1, (await db.TaskRule.SingleAsync(r => r.Id == ruleId)).RunCount);
            return 0;
        });
    }

    [DatabaseFact]
    public async Task Reading_is_not_writing()
    {
        var tenant = await app.EnsureSetupAsync();
        var reader = await app.CreateKeyAsync(tenant, TasksModule.Permissions.Read);
        Assert.Equal(HttpStatusCode.OK, (await app.ApiClient(reader).GetAsync("/api/v1/tasks/tasks")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await app.ApiClient(reader).PostAsJsonAsync("/api/v1/tasks/tasks", new { title = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.ApiClient(reader).GetAsync("/api/v1/tasks/tasks?assignee=me")).StatusCode);
    }
}
