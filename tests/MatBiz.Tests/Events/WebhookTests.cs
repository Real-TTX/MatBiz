using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Rights;
using MatBiz.Domain.Events;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Tests.Modules;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MatBiz.Tests.Events;

/// <summary>The webhooks (K-07): only the own company, signed, retried with pauses and given up, the secret never shown twice nor stored in plain text.</summary>
[Collection(EventsCollection.Name)]
public sealed class WebhookTests(EventsFactory app)
{
    [DatabaseFact]
    public async Task An_event_reaches_the_webhooks_of_its_company_only()
    {
        var mine = await app.CreateCompanyAsync("Mit Webhook " + EventDispatchTests.Tag());
        var other = await app.CreateCompanyAsync("Ohne Webhook " + EventDispatchTests.Tag());
        var hook = await SaveAsync(mine.Id, new WebhookInput(null, "Test", "http://right.test/hook", [EventAlphaModule.Saved]));

        var forHook = await app.PublishAsync(mine.Id, "F\u00fcr den Webhook");
        var notForHook = await app.PublishAsync(other.Id, "Nicht f\u00fcr den Webhook");
        var otherType = await app.PublishAsync(mine.Id, "Anderer Typ", inBeta: true);
        await app.Dispatcher.DispatchOnceAsync();

        var deliveries = await app.AsAsync(TestActors.Admin(mine.Id), sp => sp.GetRequiredService<WebhookService>().DeliveriesAsync(hook.Webhook.Id));
        var delivery = Assert.Single(deliveries.Items);
        Assert.Equal(forHook, delivery.EventId);
        Assert.Equal(DeliveryState.Pending, delivery.State);
        Assert.DoesNotContain(deliveries.Items, d => d.EventId == notForHook || d.EventId == otherType);

        // the event once more (a retry): the webhook does not get it twice
        await app.AsAsync(TestActors.System(null), async sp =>
        {
            var db = sp.GetRequiredService<AlphaDbContext>();
            var row = await db.OutboxMessage.SingleAsync(m => m.EventId == forHook);
            row.ProcessedDate = null;
            await db.SaveChangesAsync();
        });
        await app.Dispatcher.DispatchOnceAsync();

        var payload = await app.AsAsync(TestActors.System(mine.Id), sp =>
            sp.GetRequiredService<KernelDbContext>().Set<WebhookDelivery>().Where(d => d.EventId == forHook).Select(d => d.Payload).ToListAsync());
        var envelope = JsonDocument.Parse(Assert.Single(payload)).RootElement;
        Assert.Equal(EventAlphaModule.Saved, envelope.GetProperty("type").GetString());
        Assert.Equal(1, envelope.GetProperty("version").GetInt32());
        Assert.Equal(mine.AppId, envelope.GetProperty("companyId").GetGuid());
        Assert.Equal("F\u00fcr den Webhook", envelope.GetProperty("data").GetProperty("title").GetString());
    }

    [DatabaseFact]
    public async Task A_wrong_receiver_gets_signed_headers_is_retried_with_pauses_and_failed_after_the_sixth_attempt()
    {
        var company = await app.CreateCompanyAsync("Falscher Empf\u00e4nger " + EventDispatchTests.Tag());
        var hook = await SaveAsync(company.Id, new WebhookInput(null, "Kaputt", "http://wrong.test/hook", null));
        var test = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<WebhookService>().SendTestAsync(hook.Webhook.Id));

        for (var attempt = 1; attempt <= WebhookSender.Pauses.Count + 1; attempt++)
        {
            await SendAllAsync();
            var delivery = await DeliveryAsync(company.Id, hook.Webhook.Id, test.EventId);
            Assert.Equal(attempt, delivery.Attempts);
            Assert.Equal(500, delivery.LastStatusCode);
            Assert.Equal("HTTP 500", delivery.LastError);
            if (attempt <= WebhookSender.Pauses.Count)
            {
                var pause = WebhookSender.Pauses[attempt - 1];
                Assert.Equal(DeliveryState.Pending, delivery.State);
                Assert.Equal(app.Clock.GetUtcNow() + pause, delivery.NextAttemptUtc);

                // not before the pause is over
                app.Clock.Advance(pause - TimeSpan.FromSeconds(1));
                await SendAllAsync();
                Assert.Equal(attempt, (await DeliveryAsync(company.Id, hook.Webhook.Id, test.EventId)).Attempts);
                app.Clock.Advance(TimeSpan.FromSeconds(1));
            }
            else
            {
                Assert.Equal(DeliveryState.Failed, delivery.State);
                Assert.Null(delivery.NextAttemptUtc);
            }
        }

        app.Clock.Advance(TimeSpan.FromDays(1));
        await SendAllAsync();
        var requests = app.Receiver.Of(test.EventId);
        Assert.Equal(WebhookSender.Pauses.Count + 1, requests.Count);

        // the headers, the signature over timestamp and body, the user agent
        var (url, headers, body) = requests[0];
        Assert.Equal("http://wrong.test/hook", url.ToString());
        Assert.Equal(WebhookEvents.Test, headers["X-MatBiz-Event"]);
        Assert.Equal(test.EventId.ToString(), headers["X-MatBiz-Delivery"]);
        Assert.True(long.TryParse(headers["X-MatBiz-Timestamp"], NumberStyles.None, CultureInfo.InvariantCulture, out _));
        Assert.True(WebhookSignature.Verify(hook.Secret!, headers["X-MatBiz-Timestamp"], body, headers["X-MatBiz-Signature"]));
        Assert.False(WebhookSignature.Verify(WebhookSignature.NewSecret(), headers["X-MatBiz-Timestamp"], body, headers["X-MatBiz-Signature"]));
        Assert.StartsWith("MatBiz-Webhooks/", headers["User-Agent"], StringComparison.Ordinal);
        var envelope = EventEnvelope.FromJson(body);
        Assert.Equal(company.AppId, envelope.CompanyId);
        Assert.Equal("Kaputt", envelope.DataAs<WebhookTestEvent>().Webhook);

        var hookNow = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<WebhookService>().GetAsync(hook.Webhook.Id));
        Assert.Equal(WebhookSender.Pauses.Count + 1, hookNow!.FailedInRow);
        Assert.Equal(500, hookNow.LastStatusCode);
        Assert.Equal(hook.Webhook.Revision, hookNow.Revision);
        var summary = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<EventLogService>().SummaryAsync());
        Assert.Equal(1, summary.FailedDeliveries);
    }

    [DatabaseFact]
    public async Task A_test_reaches_a_good_receiver_and_resets_the_failures()
    {
        var company = await app.CreateCompanyAsync("Guter Empf\u00e4nger " + EventDispatchTests.Tag());
        var hook = await SaveAsync(company.Id, new WebhookInput(null, "Gut", "https://right.test/hook", null));
        var test = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<WebhookService>().SendTestAsync(hook.Webhook.Id));
        await SendAllAsync();

        var delivery = await DeliveryAsync(company.Id, hook.Webhook.Id, test.EventId);
        Assert.Equal(DeliveryState.Delivered, delivery.State);
        Assert.Equal(200, delivery.LastStatusCode);
        Assert.NotNull(delivery.DeliveredUtc);
        var now = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<WebhookService>().GetAsync(hook.Webhook.Id));
        Assert.Equal(0, now!.FailedInRow);
        Assert.NotNull(now.LastDeliveryUtc);

        // a test goes to this webhook only, never to a handler
        await app.Dispatcher.DispatchOnceAsync();
        Assert.DoesNotContain(app.Probe.Calls, c => c.Envelope.Id == test.EventId);
    }

    [DatabaseFact]
    public async Task The_rules_of_a_webhook_are_checked_and_a_deleted_one_gets_nothing()
    {
        var company = await app.CreateCompanyAsync("Regeln " + EventDispatchTests.Tag());
        async Task<(string, string?)> Refused(WebhookInput input)
        {
            var ex = await Assert.ThrowsAsync<BizException>(() => SaveAsync(company.Id, input));
            return (ex.Code, ex.Field);
        }

        Assert.Equal(("required", "Name"), await Refused(new WebhookInput(null, " ", "https://x.test", null)));
        Assert.Equal(("required", "Url"), await Refused(new WebhookInput(null, "A", null, null)));
        Assert.Equal(("invalid", "Url"), await Refused(new WebhookInput(null, "A", "ftp://x.test/hook", null)));
        Assert.Equal(("invalid", "Url"), await Refused(new WebhookInput(null, "A", "/relative", null)));
        Assert.Equal(("invalid", "EventTypes"), await Refused(new WebhookInput(null, "A", "https://x.test", ["nobody.thing.done"])));
        var forbidden = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(TestActors.Person(company.Id, KernelRights.EventsRead), sp =>
            sp.GetRequiredService<WebhookService>().ListAsync()));
        Assert.Equal("forbidden", forbidden.Code);

        // an address in the own network is fine (neighbour apps); a deleted webhook is no longer queued
        var hook = await SaveAsync(company.Id, new WebhookInput(null, "Nachbar", "http://192.168.1.20:8080/hook", null));
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<WebhookService>().DeleteAsync(hook.Webhook.Id, hook.Webhook.Revision));
        var id = await app.PublishAsync(company.Id, "Nach dem L\u00f6schen");
        await app.Dispatcher.DispatchOnceAsync();
        Assert.Empty(await app.AsAsync(TestActors.System(company.Id), sp =>
            sp.GetRequiredService<KernelDbContext>().Set<WebhookDelivery>().Where(d => d.EventId == id).ToListAsync()));
        Assert.Null(await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<WebhookService>().GetAsync(hook.Webhook.Id)));
    }

    [DatabaseFact]
    public async Task The_secret_is_never_in_the_audit_log_nor_in_an_answer_nor_in_plain_text_in_the_database()
    {
        var company = await app.CreateCompanyAsync("Geheim " + EventDispatchTests.Tag());
        var created = await SaveAsync(company.Id, new WebhookInput(null, "Geheim", "https://right.test/secret", null));
        var secret = created.Secret!;
        Assert.StartsWith(WebhookSignature.SecretPrefix, secret, StringComparison.Ordinal);

        var changed = await SaveAsync(company.Id, new WebhookInput(created.Webhook.Id, "Geheim 2", "https://right.test/secret", null, true, created.Webhook.Revision));
        Assert.Null(changed.Secret);
        var renewed = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<WebhookService>().RenewSecretAsync(created.Webhook.Id));
        Assert.NotEqual(secret, renewed.Secret);

        // the API: only POST webhooks and POST webhooks/{id}/secret carry one
        var client = app.ClientAs(TestActors.Admin(company.Id));
        foreach (var url in new[] { "/api/apps/v1/webhooks", $"/api/apps/v1/webhooks/{created.Webhook.Id}", "/api/apps/v1/events", $"/api/apps/v1/webhooks/{created.Webhook.Id}/deliveries" })
        {
            var json = await client.GetStringAsync(url);
            Assert.DoesNotContain(secret, json, StringComparison.Ordinal);
            Assert.DoesNotContain(renewed.Secret, json, StringComparison.Ordinal);
            Assert.DoesNotContain(WebhookSignature.SecretPrefix, json, StringComparison.Ordinal);
        }

        // the database: protected in the table, nowhere in the audit log
        await using var connection = new NpgsqlConnection(app.Database.ConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[] { "SELECT row_to_json(w)::text FROM kernel.\"WebhookSubscription\" w", "SELECT row_to_json(a)::text FROM kernel.\"AuditLog\" a" })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var row = reader.GetString(0);
                Assert.DoesNotContain(secret, row, StringComparison.Ordinal);
                Assert.DoesNotContain(renewed.Secret, row, StringComparison.Ordinal);
                Assert.DoesNotContain(WebhookSignature.SecretPrefix, row, StringComparison.Ordinal);
                if (sql.Contains("AuditLog", StringComparison.Ordinal))
                {
                    Assert.DoesNotContain(nameof(WebhookSubscription.SecretProtected), row, StringComparison.Ordinal);
                }
            }
        }

        // and the protected value still opens with the key ring
        var stored = await app.AsAsync(TestActors.System(company.Id), sp =>
            sp.GetRequiredService<KernelDbContext>().Set<WebhookSubscription>().Where(w => w.AppId == created.Webhook.Id).Select(w => w.SecretProtected).SingleAsync());
        Assert.Equal(renewed.Secret, app.Services.GetRequiredService<Kernel.Security.ISecretProtector>().Unprotect(stored));
    }

    /// <summary>Sends until a pass finds less than a full batch (the deliveries of the other tests of this app come along).</summary>
    private async Task SendAllAsync()
    {
        while (await app.Sender.SendDueAsync() == WebhookSender.BatchSize)
        {
        }
    }

    private Task<WebhookSavedDto> SaveAsync(long companyId, WebhookInput input) =>
        app.AsAsync(TestActors.Admin(companyId), sp => sp.GetRequiredService<WebhookService>().SaveAsync(input));

    private async Task<WebhookDeliveryDto> DeliveryAsync(long companyId, Guid hookId, Guid eventId)
    {
        var page = await app.AsAsync(TestActors.Admin(companyId), sp => sp.GetRequiredService<WebhookService>().DeliveriesAsync(hookId));
        return page.Items.Single(d => d.EventId == eventId);
    }
}
