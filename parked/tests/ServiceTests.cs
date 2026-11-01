using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Service;
using MatBiz.Modules.Service.Data;
using MatBiz.Modules.Service.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>Service against a real PostgreSQL: maintenance due from the interval, one open maintenance per equipment, the ticket flow, positions only while open.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ServiceTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Statuses_follow_the_flow()
    {
        Assert.Contains(TicketStatus.Done, ServiceService.NextStatuses(TicketStatus.New));
        Assert.DoesNotContain(TicketStatus.Billed, ServiceService.NextStatuses(TicketStatus.InProgress));
        Assert.Empty(ServiceService.NextStatuses(TicketStatus.Billed));
        Assert.Empty(ServiceService.NextStatuses(TicketStatus.Cancelled));
        Assert.Equal(new DateOnly(2027, 2, 28), ServiceService.NextAfter(new DateOnly(2026, 8, 31), 6));
        Assert.Null(ServiceService.NextAfter(new DateOnly(2026, 8, 31), null));
    }

    [DatabaseFact]
    public async Task Maintenance_and_tickets_follow_the_rules()
    {
        var tenant = await app.CreateTenantAsync("Service A");
        var key = await app.CreateKeyAsync(tenant, ServiceModule.Permissions.Read, ServiceModule.Permissions.Write, ServiceModule.Permissions.Equipment);
        var client = app.ApiClient(key);
        var today = DateOnly.FromDateTime(DateTime.Today);

        // Six months after start-up the maintenance of the press is overdue; the new pump is due in a year.
        var press = await (await client.PostAsJsonAsync("/api/v1/service/equipment",
            new { name = "Hydraulikpresse", serialNumber = "HP-4711", customerName = "Werft Kranich", installedOn = today.AddMonths(-7), intervalMonths = 6 }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("A-00001", press.GetProperty("number").GetString());
        var pressId = press.GetProperty("id").GetInt64();
        await client.PostAsJsonAsync("/api/v1/service/equipment", new { name = "Kühlpumpe", installedOn = today, intervalMonths = 12 });
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/service/equipment", new { name = "Falsch", intervalMonths = 0 })).StatusCode);
        var due = await client.GetFromJsonAsync<JsonElement>("/api/v1/service/equipment?due=true", Json);
        Assert.Equal(pressId, Assert.Single(due.EnumerateArray()).GetProperty("id").GetInt64());

        // A maintenance belongs to equipment; the customer comes from it.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/service/tickets", new { title = "Wartung", kind = "Maintenance" })).StatusCode);
        var ticketId = await app.AsAdminInAsync(tenant, async sp =>
        {
            var service = sp.GetRequiredService<ServiceService>();
            var planned = await service.PlanMaintenanceAsync(pressId);
            Assert.True(planned.Succeeded);
            Assert.Equal("S-00001", planned.Value!.Number);
            Assert.Equal("Werft Kranich", planned.Value.CustomerName);
            Assert.False((await service.PlanMaintenanceAsync(pressId)).Succeeded); // one open maintenance per equipment
            return planned.Value.Id;
        });

        // Hours in quarters, material with a price; completing needs a note.
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/service/tickets/{ticketId}/items", new { kind = "Labor", description = "Wartung nach Plan", quantity = 2.5m, unitPrice = 80m })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/service/tickets/{ticketId}/items", new { kind = "Material", description = "Hydrauliköl 5 l", quantity = 2m, unitPrice = 24.90m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/service/tickets/{ticketId}/items", new { kind = "Labor", description = "Krumm", quantity = 0.1m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/service/tickets/{ticketId}/status", new { status = "Done" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/service/tickets/{ticketId}/status", new { status = "Billed" })).StatusCode);
        var done = await (await client.PostAsJsonAsync($"/api/v1/service/tickets/{ticketId}/status", new { status = "Done", resolution = "Öl gewechselt, Dichtungen geprüft." }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("Done", done.GetProperty("status").GetString());
        Assert.Equal(249.80m, done.GetProperty("amount").GetDecimal());
        Assert.Equal(2.5m, done.GetProperty("hours").GetDecimal());

        // Closed: nothing more on it, and the next maintenance moved on by the interval.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/service/tickets/{ticketId}/items", new { kind = "Material", description = "Nachtrag", quantity = 1m })).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/v1/service/equipment?due=true", Json)).EnumerateArray());
        await app.AsAdminInAsync(tenant, async sp =>
        {
            var db = sp.GetRequiredService<ServiceDbContext>();
            var equipment = await db.Equipment.SingleAsync(e => e.Id == pressId);
            Assert.Equal(today, equipment.LastMaintenance);
            Assert.Equal(today.AddMonths(6), equipment.NextMaintenance);
            var completed = await db.OutboxMessage.SingleAsync(m => m.Type == ServiceModule.Events.TicketCompleted && m.TenantId == tenant);
            Assert.Contains("Hydrauliköl", completed.Payload);
            return 0;
        });
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/service/tickets/{ticketId}/status", new { status = "Billed" })).StatusCode);
    }
}
