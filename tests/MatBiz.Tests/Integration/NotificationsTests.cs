using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Crm;
using MatBiz.Modules.Notifications;
using MatBiz.Modules.Notifications.Data;
using MatBiz.Modules.Notifications.Services;
using MatBiz.Modules.Tasks;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Web.Platform;
using MatBiz.Web.Services;
using MatBiz.Web.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>The notification module against a real PostgreSQL: subscriptions, tasks given to somebody, no double message, no message to oneself.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class NotificationsTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>A user of the role "User" who works in <paramref name="tenant"/>.</summary>
    private Task<long> CreateUserAsync(long tenant, string name) => app.AsAdminInAsync(null, async sp =>
    {
        var user = await sp.GetRequiredService<UserService>().CreateAsync($"{Guid.NewGuid():N}@matbiz.test", name, PlatformRole.User, "Ein-Langes-Passwort-2026");
        await sp.GetRequiredService<TenantService>().SetTenantsAsync(user.Id, [tenant]);
        return user.Id;
    });

    /// <summary>Runs <paramref name="action"/> as the user (not as an administrator) in the tenant.</summary>
    private Task<T> AsUserAsync<T>(long userId, long tenant, Func<IServiceProvider, Task<T>> action) => app.WithScopeAsync(async sp =>
    {
        using var actor = sp.GetRequiredService<IPlatformContext>().RunAs(userId, tenant, "Test", isAdmin: false);
        return await action(sp);
    });

    [DatabaseFact]
    public async Task Subscribers_and_assignees_are_told_once_with_a_link_to_the_record()
    {
        var tenant = await app.CreateTenantAsync("Benachrichtigungen A");
        var berta = await CreateUserAsync(tenant, "Berta Beispiel");
        var subscribed = await AsUserAsync(berta, tenant, sp => sp.GetRequiredService<NotificationService>()
            .SetSubscriptionsAsync([CrmModule.Events.CustomerCreated, "gibt.es.nicht"]));
        Assert.Equal([CrmModule.Events.CustomerCreated], subscribed);

        var key = await app.CreateKeyAsync(tenant, CrmModule.Permissions.Write, TasksModule.Permissions.Write);
        var customer = await (await app.ApiClient(key).PostAsJsonAsync("/api/v1/crm/customers", new { name = "Reederei Möwe" })).Content.ReadFromJsonAsync<JsonElement>(Json);
        var task = await (await app.ApiClient(key).PostAsJsonAsync("/api/v1/tasks/tasks", new { title = "Vertrag prüfen", assigneeUserId = berta })).Content.ReadFromJsonAsync<JsonElement>(Json);
        var dispatcher = app.Services.GetRequiredService<EventDispatcher>();
        await dispatcher.DispatchOnceAsync(CancellationToken.None);

        // A change of the task later tells nobody again; a second round of the dispatcher neither.
        await app.ApiClient(key).PutAsJsonAsync($"/api/v1/tasks/tasks/{task.GetProperty("id").GetInt64()}", new { title = "Vertrag prüfen (eilig)", assigneeUserId = berta });
        await dispatcher.DispatchOnceAsync(CancellationToken.None);
        await dispatcher.DispatchOnceAsync(CancellationToken.None);

        var mine = await AsUserAsync(berta, tenant, sp => sp.GetRequiredService<NotificationService>().Mine().OrderBy(n => n.Id).ToListAsync());
        Assert.Equal(2, mine.Count);
        var aboutCustomer = Assert.Single(mine, n => n.Reason == "subscription");
        Assert.Equal($"/crm/Customers/Details?id={customer.GetProperty("id").GetInt64()}", aboutCustomer.Href);
        Assert.Equal("Kunde: Reederei Möwe", aboutCustomer.Body);
        var aboutTask = Assert.Single(mine, n => n.Reason == "assigned");
        Assert.Equal("Dir wurde eine Aufgabe zugewiesen", aboutTask.Title);
        Assert.StartsWith("/tasks/Details?id=", aboutTask.Href);

        var unread = await AsUserAsync(berta, tenant, async sp =>
        {
            var service = sp.GetRequiredService<NotificationService>();
            await service.ReadAsync(aboutCustomer.Id);
            return await service.UnreadCountAsync();
        });
        Assert.Equal(1, unread);
    }

    [DatabaseFact]
    public async Task Nobody_is_told_about_what_they_did_themselves_nor_about_another_persons_messages()
    {
        var tenant = await app.CreateTenantAsync("Benachrichtigungen B");
        var carl = await CreateUserAsync(tenant, "Carl Chef");
        var dora = await CreateUserAsync(tenant, "Dora Dienst");
        await AsUserAsync(carl, tenant, sp => sp.GetRequiredService<NotificationService>().SetSubscriptionsAsync([CrmModule.Events.CustomerCreated]));

        // Carl creates the customer himself: no message for him.
        await AsUserAsync(carl, tenant, async sp =>
        {
            var result = await sp.GetRequiredService<MatBiz.Modules.Crm.Services.CustomerService>().CreateAsync(new MatBiz.Modules.Crm.Services.CustomerInput { Name = "Selbst angelegt" });
            Assert.True(result.Succeeded);
            return 0;
        });
        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);
        Assert.Equal(0, await AsUserAsync(carl, tenant, sp => sp.GetRequiredService<NotificationService>().UnreadCountAsync()));

        // A message of somebody else can neither be seen nor read.
        var foreign = await app.AsAdminInAsync(tenant, async sp =>
        {
            var db = sp.GetRequiredService<NotificationsDbContext>();
            var n = new Notification { UserId = dora, Title = "Nur für Dora", Reason = "subscription", EventType = "x.y.z", EventId = Guid.NewGuid() };
            db.Notification.Add(n);
            await db.SaveChangesAsync();
            return n.Id;
        });
        Assert.Null(await AsUserAsync(carl, tenant, sp => sp.GetRequiredService<NotificationService>().ReadAsync(foreign)));
        Assert.Empty(await AsUserAsync(carl, tenant, sp => sp.GetRequiredService<NotificationService>().Mine().ToListAsync()));
    }

    [DatabaseFact]
    public async Task A_key_belongs_to_no_person()
    {
        var tenant = await app.EnsureSetupAsync();
        var key = await app.CreateKeyAsync(tenant, NotificationsModule.Permissions.Read);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.ApiClient(key).GetAsync("/api/v1/notifications/notifications")).StatusCode);
    }
}
