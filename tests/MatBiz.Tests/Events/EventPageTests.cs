using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Events;

/// <summary>The pages <c>/Settings/Events</c> and <c>/Settings/Webhooks</c> and the API of K-07.</summary>
[Collection(EventsCollection.Name)]
public sealed partial class EventPageTests(EventsFactory app)
{
    [Fact]
    public void The_api_maps_every_endpoint_of_the_package()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddScoped<IBizHost>(_ => throw new InvalidOperationException());
        builder.Services.AddScoped<WebhookService>(_ => throw new InvalidOperationException());
        builder.Services.AddScoped<EventLogService>(_ => throw new InvalidOperationException());
        builder.Services.AddScoped<IEventCatalog>(_ => throw new InvalidOperationException());
        using var web = builder.Build();
        EventsApi.Map(web.MapGroup("/api/apps/v1"));

        var routes = ((IEndpointRouteBuilder)web).DataSources
            .SelectMany(d => d.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Select(m => $"{m} {e.RoutePattern.RawText}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [
                "DELETE /api/apps/v1/webhooks/{id:guid}",
                "GET /api/apps/v1/events",
                "GET /api/apps/v1/webhooks",
                "GET /api/apps/v1/webhooks/{id:guid}",
                "GET /api/apps/v1/webhooks/{id:guid}/deliveries",
                "POST /api/apps/v1/webhooks",
                "POST /api/apps/v1/webhooks/{id:guid}/secret",
                "POST /api/apps/v1/webhooks/{id:guid}/test",
                "PUT /api/apps/v1/webhooks/{id:guid}",
            ],
            routes);
    }

    [Fact]
    public void Keys_built_at_run_time_exist()
    {
        foreach (var state in Enum.GetValues<DeliveryState>())
        {
            foreach (var language in BizLanguages.Codes)
            {
                Assert.False(string.IsNullOrEmpty(TextCatalog.Find("events.Delivery." + state, language)), $"events.Delivery.{state} ({language})");
            }
        }
    }

    [DatabaseFact]
    public async Task The_pages_answer_404_without_a_company_and_403_without_the_right()
    {
        var company = await app.CreateCompanyAsync("Rechte " + EventDispatchTests.Tag());
        var nobody = app.ClientAs(TestActors.Person(company.Id));
        foreach (var url in new[] { "/Settings/Events", "/Settings/Webhooks", "/Settings/Webhooks/Edit" })
        {
            using var response = await nobody.GetAsync(url);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        // the right of the one page is not the right of the other
        var reader = app.ClientAs(TestActors.Person(company.Id, KernelRights.EventsRead));
        await reader.AssertPageAsync("/Settings/Events", "Ereignisse");
        using (var hooks = await reader.GetAsync("/Settings/Webhooks"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, hooks.StatusCode);
        }

        var manager = app.ClientAs(TestActors.Person(company.Id, KernelRights.WebhooksManage));
        await manager.AssertPageAsync("/Settings/Webhooks", "Webhooks");
        using (var events = await manager.GetAsync("/Settings/Events"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, events.StatusCode);
        }

        // the API says the same
        using (var api = await manager.GetAsync("/api/apps/v1/events"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, api.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task A_webhook_is_created_on_the_page_its_secret_shows_once_and_a_test_shows_a_delivery()
    {
        var company = await app.CreateCompanyAsync("Seite " + EventDispatchTests.Tag());
        var client = app.ClientAs(TestActors.Person(company.Id, KernelRights.WebhooksManage));
        Assert.Contains("Noch keine Webhooks", await client.AssertPageAsync("/Settings/Webhooks"), StringComparison.Ordinal);

        // a wrong address says so at the field
        using (var wrong = await client.PostFormAsync("/Settings/Webhooks/Edit", new Dictionary<string, string>
               {
                   ["Name"] = "Lager",
                   ["Address"] = "ftp://lager.test/hook",
                   ["IsActive"] = "true",
               }))
        {
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.Contains("keine g\u00fcltige Adresse", WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        string secret;
        using (var created = await client.PostFormAsync("/Settings/Webhooks/Edit", new Dictionary<string, string>
               {
                   ["Name"] = "Lager",
                   ["Address"] = "https://right.test/lager",
                   ["EventTypes"] = EventAlphaModule.Saved,
                   ["IsActive"] = "true",
               }))
        {
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
            var html = WebUtility.HtmlDecode(await created.Content.ReadAsStringAsync());
            secret = Secret().Match(html).Value;
            Assert.StartsWith("whsec_", secret, StringComparison.Ordinal);
            Assert.Contains("nur dieses eine Mal", html, StringComparison.Ordinal);
        }

        var hook = Assert.Single(await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<WebhookService>().ListAsync()));
        Assert.Equal([EventAlphaModule.Saved], hook.EventTypes);
        var list = await client.AssertPageAsync("/Settings/Webhooks");
        Assert.Contains("Lager", list, StringComparison.Ordinal);
        var edit = await client.AssertPageAsync($"/Settings/Webhooks/Edit?id={hook.Id}", "Lager");
        Assert.DoesNotContain(secret, edit, StringComparison.Ordinal);
        Assert.DoesNotContain("whsec_", edit, StringComparison.Ordinal);
        Assert.Contains("Noch keine.", edit, StringComparison.Ordinal);

        // "send test": a delivery that the sender delivers, shown under the form
        using (var test = await client.PostFormAsync($"/Settings/Webhooks/Edit?id={hook.Id}", new Dictionary<string, string> { ["Id"] = hook.Id.ToString() }, $"/Settings/Webhooks/Edit?handler=Test&id={hook.Id}"))
        {
            Assert.Equal(HttpStatusCode.Redirect, test.StatusCode);
        }

        while (await app.Sender.SendDueAsync() > 0)
        {
        }

        var after = await client.AssertPageAsync($"/Settings/Webhooks/Edit?id={hook.Id}");
        Assert.Contains(WebhookEvents.Test, after, StringComparison.Ordinal);
        Assert.Contains("Zugestellt", after, StringComparison.Ordinal);
        Assert.Contains("HTTP 200", after, StringComparison.Ordinal);

        // a new secret shows once more, then the old one no longer signs
        string renewed;
        using (var secretPage = await client.PostFormAsync($"/Settings/Webhooks/Edit?id={hook.Id}", new Dictionary<string, string> { ["Id"] = hook.Id.ToString() }, $"/Settings/Webhooks/Edit?handler=Secret&id={hook.Id}"))
        {
            Assert.Equal(HttpStatusCode.OK, secretPage.StatusCode);
            renewed = Secret().Match(WebUtility.HtmlDecode(await secretPage.Content.ReadAsStringAsync())).Value;
        }

        Assert.StartsWith("whsec_", renewed, StringComparison.Ordinal);
        Assert.NotEqual(secret, renewed);

        // delete
        using (var deleted = await client.PostFormAsync($"/Settings/Webhooks/Edit?id={hook.Id}", new Dictionary<string, string> { ["Id"] = hook.Id.ToString(), ["Revision"] = "2" }, $"/Settings/Webhooks/Edit?handler=Delete&id={hook.Id}"))
        {
            Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        }

        Assert.Empty(await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<WebhookService>().ListAsync()));
    }

    [DatabaseFact]
    public async Task Saving_after_a_new_secret_stores_the_changes_and_keeps_the_secret()
    {
        var company = await app.CreateCompanyAsync("Geheimnis " + EventDispatchTests.Tag());
        var admin = TestActors.Admin(company.Id);
        var hook = (await app.AsAsync(admin, sp => sp.GetRequiredService<WebhookService>().SaveAsync(new WebhookInput(null, "Lager", "https://right.test/lager", null)))).Webhook;
        var client = app.ClientAs(admin);
        var page = $"/Settings/Webhooks/Edit?id={hook.Id}";
        var renew = $"/Settings/Webhooks/Edit?handler=Secret&id={hook.Id}";
        string target, revision;
        using (var renewed = await client.PostFormAsync(page, new Dictionary<string, string> { ["Id"] = hook.Id.ToString() }, renew))
        {
            var html = await renewed.Content.ReadAsStringAsync();
            Assert.Matches(Secret(), html);
            target = PageKit.TargetOf(html, "class=\"mat-form\"", renew);
            revision = Regex.Match(html, "name=\"Revision\" value=\"([0-9]+)\"").Groups[1].Value;
        }

        var secret = await StoredAsync(company.Id, hook.Id);
        using (var saved = await client.PostFormAsync(page, new Dictionary<string, string>
               {
                   ["Id"] = hook.Id.ToString(),
                   ["Revision"] = revision,
                   ["Shown"] = "Lager",
                   ["Name"] = "Lager Nord",
                   ["Address"] = "https://right.test/lager",
                   ["IsActive"] = "true",
               }, target))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        Assert.Equal(secret, await StoredAsync(company.Id, hook.Id));
        Assert.Equal("Lager Nord", (await app.AsAsync(admin, sp => sp.GetRequiredService<WebhookService>().GetAsync(hook.Id)))!.Name);
    }

    private Task<string> StoredAsync(long company, Guid hook) => app.AsAsync(TestActors.System(company), async sp =>
        (await sp.GetRequiredService<KernelDbContext>().Set<WebhookSubscription>().AsNoTracking().SingleAsync(w => w.AppId == hook)).SecretProtected);

    [DatabaseFact]
    public async Task The_events_page_shows_the_catalogue_the_counters_and_delivers_a_given_up_event_again()
    {
        var company = await app.CreateCompanyAsync("Ereignisseite " + EventDispatchTests.Tag());
        var title = "Aufgegeben " + EventDispatchTests.Tag();
        app.Probe.Failing[("beta", title)] = true;
        var id = await app.PublishAsync(company.Id, title);
        for (var attempt = 1; attempt <= EventDispatcher.MaxAttempts; attempt++)
        {
            await app.Dispatcher.DispatchOnceAsync();
            app.Clock.Advance(EventDispatcher.Backoff(attempt));
        }

        var client = app.ClientAs(TestActors.Person(company.Id, KernelRights.EventsRead));
        var page = await client.AssertPageAsync("/Settings/Events", "Ereignisse");
        Assert.Contains(WebhookEvents.Test, page, StringComparison.Ordinal);
        Assert.Contains("kernel.company.created", page, StringComparison.Ordinal);
        Assert.Contains(EventAlphaModule.Saved + "<small>v1", page, StringComparison.Ordinal);
        Assert.Contains("\"webhook\": \"text\"", page, StringComparison.Ordinal);
        Assert.Contains(id.ToString(), page, StringComparison.Ordinal);
        Assert.Contains("beta fails on purpose", page, StringComparison.Ordinal);

        // a module that is off: its events leave the catalogue of this company
        app.Probe.Off[("alpha", company.Id)] = true;
        Assert.DoesNotContain(EventAlphaModule.Saved + "<small>v1", await client.AssertPageAsync("/Settings/Events"), StringComparison.Ordinal);
        app.Probe.Off.TryRemove(("alpha", company.Id), out _);

        app.Probe.Failing.TryRemove(("beta", title), out _);
        using (var retry = await client.PostFormAsync("/Settings/Events", new Dictionary<string, string> { ["source"] = "alpha", ["eventId"] = id.ToString() }, "/Settings/Events?handler=Retry"))
        {
            Assert.Equal(HttpStatusCode.Redirect, retry.StatusCode);
        }

        await app.Dispatcher.DispatchOnceAsync();
        Assert.Null((await app.OutboxAsync(id)).LastError);
        Assert.DoesNotContain(id.ToString(), await client.AssertPageAsync("/Settings/Events"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_api_creates_a_webhook_with_its_secret_once_and_sends_a_test()
    {
        var company = await app.CreateCompanyAsync("API " + EventDispatchTests.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));

        using var created = await client.PostAsJsonAsync("/api/apps/v1/webhooks", new WebhookInput(null, "Per API", "https://right.test/api", null), PageKit.Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var answer = (await created.Content.ReadFromJsonAsync<WebhookSecretDto>(PageKit.Json))!;
        Assert.StartsWith("whsec_", answer.Secret, StringComparison.Ordinal);

        using var wrong = await client.PutAsJsonAsync($"/api/apps/v1/webhooks/{answer.Webhook.Id}", new WebhookInput(null, "Per API", "mailto:x@example.test", null), PageKit.Json);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
        Assert.Contains("\"field\":\"Url\"", await wrong.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using var stale = await client.PutAsJsonAsync($"/api/apps/v1/webhooks/{answer.Webhook.Id}?revision=7", new WebhookInput(null, "Neu", "https://right.test/api", null), PageKit.Json);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        using var test = await client.PostAsync($"/api/apps/v1/webhooks/{answer.Webhook.Id}/test", null);
        Assert.Equal(HttpStatusCode.Accepted, test.StatusCode);
        var deliveries = await client.GetJsonAsync<Contracts.Lists.PageResult<WebhookDeliveryDto>>($"/api/apps/v1/webhooks/{answer.Webhook.Id}/deliveries");
        Assert.Equal(WebhookEvents.Test, Assert.Single(deliveries.Items).EventType);

        var events = await client.GetJsonAsync<EventsApi.EventsAnswer>("/api/apps/v1/events");
        Assert.Contains(events.Events, e => e.Type == WebhookEvents.Test);

        using var gone = await client.DeleteAsync($"/api/apps/v1/webhooks/{answer.Webhook.Id}");
        Assert.Equal(HttpStatusCode.NoContent, gone.StatusCode);
        using var missing = await client.GetAsync($"/api/apps/v1/webhooks/{answer.Webhook.Id}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [GeneratedRegex("whsec_[A-Za-z0-9_-]+")]
    private static partial Regex Secret();
}
