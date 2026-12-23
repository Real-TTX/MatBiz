using System.Text.Json;
using MatBiz.Automation;
using MatBiz.Automation.Business;
using MatBiz.Automation.Data;
using MatBiz.Contracts;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Automation;
using MatBiz.Domain.Events;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Todos;
using MatBiz.Sample;
using MatBiz.Sample.Business;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Rules;

/// <summary>
/// The rules against PostgreSQL: one run per rule and event, conditions, retries of what is missing, webhooks through the kernel's queue, no
/// loops (also through the queue of mail), the brake, the rights of points, and the protocol's keeping.
/// </summary>
[Collection(AutomationCollection.Name)]
public sealed class AutomationTests(AutomationFactory app)
{
    [DatabaseFact]
    public async Task A_rule_turns_an_event_of_another_module_into_one_todo()
    {
        var company = await app.CompanyAsync("Regeln Punkt");
        var rule = (await app.RuleAsync(company, AutomationFactory.TodoRule("Begr\u00fc\u00dfungsanruf"))).Rule;
        var note = await app.NoteAsync(company, "Werft Kranich");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(app.Clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin")).DateTime);
        await app.DeliverAsync();

        var todos = await TodosAsync(company);
        var todo = Assert.Single(todos);
        Assert.Equal("Anruf zu Werft Kranich", todo.Title);
        Assert.Equal(new RecordRef(SampleModule.NoteType, note), todo.Record);
        Assert.Equal(today.AddDays(3), todo.DueDate);
        Assert.StartsWith("automation.rule:", todo.Key, StringComparison.Ordinal);

        // the same event once more (a second delivery) makes no second point; a point somebody ticked off does not come back
        var envelope = await app.EnvelopeOfAsync(company, note);
        await app.HandleAsync(company, envelope);
        Assert.Single(await TodosAsync(company));
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ITodos>().CloseAsync(todo.Id));
        await app.HandleAsync(company, envelope);
        var after = Assert.Single(await TodosAsync(company));
        Assert.Equal(TodoState.Done, after.State);

        Assert.Equal(1, (await app.StoredRuleAsync(company, rule.Id)).RunCount);
        var run = Assert.Single(await app.RunsAsync(company, rule.Id));
        Assert.Equal((RuleRunStatus.Done, 1, "sample.note", note), (run.Status, run.Attempts, run.RecordType, run.RecordId));

        // what the rule did stands in the audit with its name
        var audit = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<KernelDbContext>().Set<AuditLog>().AsNoTracking()
            .Where(a => a.RecordType == "kernel.todo" && a.RecordId == todo.Id).ToListAsync());
        Assert.Contains(audit, a => a.ActorName == "Regel \u201eBegr\u00fc\u00dfungsanruf\u201c");
    }

    [DatabaseFact]
    public async Task A_condition_that_does_not_match_is_a_skipped_run()
    {
        var company = await app.CompanyAsync("Regeln Bedingung");
        var rule = (await app.RuleAsync(company, AutomationFactory.TodoRule("Nur Kunden", new ConditionDto("title", ConditionOperator.Contains, "kunde")))).Rule;
        await app.NoteAsync(company, "Lieferant Hafen");
        await app.DeliverAsync();

        var skipped = Assert.Single(await app.RunsAsync(company, rule.Id));
        Assert.Equal(RuleRunStatus.Skipped, skipped.Status);
        Assert.Empty(skipped.Steps);
        Assert.Empty(await TodosAsync(company));
        Assert.Equal(0, (await app.StoredRuleAsync(company, rule.Id)).RunCount);

        await app.NoteAsync(company, "Kunde Werft");
        await app.DeliverAsync();
        Assert.Equal([RuleRunStatus.Skipped, RuleRunStatus.Done], (await app.RunsAsync(company, rule.Id)).Select(r => r.Status));
        Assert.Equal("Anruf zu Kunde Werft", Assert.Single(await TodosAsync(company)).Title);
    }

    [DatabaseFact]
    public async Task A_failed_step_is_retried_and_finished_steps_are_not()
    {
        var company = await app.CompanyAsync("Regeln Wiederholung");
        var subject = "Neue Notiz " + Guid.NewGuid().ToString("N")[..6];
        var rule = (await app.RuleAsync(company, new RuleInput
        {
            Name = "Punkt und Mail",
            EventType = AutomationFactory.NoteSaved,
            Actions = [AutomationFactory.Todo("Pr\u00fcfen: {title}"), AutomationFactory.Mail(subject)],
        })).Rule;

        // the mail has no way out for a moment: the point is made, the mail step fails, the delivery throws and tries again later
        app.Transport.IsAvailable = false;
        try
        {
            await app.NoteAsync(company, "Werft Kranich");
            await app.DeliverAsync();
        }
        finally
        {
            app.Transport.IsAvailable = true;
        }

        var failed = Assert.Single(await app.RunsAsync(company, rule.Id));
        Assert.Equal(RuleRunStatus.Failed, failed.Status);
        Assert.Equal([RuleRunStepStatus.Done, RuleRunStepStatus.Failed], failed.Steps.OrderBy(s => s.Position).Select(s => s.Status));
        Assert.NotNull((await app.StoredRuleAsync(company, rule.Id)).LastError);
        Assert.Single(await TodosAsync(company));
        var failedEvents = await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<AutomationDbContext>().OutboxMessage.AsNoTracking()
            .Where(m => m.CompanyId == company.Id && m.Type == AutomationEvents.Failed).CountAsync());
        Assert.Equal(1, failedEvents);

        // after the pause of the delivery: only the mail is done now
        app.Clock.Advance(TimeSpan.FromMinutes(2));
        await app.DeliverAsync();
        var done = Assert.Single(await app.RunsAsync(company, rule.Id));
        Assert.Equal((RuleRunStatus.Done, 2), (done.Status, done.Attempts));
        Assert.All(done.Steps, s => Assert.Equal(RuleRunStepStatus.Done, s.Status));
        Assert.Single(await TodosAsync(company));
        Assert.Single(await app.MailsAsync(company), m => m.Subject == subject);
        Assert.Null((await app.StoredRuleAsync(company, rule.Id)).LastError);
    }

    [DatabaseFact]
    public async Task A_webhook_action_is_signed_and_sent_once()
    {
        var company = await app.CompanyAsync("Regeln Webhook");
        var url = $"https://hooks.test/{Guid.NewGuid():N}";
        var saved = await app.RuleAsync(company, new RuleInput { Name = "An das Lager", EventType = AutomationFactory.NoteSaved, Actions = [AutomationFactory.Webhook(url)] });
        var secret = Assert.Single(saved.Secrets).Secret;
        Assert.StartsWith(WebhookSignature.SecretPrefix, secret, StringComparison.Ordinal);

        // the delivery of the event only queues the call; the kernel's sender makes it
        var note = await app.NoteAsync(company, "Werft Kranich");
        await app.DeliverAsync();
        Assert.Empty(app.Hooks.To(url));
        await app.SendHooksAsync();
        var request = Assert.Single(app.Hooks.To(url));
        Assert.True(WebhookSignature.Verify(secret, request.Headers["X-MatBiz-Timestamp"], request.Body, request.Headers["X-MatBiz-Signature"]));
        Assert.Equal(AutomationFactory.NoteSaved, request.Headers["X-MatBiz-Event"]);
        Assert.StartsWith("automation.rule:", request.Headers["Idempotency-Key"], StringComparison.Ordinal);
        using (var body = JsonDocument.Parse(request.Body))
        {
            Assert.Equal(AutomationFactory.NoteSaved, body.RootElement.GetProperty("type").GetString());
            Assert.Equal(note, body.RootElement.GetProperty("data").GetProperty("id").GetGuid());
        }

        // a second delivery sends nothing
        await app.HandleAsync(company, await app.EnvelopeOfAsync(company, note));
        await app.SendHooksAsync();
        Assert.Single(app.Hooks.To(url));
        Assert.Single(await app.DeliveriesAsync(company, url));

        // a change of the rule keeps the secret and shows none
        var changed = await app.RuleAsync(company, new RuleInput
        {
            Id = saved.Rule.Id,
            Name = "An das Lager (neu)",
            EventType = AutomationFactory.NoteSaved,
            Actions = saved.Rule.Actions,
            Revision = saved.Rule.Revision,
        });
        Assert.Empty(changed.Secrets);

        // the secret is in no answer after the creation, not in the audit and not readable in the database
        var client = app.ClientAs(TestActors.Admin(company.Id));
        Assert.DoesNotContain(secret, await client.GetStringAsync(new Uri($"/api/apps/v1/automation/rules/{saved.Rule.Id}", UriKind.Relative)), StringComparison.Ordinal);
        Assert.DoesNotContain(secret, await client.GetStringAsync(new Uri("/api/apps/v1/automation/rules", UriKind.Relative)), StringComparison.Ordinal);
        var audit = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<KernelDbContext>().Set<AuditLog>().AsNoTracking()
            .Where(a => a.RecordId == saved.Rule.Id).ToListAsync());
        Assert.NotEmpty(audit);
        Assert.All(audit, a => Assert.DoesNotContain("Secret", a.Changes ?? string.Empty, StringComparison.Ordinal));
        Assert.All(audit, a => Assert.DoesNotContain(secret, a.Changes ?? string.Empty, StringComparison.Ordinal));
        Assert.DoesNotContain(secret, (await app.StoredRuleAsync(company, saved.Rule.Id)).SecretsProtected, StringComparison.Ordinal);
        Assert.All(await app.DeliveriesAsync(company, url), d => Assert.DoesNotContain(secret, d.SecretProtected ?? string.Empty, StringComparison.Ordinal));

        // a receiver that fails: the kernel tries again after its pause; the protocol shows how the call stands
        app.Hooks.Failures = 1;
        await app.NoteAsync(company, "Werft Reiher");
        await app.DeliverAsync();
        await app.SendHooksAsync();
        var last = (await app.RunsAsync(company, saved.Rule.Id))[^1];
        Assert.Equal(RuleRunStatus.Done, last.Status);
        var shown = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleRunService>().FindAsync(last.AppId));
        Assert.Equal(DeliveryState.Pending, Assert.Single(shown!.Steps).Delivery?.State);
        app.Clock.Advance(TimeSpan.FromMinutes(2));
        await app.SendHooksAsync();
        shown = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleRunService>().FindAsync(last.AppId));
        Assert.Equal(DeliveryState.Delivered, Assert.Single(shown!.Steps).Delivery?.State);
        Assert.Equal(3, app.Hooks.To(url).Count);
    }

    [DatabaseFact]
    public async Task A_dead_webhook_does_not_hold_up_other_companies()
    {
        // E-14-engine-2, E-14-security-1: the delivery of events never calls a receiver, and the kernel's sender sends for the companies side by side
        var a = await app.CompanyAsync("Regeln Tot A");
        var b = await app.CompanyAsync("Regeln Tot B");
        var dead = $"https://dead.test/{Guid.NewGuid():N}";
        var alive = $"https://alive.test/{Guid.NewGuid():N}";
        await app.RuleAsync(a, new RuleInput { Name = "Tot", EventType = AutomationFactory.NoteSaved, Actions = [AutomationFactory.Webhook(dead)] });
        await app.RuleAsync(b, new RuleInput { Name = "Lebt", EventType = AutomationFactory.NoteSaved, Actions = [AutomationFactory.Todo("Punkt zu {title}"), AutomationFactory.Webhook(alive)] });
        var gate = app.Hooks.Hold(dead);
        try
        {
            await app.NoteAsync(a, "Werft A");
            await app.NoteAsync(b, "Werft B");
            var dispatch = app.DeliverAsync();
            Assert.Same(dispatch, await Task.WhenAny(dispatch, Task.Delay(TimeSpan.FromSeconds(5))));
            await dispatch;
            Assert.Empty(app.Hooks.To(dead));
            Assert.Equal("Punkt zu Werft B", Assert.Single(await TodosAsync(b)).Title);

            var sending = app.Sender.SendDueAsync();
            for (var i = 0; i < 50 && app.Hooks.To(alive).Count == 0; i++)
            {
                await Task.Delay(100);
            }

            Assert.Single(app.Hooks.To(alive));
            Assert.Single(app.Hooks.To(dead));
            Assert.False(sending.IsCompleted);
            gate.SetResult();
            await sending;
        }
        finally
        {
            gate.TrySetResult();
            app.Hooks.Gates.TryRemove(dead, out _);
        }
    }

    [DatabaseFact]
    public async Task The_answer_of_a_receiver_is_never_read()
    {
        // E-14-security-8: only the status counts, the body of an answer is not loaded into memory
        var company = await app.CompanyAsync("Regeln Antwort");
        var url = $"https://endless.test/{Guid.NewGuid():N}";
        app.Hooks.Endless[url] = true;
        await app.RuleAsync(company, new RuleInput { Name = "Endlos", EventType = AutomationFactory.NoteSaved, Actions = [AutomationFactory.Webhook(url)] });
        var before = app.Hooks.BytesRead;
        await app.NoteAsync(company, "Werft Kranich");
        await app.DeliverAsync();
        await app.SendHooksAsync();

        var delivery = Assert.Single(await app.DeliveriesAsync(company, url));
        Assert.Equal(DeliveryState.Delivered, delivery.State);
        Assert.True(app.Hooks.BytesRead - before <= 64 * 1024, $"{app.Hooks.BytesRead - before} bytes were read");
    }

    [DatabaseFact]
    public async Task Rules_never_trigger_themselves()
    {
        var company = await app.CompanyAsync("Regeln Schleife");
        var first = (await app.RuleAsync(company, AutomationFactory.TodoRule("Notiz zu Aufgabe"))).Rule;
        await app.NoteAsync(company, "Werft Kranich");
        await app.DeliverAsync();
        await app.DeliverAsync();
        Assert.Single(await app.RunsAsync(company, first.Id));
        Assert.Equal("Anruf zu Werft Kranich", Assert.Single(await TodosAsync(company)).Title);

        // the events of tasks are no triggers (E-14-security-4), so a task never makes the next one
        var points = await Assert.ThrowsAsync<BizException>(() => app.RuleAsync(company, new RuleInput
        {
            Name = "Aufgabe zu Aufgabe",
            EventType = TodoEvents.Created,
            Actions = [AutomationFactory.Todo("Noch eine Aufgabe zu {title}")],
        }));
        Assert.Equal(("invalid_trigger", "EventType"), (points.Code, points.Field));

        // the automation's own events cannot be chosen
        var error = await Assert.ThrowsAsync<BizException>(() => app.RuleAsync(company, new RuleInput
        {
            Name = "Fehler zu Fehler",
            EventType = AutomationEvents.Failed,
            Actions = [AutomationFactory.Todo("x")],
        }));
        Assert.Equal("invalid_trigger", error.Code);
    }

    [DatabaseFact]
    public async Task A_mail_of_a_rule_starts_no_rule()
    {
        // E-14-engine-1, E-14-security-5: the queue of mail keeps the correlation of the run, so its "sent" starts no rule
        var company = await app.CompanyAsync("Regeln Mailschleife");
        var subject = "Gesendet " + Guid.NewGuid().ToString("N")[..6];
        var rule = (await app.RuleAsync(company, new RuleInput { Name = "Mail zu Mail", EventType = MailEvents.Sent, Actions = [AutomationFactory.Mail(subject, "chef@example.test")] })).Rule;
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IMail>().QueueAsync(new MailRequest("kunde@example.test", null, "Von Hand", "Text")));
        for (var round = 0; round < 3; round++)
        {
            await app.Services.GetRequiredService<MailSender>().SendDueAsync();
            await app.DeliverAsync();
            app.Clock.Advance(TimeSpan.FromSeconds(30));
        }

        Assert.Single(await app.RunsAsync(company, rule.Id));
        Assert.Equal(2, (await app.MailsAsync(company)).Count);
        Assert.Single(await app.MailsAsync(company), m => m.Subject == subject && m.State == MailDeliveryState.Sent);
    }

    [DatabaseFact]
    public async Task A_failed_mail_of_a_rule_starts_no_rule()
    {
        var company = await app.CompanyAsync("Regeln Mailfehler");
        var first = "Scheitert " + Guid.NewGuid().ToString("N")[..6];
        var answer = "Scheitert auch " + Guid.NewGuid().ToString("N")[..6];
        app.Transport.Failing[first] = true;
        app.Transport.Failing[answer] = true;
        try
        {
            var rule = (await app.RuleAsync(company, new RuleInput { Name = "Fehler zu Mail", EventType = MailEvents.Failed, Actions = [AutomationFactory.Mail(answer, "chef@example.test")] })).Rule;
            await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IMail>().QueueAsync(new MailRequest("kunde@example.test", null, first, "Text")));
            for (var round = 0; round < 8; round++)
            {
                await app.Services.GetRequiredService<MailSender>().SendDueAsync();
                await app.DeliverAsync();
                app.Clock.Advance(TimeSpan.FromHours(2));
            }

            Assert.Single(await app.RunsAsync(company, rule.Id));
            Assert.Equal(2, (await app.MailsAsync(company)).Count);
            Assert.All(await app.MailsAsync(company), m => Assert.Equal(MailDeliveryState.Failed, m.State));
        }
        finally
        {
            app.Transport.Failing.TryRemove(first, out _);
            app.Transport.Failing.TryRemove(answer, out _);
        }
    }

    [DatabaseFact]
    public async Task A_rule_that_runs_wild_is_paused_and_reported()
    {
        var company = await app.CompanyAsync("Regeln Bremse");
        await app.AsAsync(TestActors.Admin(company.Id), async sp =>
        {
            var result = await sp.GetRequiredService<SettingsService>().SaveAsync(
                ModuleIds.Automation, SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { [AutomationModule.MaxRunsPerHour] = "2" }));
            Assert.True(result.Saved, string.Join(", ", result.Errors.Keys));
        });
        var rule = (await app.RuleAsync(company, AutomationFactory.TodoRule("Zu eifrig"))).Rule;
        app.Clock.Advance(TimeSpan.FromSeconds(1));
        foreach (var title in new[] { "Eins", "Zwei", "Drei", "Vier" })
        {
            await app.NoteAsync(company, title);
        }

        await app.DeliverAsync();
        var runs = await app.RunsAsync(company, rule.Id);
        Assert.Equal([RuleRunStatus.Done, RuleRunStatus.Done, RuleRunStatus.Skipped], runs.Select(r => r.Status));
        Assert.NotNull(runs[2].Error);
        var stored = await app.StoredRuleAsync(company, rule.Id);
        Assert.False(stored.IsActive);
        Assert.Contains("2", stored.PausedReason, StringComparison.Ordinal);
        var paused = await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<AutomationDbContext>().OutboxMessage.AsNoTracking()
            .Where(m => m.CompanyId == company.Id && m.Type == AutomationEvents.Paused).CountAsync());
        Assert.Equal(1, paused);

        // everybody who manages rules is told by a point; somebody without the right does not see it
        var manager = await app.AsAsync(TestActors.Person(company.Id, AutomationModule.Read, AutomationModule.Manage), sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()));
        Assert.Contains(manager.Items, t => t.Key == RuleEngine.PausedKey(rule.Id) && t.Title.Contains("Zu eifrig", StringComparison.Ordinal));
        var other = await app.AsAsync(TestActors.Person(company.Id, SampleModule.NotesRead), sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()));
        Assert.DoesNotContain(other.Items, t => t.Key == RuleEngine.PausedKey(rule.Id));

        // switched on again: the pause ends, its point is closed, and the brake counts anew (E-14-engine-9)
        app.Clock.Advance(TimeSpan.FromMinutes(5));
        var on = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().SetActiveAsync(rule.Id, true));
        Assert.Null(on.PausedReason);
        var after = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery(State: null)));
        Assert.Equal(TodoState.Done, after.Items.Single(t => t.Key == RuleEngine.PausedKey(rule.Id)).State);
        app.Clock.Advance(TimeSpan.FromSeconds(1));
        await app.NoteAsync(company, "F\u00fcnf");
        await app.DeliverAsync();
        Assert.Equal(RuleRunStatus.Done, (await app.RunsAsync(company, rule.Id))[^1].Status);
        Assert.True((await app.StoredRuleAsync(company, rule.Id)).IsActive);
    }

    [DatabaseFact]
    public async Task Two_deliveries_at_once_make_one_run()
    {
        var company = await app.CompanyAsync("Regeln Gleichzeitig");
        var url = $"https://hooks.test/{Guid.NewGuid():N}";
        var rule = (await app.RuleAsync(company, new RuleInput
        {
            Name = "Doppelt zugestellt",
            EventType = AutomationFactory.NoteSaved,
            Actions = [AutomationFactory.Todo("Punkt zu {title}"), AutomationFactory.Webhook(url)],
        })).Rule;
        var note = await app.NoteAsync(company, "Werft Kranich");
        var envelope = await app.EnvelopeOfAsync(company, note);

        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => app.HandleAsync(company, envelope))));
        await app.SendHooksAsync();

        var run = Assert.Single(await app.RunsAsync(company, rule.Id));
        Assert.Equal((RuleRunStatus.Done, 1), (run.Status, run.Attempts));
        Assert.Single(await app.DeliveriesAsync(company, url));
        Assert.Single(app.Hooks.To(url));
        Assert.Single(await TodosAsync(company));
        Assert.Equal(1, (await app.StoredRuleAsync(company, rule.Id)).RunCount);
    }

    [DatabaseFact]
    public async Task A_run_that_is_stopped_keeps_its_finished_steps()
    {
        // E-14-engine-6: each step is stored as it ends, not in one transaction with the rest
        var company = await app.CompanyAsync("Regeln Abbruch");
        var rule = (await app.RuleAsync(company, new RuleInput
        {
            Name = "Halb fertig",
            EventType = AutomationFactory.NoteSaved,
            Actions = [AutomationFactory.Todo("Punkt zu {title}"), AutomationFactory.ProbeStep()],
        })).Rule;
        var note = await app.NoteAsync(company, "Werft Kranich");
        var envelope = await app.EnvelopeOfAsync(company, note);
        using var stop = new CancellationTokenSource();
        app.Probe.CancelNext(stop);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.HandleAsync(company, envelope, stop.Token));
        var stopped = Assert.Single(await app.RunsAsync(company, rule.Id));
        Assert.Equal(RuleRunStepStatus.Done, Assert.Single(stopped.Steps, s => s.Position == 1).Status);

        var probes = app.Probe.Done;
        await app.HandleAsync(company, envelope);
        var run = Assert.Single(await app.RunsAsync(company, rule.Id));
        Assert.Equal(RuleRunStatus.Done, run.Status);
        Assert.Equal(probes + 1, app.Probe.Done);
        Assert.Single(await TodosAsync(company));
    }

    [DatabaseFact]
    public async Task A_retry_finishes_the_actions_the_run_started_with()
    {
        // E-14-engine-4: a rule changed after a failure: the retry does neither skip an action nor do one twice
        var company = await app.CompanyAsync("Regeln Schnappschuss");
        var subject = "Kunde " + Guid.NewGuid().ToString("N")[..6];
        var saved = await app.RuleAsync(company, new RuleInput
        {
            Name = "Mail und Probe",
            EventType = AutomationFactory.NoteSaved,
            Actions = [AutomationFactory.Mail(subject), AutomationFactory.ProbeStep()],
        });
        app.Probe.Fail = 1;
        await app.NoteAsync(company, "Werft Kranich");
        await app.DeliverAsync();
        Assert.Equal(RuleRunStatus.Failed, Assert.Single(await app.RunsAsync(company, saved.Rule.Id)).Status);

        // the order is turned round
        await app.RuleAsync(company, new RuleInput
        {
            Id = saved.Rule.Id,
            Name = "Probe und Mail",
            EventType = AutomationFactory.NoteSaved,
            Actions = [saved.Rule.Actions[1], saved.Rule.Actions[0]],
            Revision = saved.Rule.Revision,
        });
        var probes = app.Probe.Done;
        app.Clock.Advance(TimeSpan.FromMinutes(2));
        await app.DeliverAsync();

        Assert.Equal(RuleRunStatus.Done, Assert.Single(await app.RunsAsync(company, saved.Rule.Id)).Status);
        Assert.Single(await app.MailsAsync(company), m => m.Subject == subject);
        Assert.Equal(probes + 1, app.Probe.Done);
    }

    [DatabaseFact]
    public async Task A_rule_does_not_run_for_events_before_it_was_made()
    {
        // E-14-engine-8: an event that waits for another handler reaches a rule made later: it is not caught up
        var company = await app.CompanyAsync("Regeln Vorher");
        var first = (await app.RuleAsync(company, new RuleInput { Name = "Scheitert", EventType = AutomationFactory.NoteSaved, Actions = [AutomationFactory.ProbeStep()] })).Rule;
        app.Probe.Fail = 1;
        await app.NoteAsync(company, "Werft Kranich");
        await app.DeliverAsync();
        Assert.Equal(RuleRunStatus.Failed, Assert.Single(await app.RunsAsync(company, first.Id)).Status);

        app.Clock.Advance(TimeSpan.FromSeconds(1));
        var second = (await app.RuleAsync(company, AutomationFactory.TodoRule("Danach"))).Rule;
        app.Clock.Advance(TimeSpan.FromMinutes(2));
        await app.DeliverAsync();
        Assert.Equal(RuleRunStatus.Done, Assert.Single(await app.RunsAsync(company, first.Id)).Status);
        Assert.Empty(await app.RunsAsync(company, second.Id));
        Assert.Empty(await TodosAsync(company));
    }

    [DatabaseFact]
    public async Task A_module_that_is_off_runs_nothing_and_catches_nothing_up()
    {
        var company = await app.CompanyAsync("Regeln Modul aus");
        var rule = (await app.RuleAsync(company, AutomationFactory.TodoRule("Ruht"))).Rule;
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Automation));

        await app.NoteAsync(company, "Werft Kranich");
        await app.DeliverAsync();
        var admin = app.ClientAs(TestActors.Admin(company.Id));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await admin.GetAsync(new Uri("/automation", UriKind.Relative))).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await admin.GetAsync(new Uri("/api/apps/v1/automation/rules", UriKind.Relative))).StatusCode);

        // an event of the time it was off that is not delivered yet: switched on, it is not caught up either (E-14-engine-8)
        await app.NoteAsync(company, "Werft Reiher");
        app.Clock.Advance(TimeSpan.FromSeconds(1));
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Automation, withRequirements: true));
        await app.DeliverAsync();
        Assert.Empty(await app.RunsAsync(company, rule.Id));
        Assert.Empty(await TodosAsync(company));
        var rules = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().ListAsync(new RuleQuery()));
        Assert.Equal(rule.Id, Assert.Single(rules.Items).Id);

        // and runs again from now on
        await app.NoteAsync(company, "Werft Kormoran");
        await app.DeliverAsync();
        Assert.Single(await app.RunsAsync(company, rule.Id));
    }

    [DatabaseFact]
    public async Task Finished_runs_are_removed_after_their_time_and_failed_ones_lose_their_event()
    {
        // E-14-engine-11, E-14-security-11: no event is kept without end, and none of a deleted rule
        var company = await app.CompanyAsync("Regeln Aufr\u00e4umen");
        var done = (await app.RuleAsync(company, AutomationFactory.TodoRule("Alt"))).Rule;
        var living = (await app.RuleAsync(company, new RuleInput { Name = "Scheitert lebend", EventType = AutomationFactory.NoteSaved, Actions = [AutomationFactory.ProbeStep()] })).Rule;
        var gone = (await app.RuleAsync(company, new RuleInput { Name = "Scheitert und weg", EventType = AutomationFactory.NoteSaved, Actions = [AutomationFactory.ProbeStep()] })).Rule;
        app.Probe.Fail = 2;
        await app.NoteAsync(company, "Werft Kranich");
        await app.Dispatcher.DispatchOnceAsync();
        Assert.Equal(RuleRunStatus.Failed, Assert.Single(await app.RunsAsync(company, living.Id)).Status);
        Assert.Equal(RuleRunStatus.Failed, Assert.Single(await app.RunsAsync(company, gone.Id)).Status);
        app.Probe.Fail = 0;

        // a deleted rule: the events of its runs go at once
        var stored = await app.StoredRuleAsync(company, gone.Id);
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().DeleteAsync(gone.Id, stored.Revision));
        Assert.Null(Assert.Single(await app.RunsAsync(company, gone.Id)).Envelope);

        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().SetActiveAsync(living.Id, false));
        app.Clock.Advance(TimeSpan.FromDays(AutomationModule.DefaultKeepRunsDays + 1));
        await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<RunCleanup>().RunAsync(CancellationToken.None));
        Assert.Empty(await app.RunsAsync(company, done.Id));
        Assert.Empty(await app.RunsAsync(company, gone.Id));
        var kept = Assert.Single(await app.RunsAsync(company, living.Id));
        Assert.Null(kept.Envelope);
        var retry = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleRunService>().RetryAsync(kept.AppId)));
        Assert.Equal(("not_found", "automation.Error.EventGone"), (retry.Code, retry.TextKey));
    }

    [DatabaseFact]
    public async Task A_dry_run_works_the_rule_out_without_doing_anything()
    {
        var company = await app.CompanyAsync("Regeln Probelauf");
        var input = AutomationFactory.TodoRule("Probe", new ConditionDto("title", ConditionOperator.Equals, "text"));
        var sample = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().DryRunAsync(input));
        Assert.True(sample.Matches);
        Assert.Null(sample.EventId);
        Assert.Equal("text", sample.Fields["title"]);
        Assert.Equal("Titel", Assert.Single(sample.Conditions).FieldLabel);
        Assert.Contains("Anruf zu text", Assert.Single(sample.Steps).Summary, StringComparison.Ordinal);

        // against a real event the rules ran for
        var rule = (await app.RuleAsync(company, AutomationFactory.TodoRule("Echt"))).Rule;
        await app.NoteAsync(company, "Werft Kranich");
        await app.DeliverAsync();
        var recent = Assert.Single(await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().RecentEventsAsync(AutomationFactory.NoteSaved)));
        Assert.Equal("Werft Kranich", recent.Summary);
        var real = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().DryRunAsync(input, recent.EventId));
        Assert.False(real.Matches);
        Assert.Equal("Werft Kranich", Assert.Single(real.Conditions).Actual);
        Assert.Single(await TodosAsync(company));
        Assert.Single(await app.RunsAsync(company, rule.Id));
    }

    [DatabaseFact]
    public async Task The_events_of_the_staff_are_triggers_with_their_status()
    {
        var company = await app.CompanyAsync("Regeln Personal");
        var admin = TestActors.Admin(company.Id);

        // the staff (an extension) is off: its events are no triggers; on: they are, with the field "status"
        Assert.DoesNotContain(await app.AsAsync(admin, sp => sp.GetRequiredService<RuleService>().TriggersAsync()), t => t.Module == ModuleIds.Staff);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Staff, withRequirements: true));
        var triggers = await app.AsAsync(admin, sp => sp.GetRequiredService<RuleService>().TriggersAsync());
        var decided = Assert.Single(triggers, t => t.Type == MatBiz.Staff.StaffModule.AbsenceDecidedEvent);
        Assert.Contains(decided.Fields, f => f.Name == "status" && f.Label == "Zustand");
        Assert.Contains(triggers, t => t.Type == MatBiz.Staff.StaffModule.AbsenceRequestedEvent);

        var rule = (await app.RuleAsync(company, new RuleInput
        {
            Name = "Urlaub genehmigt",
            EventType = MatBiz.Staff.StaffModule.AbsenceDecidedEvent,
            Conditions = [new ConditionDto("status", ConditionOperator.Equals, "approved")],
            Actions = [AutomationFactory.Todo("Vertretung f\u00fcr {name} ab {fromDate} planen")],
        })).Rule;

        await app.HandleAsync(company, Absence(company, MatBiz.Domain.Staff.AbsenceStatus.Rejected));
        await app.HandleAsync(company, Absence(company, MatBiz.Domain.Staff.AbsenceStatus.Approved));
        Assert.Equal([RuleRunStatus.Skipped, RuleRunStatus.Done], (await app.RunsAsync(company, rule.Id)).Select(r => r.Status));
        var todo = Assert.Single(await TodosAsync(company));
        Assert.Equal("Vertretung f\u00fcr Lena Brandt ab 2026-07-06 planen", todo.Title);
        Assert.Equal(MatBiz.Staff.StaffModule.AbsenceType, todo.Record?.Type);
    }

    [DatabaseFact]
    public async Task A_point_of_a_rule_needs_the_right_of_its_record()
    {
        // E-14-engine-3, E-14-security-2: the point carries the right of the absence; the person it is given to sees it as well
        var company = await app.CompanyAsync("Regeln Sichtbar");
        var admin = TestActors.Admin(company.Id);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Staff, withRequirements: true));
        var deputy = await app.CreatePersonAsync(company.Id);
        await app.RuleAsync(company, new RuleInput
        {
            Name = "Vertretung",
            EventType = MatBiz.Staff.StaffModule.AbsenceDecidedEvent,
            Actions =
            [
                new ActionDto(TodoAction.ActionId, new Dictionary<string, string>
                {
                    ["title"] = "Vertretung f\u00fcr {name}",
                    ["assignee"] = deputy.PersonId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                }),
            ],
        });
        await app.HandleAsync(company, Absence(company, MatBiz.Domain.Staff.AbsenceStatus.Approved));

        var stranger = await VisibleAsync(TestActors.Person(company.Id, SampleModule.NotesRead, "staff.self"));
        var assigned = await VisibleAsync(TestActors.Person(company.Id) with { PersonId = deputy.PersonId });
        var reader = await VisibleAsync(TestActors.Person(company.Id, MatBiz.Staff.StaffModule.Read));
        Assert.Empty(stranger);
        Assert.Single(assigned);
        Assert.Single(reader);

        async Task<IReadOnlyList<TodoDto>> VisibleAsync(MatBiz.Kernel.Hosting.BizActor actor) => [.. (await app.AsAsync(actor, sp =>
            sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery(State: null)))).Items.Where(t => t.Module == ModuleIds.Automation)];
    }

    [DatabaseFact]
    public async Task A_rule_closes_only_tasks_of_rules()
    {
        // E-14-engine-10, E-14-security-3: "Aufgabe schliessen" ticks off, as a person would, the task a rule added under the same key; never a
        // task of another module, whatever the key renders to
        var company = await app.CompanyAsync("Regeln Schliessen");
        var admin = TestActors.Admin(company.Id);
        var note = await app.NoteAsync(company, "Ohne Text", body: string.Empty);
        var refresher = app.Services.GetRequiredService<TodoRefresher>();
        await refresher.RefreshAsync(company.Id);
        Assert.Equal(TodoState.Open, (await SamplePointAsync()).State);

        await app.RuleAsync(company, new RuleInput
        {
            Name = "Anruf anlegen",
            EventType = AutomationFactory.NoteSaved,
            Conditions = [new ConditionDto("title", ConditionOperator.Contains, "anrufen")],
            Actions = [new ActionDto(TodoAction.ActionId, new Dictionary<string, string> { ["title"] = "Anruf zu {title}", ["key"] = "anruf:{id}" })],
        });
        await app.RuleAsync(company, new RuleInput
        {
            Name = "Anruf erledigt",
            EventType = AutomationFactory.NoteSaved,
            Conditions = [new ConditionDto("title", ConditionOperator.Contains, "erledigt")],
            Actions =
            [
                new ActionDto(TodoCloseAction.ActionId, new Dictionary<string, string> { ["key"] = "anruf:{id}" }),
                new ActionDto(TodoCloseAction.ActionId, new Dictionary<string, string> { ["key"] = "sample.note.empty:{id}" }),
            ],
        });

        await SaveAsync("Werft anrufen");
        Assert.Equal(TodoState.Open, Assert.Single(await TodosAsync(company)).State);
        await SaveAsync("Werft erledigt");
        await refresher.RefreshAsync(company.Id);
        var closed = Assert.Single(await TodosAsync(company));
        Assert.Equal((TodoState.Done, TodoClosedBy.Person), (closed.State, closed.ClosedBy));

        // the task of the sample module stays open: its module closes it
        Assert.Equal(TodoState.Open, (await SamplePointAsync()).State);

        // the next event of the first rule does not bring the closed task back
        await SaveAsync("Werft wieder anrufen");
        Assert.Equal(TodoState.Done, Assert.Single(await TodosAsync(company)).State);

        async Task SaveAsync(string title)
        {
            await app.AsAsync(admin, async sp => await sp.GetRequiredService<SampleService>().SaveAsync(new MatBiz.Contracts.Sample.SampleNoteInput(note, title, string.Empty), null));
            await app.DeliverAsync();
        }

        async Task<TodoDto> SamplePointAsync() => (await app.AsAsync(admin, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery(State: null))))
            .Items.Single(t => t.Key == SampleTodos.KeyOf(note));
    }

    [DatabaseFact]
    public async Task A_webhook_that_is_given_up_fails_its_run()
    {
        // E-14-recheck-1: the end of the call comes back to the run; the rule shows the error, automation.rule.failed goes out once, and a retry
        // queues the call again, to the address and with the secret the rule has now
        var company = await app.CompanyAsync("Regeln Aufgegeben");
        var admin = TestActors.Admin(company.Id);
        var wrong = $"https://hooks.test/{Guid.NewGuid():N}/falsch";
        var right = $"https://hooks.test/{Guid.NewGuid():N}/richtig";
        app.Hooks.Statuses[wrong] = System.Net.HttpStatusCode.NotFound;
        var saved = await app.RuleAsync(company, new RuleInput { Name = "Tippfehler", EventType = AutomationFactory.NoteSaved, Actions = [AutomationFactory.Webhook(wrong)] });
        var secret = Assert.Single(saved.Secrets).Secret;
        await app.NoteAsync(company, "Werft Kranich");
        await app.DeliverAsync();
        for (var attempt = 0; attempt <= MatBiz.Kernel.Events.WebhookSender.Pauses.Count; attempt++)
        {
            await app.SendHooksAsync();
            if (attempt < MatBiz.Kernel.Events.WebhookSender.Pauses.Count)
            {
                app.Clock.Advance(MatBiz.Kernel.Events.WebhookSender.Pauses[attempt] + TimeSpan.FromSeconds(1));
            }
        }

        Assert.Equal(MatBiz.Kernel.Events.WebhookSender.Pauses.Count + 1, app.Hooks.To(wrong).Count);
        var run = Assert.Single(await app.RunsAsync(company, saved.Rule.Id));
        Assert.Equal(RuleRunStatus.Failed, run.Status);
        Assert.Equal(RuleRunStepStatus.Failed, Assert.Single(run.Steps).Status);
        Assert.Contains("HTTP 404", (await app.StoredRuleAsync(company, saved.Rule.Id)).LastError, StringComparison.Ordinal);
        Assert.Equal(1, await app.FailedEventsAsync(company));
        var shown = await app.AsAsync(admin, sp => sp.GetRequiredService<RuleRunService>().FindAsync(run.AppId));
        Assert.True(shown!.CanRetry);

        // the address is corrected; the retry sends once more, to the new address, signed with the secret of the rule
        var rule = (await app.AsAsync(admin, sp => sp.GetRequiredService<RuleService>().FindAsync(saved.Rule.Id)))!;
        await app.RuleAsync(company, new RuleInput
        {
            Id = rule.Id,
            Name = rule.Name,
            EventType = rule.EventType,
            Actions = [rule.Actions[0] with { Parameters = new Dictionary<string, string> { ["url"] = right } }],
            Revision = rule.Revision,
        });
        await app.AsAsync(admin, sp => sp.GetRequiredService<RuleRunService>().RetryAsync(run.AppId));
        await app.SendHooksAsync();
        var request = Assert.Single(app.Hooks.To(right));
        Assert.True(WebhookSignature.Verify(secret, request.Headers["X-MatBiz-Timestamp"], request.Body, request.Headers["X-MatBiz-Signature"]));
        Assert.Equal(MatBiz.Kernel.Events.WebhookSender.Pauses.Count + 1, app.Hooks.To(wrong).Count);
        Assert.Equal(RuleRunStatus.Done, Assert.Single(await app.RunsAsync(company, saved.Rule.Id)).Status);
        Assert.Null((await app.StoredRuleAsync(company, saved.Rule.Id)).LastError);
        Assert.Equal(1, await app.FailedEventsAsync(company));
    }

    [DatabaseFact]
    public async Task A_rule_that_is_switched_off_sends_nothing_more()
    {
        // E-14-recheck-2: switched off, deleted, given a new address, or its module switched off: the calls that wait end, with their data
        foreach (var how in new[] { "aus", "weg", "Adresse", "Modul" })
        {
            var company = await app.CompanyAsync("Regeln Stopp " + how);
            var admin = TestActors.Admin(company.Id);
            var url = $"https://hooks.test/{Guid.NewGuid():N}";
            var saved = await app.RuleAsync(company, new RuleInput { Name = "Nach draussen", EventType = AutomationFactory.NoteSaved, Actions = [AutomationFactory.Webhook(url)] });
            await app.NoteAsync(company, "Werft Kranich");
            await app.NoteAsync(company, "Werft Reiher");
            await app.DeliverAsync();
            Assert.Equal(2, (await app.DeliveriesAsync(company, url)).Count(d => d.State == DeliveryState.Pending));

            switch (how)
            {
                case "aus":
                    await app.AsAsync(admin, sp => sp.GetRequiredService<RuleService>().SetActiveAsync(saved.Rule.Id, false));
                    break;
                case "weg":
                    await app.AsAsync(admin, async sp => { await sp.GetRequiredService<RuleService>().DeleteAsync(saved.Rule.Id); return true; });
                    break;
                case "Adresse":
                    await app.RuleAsync(company, new RuleInput
                    {
                        Id = saved.Rule.Id,
                        Name = saved.Rule.Name,
                        EventType = saved.Rule.EventType,
                        Actions = [saved.Rule.Actions[0] with { Parameters = new Dictionary<string, string> { ["url"] = url + "/neu" } }],
                        Revision = saved.Rule.Revision,
                    });
                    break;
                default:
                    await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Automation));
                    break;
            }

            await app.SendHooksAsync();
            Assert.Empty(app.Hooks.To(url));
            var ended = await app.DeliveriesAsync(company, url);
            Assert.Equal(2, ended.Count);
            Assert.All(ended, d =>
            {
                Assert.Equal(DeliveryState.Failed, d.State);
                Assert.Null(d.SecretProtected);
                Assert.DoesNotContain("Werft", d.Payload, StringComparison.Ordinal);
            });
        }
    }

    [DatabaseFact]
    public async Task Two_dead_receivers_do_not_stop_a_third_company()
    {
        // E-14-recheck-3: per company the oldest due call of each target, a pause per target after a failure
        var a = await app.CompanyAsync("Regeln Stau A");
        var b = await app.CompanyAsync("Regeln Stau B");
        var c = await app.CompanyAsync("Regeln Stau C");
        var deadA = $"https://dead.test/{Guid.NewGuid():N}";
        var deadB = $"https://dead.test/{Guid.NewGuid():N}";
        var good = $"https://good.test/{Guid.NewGuid():N}";
        app.Hooks.Statuses[deadA] = System.Net.HttpStatusCode.ServiceUnavailable;
        app.Hooks.Statuses[deadB] = System.Net.HttpStatusCode.ServiceUnavailable;
        var gateA = app.Hooks.Hold(deadA);
        var gateB = app.Hooks.Hold(deadB);
        try
        {
            await app.QueueAsync(a, deadA, 12);
            await app.QueueAsync(b, deadB, 12);
            await app.QueueAsync(c, good, 1);

            // the first pass: A and B hang, C is served beside them
            var pass = app.Sender.SendDueAsync();
            for (var i = 0; i < 100 && app.Hooks.To(good).Count == 0; i++)
            {
                await Task.Delay(50);
            }

            Assert.Single(app.Hooks.To(good));
            Assert.False(pass.IsCompleted);
            gateA.SetResult();
            gateB.SetResult();
            await pass;
            Assert.Single(app.Hooks.To(deadA));
            Assert.Single(app.Hooks.To(deadB));

            // the next pass: both rest for their pause, nothing else of theirs is tried
            await app.Sender.SendDueAsync();
            Assert.Single(app.Hooks.To(deadA));
            Assert.Single(app.Hooks.To(deadB));
        }
        finally
        {
            gateA.TrySetResult();
            gateB.TrySetResult();
            app.Hooks.Gates.TryRemove(deadA, out _);
            app.Hooks.Gates.TryRemove(deadB, out _);
        }

        // within one company: a dead address does not hold up a good one queued after it
        var d = await app.CompanyAsync("Regeln Stau D");
        var deadD = $"https://dead.test/{Guid.NewGuid():N}";
        var goodD = $"https://good.test/{Guid.NewGuid():N}";
        app.Hooks.Statuses[deadD] = System.Net.HttpStatusCode.ServiceUnavailable;
        await app.QueueAsync(d, deadD, 12);
        await app.QueueAsync(d, goodD, 1);
        await app.Sender.SendDueAsync();
        Assert.Single(app.Hooks.To(goodD));
        Assert.Single(app.Hooks.To(deadD));
    }

    [DatabaseFact]
    public async Task A_sender_that_is_stopped_keeps_what_it_sent()
    {
        // E-14-engine-6: the result of each call is stored as it comes, so a stop in the middle sends nothing twice
        var company = await app.CompanyAsync("Regeln Senderstopp");
        var first = $"https://hooks.test/{Guid.NewGuid():N}/a";
        var second = $"https://hooks.test/{Guid.NewGuid():N}/b";
        await app.RuleAsync(company, new RuleInput { Name = "Zwei Adressen", EventType = AutomationFactory.NoteSaved, Actions = [AutomationFactory.Webhook(first), AutomationFactory.Webhook(second)] });
        await app.NoteAsync(company, "Werft Kranich");
        await app.DeliverAsync();

        using var stop = new CancellationTokenSource();
        app.Hooks.CancelAt[second] = stop;
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.Sender.SendDueAsync(stop.Token));
        }
        finally
        {
            app.Hooks.CancelAt.TryRemove(second, out _);
        }

        await app.SendHooksAsync();
        Assert.Single(app.Hooks.To(first));
        Assert.Equal(2, app.Hooks.To(second).Count);
        Assert.All(await app.DeliveriesAsync(company, first), d => Assert.Equal(DeliveryState.Delivered, d.State));
    }

    [DatabaseFact]
    public async Task A_run_that_was_cleaned_up_does_not_run_again()
    {
        // E-14-recheck-4: an event older than automation.keepRunsDays starts no run, also when it is delivered again by hand later
        var company = await app.CompanyAsync("Regeln Altes Ereignis");
        var admin = TestActors.Admin(company.Id);
        await app.AsAsync(admin, async sp =>
        {
            var result = await sp.GetRequiredService<SettingsService>().SaveAsync(
                ModuleIds.Automation, SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { [AutomationModule.KeepRunsDays] = "1" }));
            Assert.True(result.Saved, string.Join(", ", result.Errors.Keys));
            return result;
        });
        var url = $"https://hooks.test/{Guid.NewGuid():N}";
        var hook = (await app.RuleAsync(company, new RuleInput { Name = "Nach draussen", EventType = AutomationFactory.NoteSaved, Actions = [AutomationFactory.Webhook(url)] })).Rule;
        await app.RuleAsync(company, new RuleInput { Name = "Scheitert immer", EventType = AutomationFactory.NoteSaved, Actions = [AutomationFactory.ProbeStep()] });
        app.Probe.Fail = 1000;
        try
        {
            // the delivery tries the event eight times and gives it up; the webhook went out once
            var note = await app.NoteAsync(company, "Werft Kranich");
            for (var i = 0; i < MatBiz.Kernel.Events.EventDispatcher.MaxAttempts; i++)
            {
                await app.Dispatcher.DispatchOnceAsync();
                await app.SendHooksAsync();
                app.Clock.Advance(TimeSpan.FromHours(1));
            }

            Assert.Single(app.Hooks.To(url));
            var eventId = (await app.EnvelopeOfAsync(company, note)).Id;

            // 15 days later the run and the delivery are gone; the event is delivered again by hand
            app.Clock.Advance(TimeSpan.FromDays(15));
            await app.AsAsync(TestActors.System(company.Id), async sp => { await sp.GetRequiredService<RunCleanup>().RunAsync(CancellationToken.None); return true; });
            await app.Services.GetRequiredService<MatBiz.Kernel.Events.EventCleanup>().RunAsync();
            Assert.Empty(await app.RunsAsync(company, hook.Id));
            Assert.Empty(await app.DeliveriesAsync(company, url));
            await app.AsAsync(admin, async sp => { await sp.GetRequiredService<MatBiz.Kernel.Events.EventLogService>().RetryAsync(ModuleIds.Sample, eventId); return true; });
            await app.DeliverAsync();
            await app.SendHooksAsync();

            Assert.Single(app.Hooks.To(url));
            Assert.Empty(await app.RunsAsync(company, hook.Id));
        }
        finally
        {
            app.Probe.Fail = 0;
        }
    }

    [DatabaseFact]
    public async Task A_recipient_names_only_fields_the_event_has()
    {
        // E-14-security-12
        var company = await app.CompanyAsync("Regeln Empf\u00e4nger");
        var error = await Assert.ThrowsAsync<BizException>(() => app.RuleAsync(company, new RuleInput
        {
            Name = "Mail an {email}",
            EventType = AutomationFactory.NoteSaved,
            Actions = [AutomationFactory.Mail("Neu", "{email}")],
        }));
        Assert.Equal(("invalid", "Actions[0].to"), (error.Code, error.Field));
        await app.RuleAsync(company, new RuleInput { Name = "Mail an {title}", EventType = AutomationFactory.NoteSaved, Actions = [AutomationFactory.Mail("Neu", "{title}")] });
    }

    private EventEnvelope Absence(TestCompany company, MatBiz.Domain.Staff.AbsenceStatus status) => app.Envelope(
        company,
        MatBiz.Staff.StaffModule.AbsenceDecidedEvent,
        ModuleIds.Staff,
        new MatBiz.Contracts.Staff.AbsenceEvent(Guid.CreateVersion7(), Guid.CreateVersion7(), "Lena Brandt", null, new DateOnly(2026, 7, 6), new DateOnly(2026, 7, 10), 5m, status));

    private Task<IReadOnlyList<TodoDto>> TodosAsync(TestCompany company) => app.AsAsync(TestActors.Admin(company.Id), async sp =>
        (IReadOnlyList<TodoDto>)[.. (await sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery(State: null))).Items.Where(t => t.Module == ModuleIds.Automation)]);
}
