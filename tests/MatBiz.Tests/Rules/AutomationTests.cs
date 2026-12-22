using System.Text.Json;
using MatBiz.Automation;
using MatBiz.Automation.Business;
using MatBiz.Automation.Data;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Automation;
using MatBiz.Domain.Events;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Todos;
using MatBiz.Sample;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Rules;

/// <summary>The rules against PostgreSQL: one run per rule and event, conditions, retries of what is missing, webhooks, no loops, the brake.</summary>
[Collection(AutomationCollection.Name)]
public sealed class AutomationTests(AutomationFactory app)
{
    [DatabaseFact]
    public async Task A_rule_turns_an_event_of_another_module_into_one_todo()
    {
        var company = await app.CompanyAsync("Regeln Punkt");
        var rule = (await app.RuleAsync(company, AutomationFactory.TodoRule("Begr\u00fc\u00dfungsanruf"))).Rule;
        var note = await app.NoteAsync(company, "Werft Kranich");
        await app.DeliverAsync();

        var todos = await TodosAsync(company);
        var todo = Assert.Single(todos);
        Assert.Equal("Anruf zu Werft Kranich", todo.Title);
        Assert.Equal(new RecordRef(SampleModule.NoteType, note), todo.Record);
        Assert.Equal(new DateOnly(2026, 6, 18), todo.DueDate);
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
            Actions =
            [
                AutomationFactory.Todo("Pr\u00fcfen: {title}"),
                new ActionDto(MailAction.ActionId, new Dictionary<string, string> { ["to"] = "buero@example.test", ["subject"] = subject, ["body"] = "Notiz {title}" }),
            ],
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
        var mails = await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<KernelDbContext>().Set<MatBiz.Kernel.Mail.MailDelivery>().AsNoTracking()
            .Where(m => m.Subject == subject).ToListAsync());
        Assert.Single(mails);
        Assert.Null((await app.StoredRuleAsync(company, rule.Id)).LastError);
    }

    [DatabaseFact]
    public async Task A_webhook_action_is_signed_and_sent_once()
    {
        var company = await app.CompanyAsync("Regeln Webhook");
        var url = $"https://hooks.test/{Guid.NewGuid():N}";
        var saved = await app.RuleAsync(company, new RuleInput
        {
            Name = "An das Lager",
            EventType = AutomationFactory.NoteSaved,
            Actions = [new ActionDto(WebhookAction.ActionId, new Dictionary<string, string> { ["url"] = url })],
        });
        var secret = Assert.Single(saved.Secrets).Secret;
        Assert.StartsWith(WebhookSignature.SecretPrefix, secret, StringComparison.Ordinal);

        var note = await app.NoteAsync(company, "Werft Kranich");
        await app.DeliverAsync();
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
        Assert.Single(app.Hooks.To(url));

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

        // a receiver that fails: the step fails, the delivery tries again
        app.Hooks.Failures = 1;
        await app.NoteAsync(company, "Werft Reiher");
        await app.DeliverAsync();
        var runs = await app.RunsAsync(company, saved.Rule.Id);
        Assert.Equal(RuleRunStatus.Failed, runs[^1].Status);
        app.Clock.Advance(TimeSpan.FromMinutes(2));
        await app.DeliverAsync();
        Assert.Equal(RuleRunStatus.Done, (await app.RunsAsync(company, saved.Rule.Id))[^1].Status);
        Assert.Equal(3, app.Hooks.To(url).Count);
    }

    [DatabaseFact]
    public async Task Rules_never_trigger_themselves()
    {
        var company = await app.CompanyAsync("Regeln Schleife");
        var first = (await app.RuleAsync(company, AutomationFactory.TodoRule("Notiz zu Punkt"))).Rule;
        var second = (await app.RuleAsync(company, new RuleInput
        {
            Name = "Punkt zu Punkt",
            EventType = TodoEvents.Created,
            Actions = [AutomationFactory.Todo("Noch ein Punkt zu {title}")],
        })).Rule;

        await app.NoteAsync(company, "Werft Kranich");
        await app.DeliverAsync();
        await app.DeliverAsync();
        Assert.Single(await app.RunsAsync(company, first.Id));
        Assert.Empty(await app.RunsAsync(company, second.Id));
        Assert.Equal("Anruf zu Werft Kranich", Assert.Single(await TodosAsync(company)).Title);

        // a point a person makes is an event like any other: the second rule runs for it, once, and its own point starts nothing
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ITodos>().CreateAsync(new TodoInput("Von Hand")));
        await app.DeliverAsync();
        await app.DeliverAsync();
        Assert.Single(await app.RunsAsync(company, second.Id));
        Assert.Equal(2, (await TodosAsync(company)).Count);

        // the automation's own events cannot be chosen
        var error = await Assert.ThrowsAsync<MatBiz.Contracts.BizException>(() => app.RuleAsync(company, new RuleInput
        {
            Name = "Fehler zu Fehler",
            EventType = AutomationEvents.Failed,
            Actions = [AutomationFactory.Todo("x")],
        }));
        Assert.Equal("invalid_trigger", error.Code);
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

        // switched on again: the pause ends and its point is closed
        var on = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().SetActiveAsync(rule.Id, true));
        Assert.Null(on.PausedReason);
        var after = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery(State: null)));
        Assert.Equal(TodoState.Done, after.Items.Single(t => t.Key == RuleEngine.PausedKey(rule.Id)).State);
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
            Actions = [AutomationFactory.Todo("Punkt zu {title}"), new ActionDto(WebhookAction.ActionId, new Dictionary<string, string> { ["url"] = url })],
        })).Rule;
        var note = await app.NoteAsync(company, "Werft Kranich");
        var envelope = await app.EnvelopeOfAsync(company, note);

        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => app.HandleAsync(company, envelope))));

        var run = Assert.Single(await app.RunsAsync(company, rule.Id));
        Assert.Equal((RuleRunStatus.Done, 1), (run.Status, run.Attempts));
        Assert.Single(app.Hooks.To(url));
        Assert.Single(await TodosAsync(company));
        Assert.Equal(1, (await app.StoredRuleAsync(company, rule.Id)).RunCount);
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

        // on again: the rule and its (empty) protocol are back, and nothing of the time it was off is caught up
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Automation, withRequirements: true));
        await app.DeliverAsync();
        Assert.Empty(await app.RunsAsync(company, rule.Id));
        Assert.Empty(await TodosAsync(company));
        var rules = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().ListAsync(new RuleQuery()));
        Assert.Equal(rule.Id, Assert.Single(rules.Items).Id);

        // and runs again from now on
        await app.NoteAsync(company, "Werft Reiher");
        await app.DeliverAsync();
        Assert.Single(await app.RunsAsync(company, rule.Id));
    }

    [DatabaseFact]
    public async Task Finished_runs_are_removed_after_their_time_and_failed_ones_stay()
    {
        var company = await app.CompanyAsync("Regeln Aufr\u00e4umen");
        var rule = (await app.RuleAsync(company, AutomationFactory.TodoRule("Alt"))).Rule;
        await app.NoteAsync(company, "Werft Kranich");
        await app.DeliverAsync();
        Assert.Single(await app.RunsAsync(company, rule.Id));

        app.Clock.Advance(TimeSpan.FromDays(AutomationModule.DefaultKeepRunsDays + 1));
        await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<RunCleanup>().RunAsync(CancellationToken.None));
        Assert.Empty(await app.RunsAsync(company, rule.Id));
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
        Assert.Contains(decided.Fields, f => f.Name == "status");
        Assert.Contains(triggers, t => t.Type == MatBiz.Staff.StaffModule.AbsenceRequestedEvent);

        var rule = (await app.RuleAsync(company, new RuleInput
        {
            Name = "Urlaub genehmigt",
            EventType = MatBiz.Staff.StaffModule.AbsenceDecidedEvent,
            Conditions = [new ConditionDto("status", ConditionOperator.Equals, "approved")],
            Actions = [AutomationFactory.Todo("Vertretung f\u00fcr {name} ab {fromDate} planen")],
        })).Rule;

        // an absence decided as the staff publishes it: the status is text, the record is the absence
        async Task DecideAsync(MatBiz.Domain.Staff.AbsenceStatus status)
        {
            var absence = Guid.CreateVersion7();
            var payload = new MatBiz.Contracts.Staff.AbsenceEvent(absence, Guid.CreateVersion7(), "Lena Brandt", null, new DateOnly(2026, 7, 6), new DateOnly(2026, 7, 10), 5m, status);
            var envelope = new MatBiz.Contracts.Events.EventEnvelope(
                Guid.CreateVersion7(), MatBiz.Staff.StaffModule.AbsenceDecidedEvent, 1, app.Clock.GetUtcNow().UtcDateTime, company.AppId, null, ModuleIds.Staff, null,
                JsonSerializer.SerializeToElement(payload, MatBiz.Contracts.BizJson.Options));
            await app.HandleAsync(company, envelope);
        }

        await DecideAsync(MatBiz.Domain.Staff.AbsenceStatus.Rejected);
        await DecideAsync(MatBiz.Domain.Staff.AbsenceStatus.Approved);
        Assert.Equal([RuleRunStatus.Skipped, RuleRunStatus.Done], (await app.RunsAsync(company, rule.Id)).Select(r => r.Status));
        var todo = Assert.Single(await TodosAsync(company));
        Assert.Equal("Vertretung f\u00fcr Lena Brandt ab 2026-07-06 planen", todo.Title);
        Assert.Equal(MatBiz.Staff.StaffModule.AbsenceType, todo.Record?.Type);
    }

    private Task<IReadOnlyList<TodoDto>> TodosAsync(TestCompany company) => app.AsAsync(TestActors.Admin(company.Id), async sp =>
        (IReadOnlyList<TodoDto>)[.. (await sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery(State: null))).Items.Where(t => t.Module == ModuleIds.Automation)]);
}
