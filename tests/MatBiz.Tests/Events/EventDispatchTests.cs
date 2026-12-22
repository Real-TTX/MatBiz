using MatBiz.Contracts.Events;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Modules;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Events;

/// <summary>The delivery of the outboxes to the handlers (K-07): once, retried with a growing pause, given up, only what is missing, not to a module that is off.</summary>
[Collection(EventsCollection.Name)]
public sealed class EventDispatchTests(EventsFactory app)
{
    [Fact]
    public void The_backoff_doubles_from_15_seconds_up_to_an_hour()
    {
        Assert.Equal(TimeSpan.FromSeconds(15), EventDispatcher.Backoff(1));
        Assert.Equal(TimeSpan.FromSeconds(30), EventDispatcher.Backoff(2));
        Assert.Equal(TimeSpan.FromSeconds(60), EventDispatcher.Backoff(3));
        Assert.Equal(TimeSpan.FromSeconds(960), EventDispatcher.Backoff(7));
        Assert.Equal(TimeSpan.FromSeconds(1920), EventDispatcher.Backoff(8));
        Assert.Equal(TimeSpan.FromHours(1), EventDispatcher.Backoff(9));
        Assert.Equal(TimeSpan.FromHours(1), EventDispatcher.Backoff(30));
    }

    [Fact]
    public void The_envelope_is_written_and_read_with_the_contract_json()
    {
        var message = new OutboxMessage
        {
            EventId = Guid.CreateVersion7(),
            Type = EventAlphaModule.Saved,
            Version = 1,
            Payload = """{"id":"00000000-0000-0000-0000-000000000000","title":"Eins","count":3}""",
            OccurredDate = new DateTime(2026, 6, 15, 8, 0, 0, DateTimeKind.Unspecified),
            CorrelationId = "abc",
        };
        var company = Guid.CreateVersion7();
        var envelope = EventDispatcher.ToEnvelope(message, "alpha", company, null);

        Assert.Equal(DateTimeKind.Utc, envelope.OccurredUtc.Kind);
        Assert.Equal(new ThingSaved(Guid.Empty, "Eins", 3), envelope.DataAs<ThingSaved>());
        var json = envelope.ToJson();
        Assert.Contains("\"companyId\":\"" + company + "\"", json, StringComparison.Ordinal);
        Assert.Contains("\"personId\":null", json, StringComparison.Ordinal);
        Assert.Contains("\"type\":\"alpha.thing.saved\"", json, StringComparison.Ordinal);
        var back = EventEnvelope.FromJson(json);
        Assert.Equal(envelope.Id, back.Id);
        Assert.Equal("Eins", back.DataAs<ThingSaved>().Title);
    }

    [DatabaseFact]
    public async Task An_event_reaches_its_handlers_once_and_is_marked_processed()
    {
        var company = await app.CreateCompanyAsync("Zustellung " + Tag());
        var fromAlpha = await app.PublishAsync(company.Id, "Alpha " + Tag());
        var fromBeta = await app.PublishAsync(company.Id, "Beta " + Tag(), inBeta: true);

        Assert.True(await app.Dispatcher.DispatchOnceAsync() >= 2);
        await app.Dispatcher.DispatchOnceAsync();

        // alpha's event: alpha's and beta's handler and the one for everything, each once; beta's event only the one for everything
        Assert.Equal(1, app.Probe.CallsOf("alpha", fromAlpha));
        Assert.Equal(1, app.Probe.CallsOf("beta", fromAlpha));
        Assert.Equal(1, app.Probe.CallsOf("every", fromAlpha));
        Assert.Equal(0, app.Probe.CallsOf("alpha", fromBeta));
        Assert.Equal(1, app.Probe.CallsOf("every", fromBeta));

        var call = app.Probe.Calls.First(c => c.Envelope.Id == fromAlpha);
        Assert.Equal("alpha", call.Envelope.Source);
        Assert.Equal(company.AppId, call.Envelope.CompanyId);
        Assert.Equal(BizChannel.System, call.Actor.Channel);
        Assert.Equal(company.Id, call.Actor.CompanyId);
        Assert.Equal(TestActors.AdminId, call.Actor.PersonId);
        Assert.Equal("beta", app.Probe.Calls.First(c => c.Envelope.Id == fromBeta).Envelope.Source);

        var row = await app.OutboxAsync(fromAlpha);
        Assert.NotNull(row.ProcessedDate);
        Assert.Equal(0, row.Attempts);
        Assert.Null(row.LastError);
        Assert.NotNull((await app.OutboxAsync(fromBeta, inBeta: true)).ProcessedDate);
    }

    [DatabaseFact]
    public async Task A_failing_handler_is_retried_with_a_growing_pause_and_given_up_after_eight_attempts()
    {
        var company = await app.CreateCompanyAsync("Fehler " + Tag());
        var title = "Kaputt " + Tag();
        app.Probe.Failing[("beta", title)] = true;
        var id = await app.PublishAsync(company.Id, title);

        for (var attempt = 1; attempt <= EventDispatcher.MaxAttempts; attempt++)
        {
            var before = app.Clock.GetUtcNow().UtcDateTime;
            await app.Dispatcher.DispatchOnceAsync();
            var row = await app.OutboxAsync(id);
            Assert.Equal(attempt, row.Attempts);
            Assert.Contains("beta/BetaHandler: beta fails on purpose", row.LastError, StringComparison.Ordinal);
            if (attempt < EventDispatcher.MaxAttempts)
            {
                Assert.Null(row.ProcessedDate);
                Assert.Equal(before + EventDispatcher.Backoff(attempt), row.NextAttemptDate);

                // not due a moment before the pause is over
                app.Clock.Advance(EventDispatcher.Backoff(attempt) - TimeSpan.FromSeconds(1));
                await app.Dispatcher.DispatchOnceAsync();
                Assert.Equal(attempt, (await app.OutboxAsync(id)).Attempts);
                app.Clock.Advance(TimeSpan.FromSeconds(1));
            }
            else
            {
                Assert.NotNull(row.ProcessedDate);
            }
        }

        // given up: no further attempt, and the page's service lists it
        app.Clock.Advance(TimeSpan.FromHours(2));
        await app.Dispatcher.DispatchOnceAsync();
        Assert.Equal(EventDispatcher.MaxAttempts, app.Probe.CallsOf("beta", id));
        var failed = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<EventLogService>().FailedAsync());
        Assert.Contains(failed.Items, f => f.EventId == id && f.Source == "alpha" && f.Attempts == EventDispatcher.MaxAttempts);
        Assert.Equal(1, (await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<EventLogService>().SummaryAsync())).GivenUp);

        // delivered again by hand: due once more, and now it goes through
        app.Probe.Failing.TryRemove(("beta", title), out _);
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<EventLogService>().RetryAsync("alpha", id));
        await app.Dispatcher.DispatchOnceAsync();
        var done = await app.OutboxAsync(id);
        Assert.NotNull(done.ProcessedDate);
        Assert.Null(done.LastError);
        Assert.Equal(1, app.Probe.CallsOf("alpha", id));
    }

    [DatabaseFact]
    public async Task A_retry_runs_only_the_handlers_that_have_not_succeeded()
    {
        var company = await app.CreateCompanyAsync("Quittung " + Tag());
        var title = "Einmal " + Tag();
        app.Probe.Failing[("beta", title)] = true;
        var id = await app.PublishAsync(company.Id, title);

        await app.Dispatcher.DispatchOnceAsync();
        var handlers = await ReceiptsAsync(id);
        Assert.Equal(["alpha/" + typeof(AlphaHandler).FullName, "alpha/" + typeof(EveryHandler).FullName], handlers);

        app.Probe.Failing.TryRemove(("beta", title), out _);
        app.Clock.Advance(EventDispatcher.Backoff(1));
        await app.Dispatcher.DispatchOnceAsync();

        Assert.Equal(1, app.Probe.CallsOf("alpha", id));
        Assert.Equal(1, app.Probe.CallsOf("every", id));
        Assert.Equal(2, app.Probe.CallsOf("beta", id));
        Assert.Contains("beta/" + typeof(BetaHandler).FullName, await ReceiptsAsync(id));
        Assert.NotNull((await app.OutboxAsync(id)).ProcessedDate);
    }

    [DatabaseFact]
    public async Task A_handler_of_a_module_that_is_off_does_not_run()
    {
        var company = await app.CreateCompanyAsync("Aus " + Tag());
        var other = await app.CreateCompanyAsync("An " + Tag());
        app.Probe.Off[("beta", company.Id)] = true;
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<WebhookService>()
            .SaveAsync(new WebhookInput(null, "Alles", "http://right.test/hook", null)));
        var offHere = await app.PublishAsync(company.Id, "Ohne Beta " + Tag());
        var onThere = await app.PublishAsync(other.Id, "Mit Beta " + Tag());

        await app.Dispatcher.DispatchOnceAsync();

        Assert.Equal(0, app.Probe.CallsOf("beta", offHere));
        Assert.Equal(1, app.Probe.CallsOf("alpha", offHere));
        Assert.Equal(1, app.Probe.CallsOf("beta", onThere));
        Assert.NotNull((await app.OutboxAsync(offHere)).ProcessedDate);

        // switched on again: the event is not delivered afterwards
        app.Probe.Off.TryRemove(("beta", company.Id), out _);
        app.Clock.Advance(TimeSpan.FromHours(1));
        await app.Dispatcher.DispatchOnceAsync();
        Assert.Equal(0, app.Probe.CallsOf("beta", offHere));

        // the webhooks still got it: the publishing module (alpha) is on
        Assert.Contains(await DeliveriesAsync(company.Id), d => d.EventId == offHere);

        // the publisher off: no webhook gets its events
        app.Probe.Off[("alpha", company.Id)] = true;
        var silent = await app.PublishAsync(company.Id, "Alpha aus " + Tag());
        await app.Dispatcher.DispatchOnceAsync();
        app.Probe.Off.TryRemove(("alpha", company.Id), out _);
        Assert.DoesNotContain(await DeliveriesAsync(company.Id), d => d.EventId == silent);
        Assert.Equal(0, app.Probe.CallsOf("alpha", silent));
    }

    [DatabaseFact]
    public async Task The_kernel_and_the_host_publish_through_their_own_outboxes_and_the_envelope_names_the_person()
    {
        var company = await app.CreateCompanyAsync("Kern " + Tag());
        var account = await app.CreateAccountAsync();
        var id = await app.AsAsync(TestActors.Admin(company.Id) with { PersonId = account.PersonId }, sp => sp.GetRequiredService<IEventPublisher>()
            .PublishAsync(WebhookEvents.Test, WebhookEvents.Version, new WebhookTestEvent("hallo", "kern")));

        await app.Dispatcher.DispatchOnceAsync();

        var call = Assert.Single(app.Probe.Calls, c => c.Envelope.Id == id);
        Assert.Equal("every", call.Handler);
        Assert.Equal("kernel", call.Envelope.Source);
        Assert.Equal(account.AppId, call.Envelope.PersonId);
        Assert.Equal(account.PersonId, call.Actor.PersonId);
        Assert.Equal("kern", call.Envelope.DataAs<WebhookTestEvent>().Webhook);

        // the account's own event came from the host's outbox (schema host), without a company: every handler gets it
        Assert.Contains(app.Probe.Calls, c => c.Envelope.Source == "host"
                                              && c.Envelope.Type == Contracts.Accounts.AccountEvents.Created
                                              && c.Envelope.Data.GetProperty("id").GetGuid() == account.AppId);
        Assert.Equal(["kernel", "host", "alpha", "beta"], app.Services.GetRequiredService<IEventTopology>().Outboxes.Select(o => o.Source).Where(s => s != "sample" && !ProductModules.Owns(s)));
    }

    [DatabaseFact]
    public async Task The_cleanup_removes_old_delivered_events_and_keeps_given_up_ones_for_90_days()
    {
        var company = await app.CreateCompanyAsync("Aufr\u00e4umen " + Tag());
        var title = "Alt " + Tag();
        var delivered = await app.PublishAsync(company.Id, "Gut " + Tag());
        app.Probe.Failing[("every", title)] = true;
        var givenUp = await app.PublishAsync(company.Id, title);
        for (var attempt = 1; attempt <= EventDispatcher.MaxAttempts; attempt++)
        {
            await app.Dispatcher.DispatchOnceAsync();
            app.Clock.Advance(EventDispatcher.Backoff(attempt));
        }

        Assert.NotNull((await app.OutboxAsync(givenUp)).ProcessedDate);
        Assert.NotEmpty(await ReceiptsAsync(delivered));

        app.Clock.Advance(EventCleanup.Keep + TimeSpan.FromDays(1));
        await app.Services.GetRequiredService<EventCleanup>().RunAsync();
        Assert.False(await ExistsAsync(delivered));
        Assert.Empty(await ReceiptsAsync(delivered));
        Assert.True(await ExistsAsync(givenUp));

        app.Clock.Advance(EventCleanup.KeepGivenUp);
        await app.Services.GetRequiredService<EventCleanup>().RunAsync();
        Assert.False(await ExistsAsync(givenUp));
    }

    internal static string Tag() => Guid.NewGuid().ToString("N")[..8];

    // the receipts of the test modules' handlers; the kernel's own (K-17's notifications, a handler of every event) are left out
    private Task<List<string>> ReceiptsAsync(Guid eventId) => app.AsAsync(TestActors.System(null), sp =>
        sp.GetRequiredService<KernelDbContext>().Set<EventReceipt>().Where(r => r.EventId == eventId && !r.Handler.StartsWith("kernel/"))
            .OrderBy(r => r.Handler).Select(r => r.Handler).ToListAsync());

    private Task<bool> ExistsAsync(Guid eventId) => app.AsAsync(TestActors.System(null), sp =>
        sp.GetRequiredService<AlphaDbContext>().OutboxMessage.AnyAsync(m => m.EventId == eventId));

    private Task<List<WebhookDelivery>> DeliveriesAsync(long companyId) => app.AsAsync(TestActors.System(companyId), sp =>
        sp.GetRequiredService<KernelDbContext>().Set<WebhookDelivery>().AsNoTracking().ToListAsync());
}
