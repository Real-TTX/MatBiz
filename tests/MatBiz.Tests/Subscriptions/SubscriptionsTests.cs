using MatBill.Domain.Billing;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Data;
using MatBiz.Subscriptions.Business;
using MatBiz.Tests.Notifications;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Subscriptions;

/// <summary>What a subscription does on its dates (E-04): one invoice per date, whatever runs at once, stops, fails or jumps.</summary>
[Collection(SubscriptionsCollection.Name)]
public sealed class SubscriptionsTests(SubscriptionsFactory app)
{
    private static DateOnly Day(int month, int day, int year = 2026) => new(year, month, day);

    [DatabaseFact]
    public async Task A_date_in_a_month_closed_meanwhile_is_invoiced_today_for_its_own_period()
    {
        var may = new DateOnly(2026, 5, 1);
        var company = await app.SubscriptionCompanyAsync(may);
        var admin = TestActors.Admin(company);
        await app.StartedAsync(admin);
        await app.IssueAsync(admin, await app.DocsAsync(admin, async d => await d.CreateAsync(InvoicingDocuments.Invoice, await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin), InvoicingFactory.Line("Anderes", 1m, 10m)) with { DocumentDate = may, SupplyDate = may })));
        app.GoTo(new DateOnly(2026, 6, 15));
        await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Tax.Business.PeriodLockService>().LockAsync(new Contracts.Tax.PeriodLockInput(2026, 5)));
        await app.PassAsync(company);
        var made = (await app.InvoicesAsync(admin)).Where(i => i.Lines[0].Name == "Wartung").OrderBy(i => i.SupplyDate).ToList();
        Assert.Equal(
            [(new DateOnly(2026, 6, 15), may, new DateOnly(2026, 5, 31)), (new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30))],
            made.Select(i => (i.DocumentDate!.Value, i.SupplyDate!.Value, i.SupplyDateTo!.Value)));
        Assert.All(made, i => Assert.NotNull(i.Number));
    }

    [DatabaseFact]
    public async Task A_due_series_makes_an_issued_invoice_and_moves_on_and_its_template_changes_only_what_comes_next()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin);
        var made = await app.StartedAsync(admin, contact: contact);
        Assert.Equal((SubscriptionStatus.Active, Today, 200m, 238m, 200m), (made.Status, made.NextRunDate, made.NetAmount, made.GrossAmount, made.MonthlyAmount));

        Assert.Equal(1, await app.PassAsync(company));
        Assert.Equal(0, await app.PassAsync(company));
        var first = Assert.Single(await app.InvoicesAsync(admin));
        Assert.Equal((InvoiceStates.Issued, Today, Today, Day(7, 14), Day(6, 29)), (first.State, first.DocumentDate, first.SupplyDate, first.SupplyDateTo, first.DueDate));
        Assert.Equal((238m, contact, "Wartungsvertrag \u00b7 15.06.2026 bis 14.07.2026"), (first.Totals.Gross, first.ContactId, first.Subject));
        Assert.EndsWith("0001", first.Number, StringComparison.Ordinal);
        Assert.NotEqual(made.Lines[0].Id, first.Lines[0].Id);

        var run = Assert.Single(await app.RunsAsync(admin, made.Id));
        Assert.Equal((SubscriptionRunStatus.Created, Today, first.Id, first.Number, false), (run.Status, run.ScheduledDate, run.DocumentId, run.DocumentNumber, run.IsManual));
        var stored = await app.StoredAsync(admin, made.Id);
        Assert.Equal((Day(7, 15), 1), (stored.NextRunDate, stored.CreatedCount));
        Assert.Contains("14.07.2026", await app.PaperAsync(admin, first.Id), StringComparison.Ordinal);

        // the template and the customer change: the invoice that is there stays, the next one has both
        var line = stored.Lines[0];
        await app.SubsAsync(admin, s => s.ChangeLineAsync(made.Id, stored.Revision, new LineChange(LineChangeKind.Change, line.Id, Line("Wartung Plus", 1m, 500m))));
        await app.MoveCustomerAsync(admin, contact, "Neuer Wall 1");
        app.GoTo(Day(7, 15));
        Assert.Equal(1, await app.PassAsync(company));
        var both = await app.InvoicesAsync(admin);
        Assert.Equal([238m, 595m], both.Select(i => i.Totals.Gross));
        Assert.Equal(["Elbchaussee 211", "Neuer Wall 1"], both.Select(i => i.BillingAddress?.Street));
        Assert.Equal((Day(8, 15), 2, 500m), await NextAsync(admin, made.Id));

        // two dates went by while nothing ran: each one has its own invoice with its own date
        app.GoTo(Day(9, 20));
        Assert.Equal(2, await app.PassAsync(company));
        Assert.Equal([Day(6, 15), Day(7, 15), Day(8, 15), Day(9, 15)], (await app.InvoicesAsync(admin)).Select(i => i.DocumentDate));
        Assert.Equal(4, (await app.TellsAsync(company)).Count(e => e.Type == SubscriptionsEvents.RunCreated));
    }

    [DatabaseFact]
    public async Task A_series_that_cannot_make_its_invoice_records_the_problem_notifies_and_waits()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var place = new TestCompany(company, Guid.Empty, string.Empty);
        var watcher = await app.ActorAsync(await app.CreatePersonAsync(company, "staff"), place);
        await app.NotificationsAsync(watcher, n => n.SetSubscriptionsAsync([SubscriptionsEvents.RunFailed]));
        var contact = await app.CustomerAsync(admin); // has no address for mails
        var made = await app.StartedAsync(admin, s => s with { AutoSend = true }, contact);
        var healthy = await app.StartedAsync(admin, s => s with { Name = "Gesund" });

        // the other one still gets its invoice
        Assert.Equal(1, await app.PassAsync(company));
        Assert.Equal((Day(7, 15), 1, 200m), await NextAsync(admin, healthy.Id));
        var failed = await app.StoredAsync(admin, made.Id);
        Assert.Equal((Today, 1, app.Clock.GetUtcNow().UtcDateTime.AddMinutes(15)), (failed.NextRunDate, failed.FailedAttempts, failed.RetryAfter));
        Assert.Contains("E-Mail", failed.LastError, StringComparison.Ordinal);
        var run = Assert.Single(await app.RunsAsync(admin, made.Id));
        Assert.Equal((SubscriptionRunStatus.Failed, null, failed.LastError), (run.Status, run.DocumentId, run.Message));

        await app.DispatchAsync();
        var told = Assert.Single((await app.NotificationsAsync(watcher, n => n.ListAsync(new Contracts.Notifications.NotificationQuery()))).Items);
        Assert.StartsWith("Wartung: ", told.Body, StringComparison.Ordinal);
        Assert.Equal((SubscriptionsNames.RunRecord, run.Id), (told.Record?.Type, told.Record?.Id));

        // again after 15, 30, 60 and 120 minutes, then it waits for a person
        Assert.Equal(0, await app.PassAsync(company));
        Assert.Equal(1, (await app.StoredAsync(admin, made.Id)).FailedAttempts);
        foreach (var (minutes, attempts) in new[] { (15, 2), (30, 3), (60, 4), (120, 5) })
        {
            app.Clock.Advance(TimeSpan.FromMinutes(minutes) - TimeSpan.FromSeconds(1));
            await app.PassAsync(company);
            Assert.Equal(attempts - 1, (await app.StoredAsync(admin, made.Id)).FailedAttempts);
            app.Clock.Advance(TimeSpan.FromSeconds(1));
            await app.PassAsync(company);
            Assert.Equal(attempts, (await app.StoredAsync(admin, made.Id)).FailedAttempts);
        }

        app.Clock.Advance(TimeSpan.FromHours(9));
        await app.PassAsync(company);
        Assert.Equal(5, (await app.RunsAsync(admin, made.Id)).Count);
        Assert.Single(await app.InvoicesAsync(admin));
        Assert.Equal(1, (await app.SubsAsync(admin, s => s.SummaryAsync())).Failed);

        // a person without success: written down, not counted; then the address is there and "Erneut ausfuehren" makes the invoice of the same date
        var still = await app.RunnerAsync(admin, r => r.RunAsync(made.Id));
        Assert.Equal((null, failed.LastError), (still.DocumentId, still.Error));
        Assert.Equal((5, true), ((await app.StoredAsync(admin, made.Id)).FailedAttempts, (await app.RunsAsync(admin, made.Id))[0].IsManual));
        await app.MoveCustomerAsync(admin, contact, "Elbchaussee 211", "abo-" + company + "@example.com");
        var result = await app.RunnerAsync(admin, r => r.RunAsync(made.Id));
        Assert.Null(result.Error);
        Assert.Equal(Today, (await app.GetAsync(admin, result.DocumentId!.Value)).DocumentDate);
        var done = await app.StoredAsync(admin, made.Id);
        Assert.Equal((null, 0, null, Day(7, 15)), (done.LastError, done.FailedAttempts, done.RetryAfter, done.NextRunDate));
    }

    [DatabaseFact]
    public async Task An_issue_that_breaks_leaves_neither_a_draft_nor_a_gap_in_the_numbers()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin);

        // it breaks inside the issue: the draft was written and the number taken by then
        app.Probe.FailingIssue[company] = InvoicingDocuments.Invoice;
        Assert.Equal(0, await app.PassAsync(company));
        app.Probe.FailingIssue.TryRemove(company, out _);
        Assert.Empty(await app.InvoicesAsync(admin));
        Assert.Equal("Es gab einen unerwarteten Fehler.", (await app.StoredAsync(admin, made.Id)).LastError);

        // the program ends in the middle of the issue: nothing is there, not even a failure
        app.Clock.Advance(TimeSpan.FromMinutes(15));
        app.Probe.IssueDelay[company] = TimeSpan.FromSeconds(30);
        using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.PassAsync(company, stop.Token));
        }

        app.Probe.IssueDelay.TryRemove(company, out _);
        Assert.Empty(await app.InvoicesAsync(admin));
        Assert.Single(await app.RunsAsync(admin, made.Id));

        // it starts again: one invoice, with the first number
        Assert.Equal(1, await app.PassAsync(company));
        Assert.EndsWith("0001", Assert.Single(await app.InvoicesAsync(admin)).Number, StringComparison.Ordinal);
        Assert.Equal((Day(7, 15), 1, 200m), await NextAsync(admin, made.Id));
    }

    [DatabaseFact]
    public async Task Two_runners_at_once_make_one_invoice_per_date()
    {
        var company = await app.SubscriptionCompanyAsync(Day(8, 20));
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin, s => s with { StartDate = Day(8, 20) });
        var second = await app.StartedAsync(admin, s => s with { Name = "Zweites", StartDate = Day(8, 20) });
        app.GoTo(Day(10, 21)); // three dates each: 20 August, September, October
        app.Probe.IssueDelay[company] = TimeSpan.FromMilliseconds(80);
        try
        {
            var passes = Enumerable.Range(0, 4).Select(_ => app.PassAsync(company));
            var clicks = Enumerable.Range(0, 4).Select(_ => app.RunnerAsync(admin, r => r.RunAsync(made.Id, date: Day(8, 20))));
            var counted = Task.WhenAll(passes);
            var answers = await Task.WhenAll(clicks);
            await counted;

            // whoever clicked gets the one invoice of the date, whoever made it
            Assert.Single(answers.Select(a => a.DocumentId).Distinct());
            Assert.All(answers, a => Assert.Null(a.Error));
        }
        finally
        {
            app.Probe.IssueDelay.TryRemove(company, out _);
        }

        await app.PassAsync(company);
        var invoices = await app.InvoicesAsync(admin);
        Assert.Equal(6, invoices.Count);
        Assert.Equal(6, invoices.Select(i => i.Number).Distinct().Count());
        foreach (var id in new[] { made.Id, second.Id })
        {
            var runs = await app.RunsAsync(admin, id);
            Assert.Equal([Day(8, 20), Day(9, 20), Day(10, 20)], runs.Where(r => r.Status == SubscriptionRunStatus.Created).Select(r => r.ScheduledDate).Order());
            Assert.Equal((Day(11, 20), 3, 200m), await NextAsync(admin, id));
        }

        // the same click later: the invoice that is there, no other one; a date that is not the next one is refused
        var again = await app.RunnerAsync(admin, r => r.RunAsync(made.Id, date: Day(8, 20)));
        Assert.True(again.Existing);
        Assert.Equal("subscription_moved", await CodeAsync(() => app.RunnerAsync(admin, r => r.RunAsync(made.Id, date: Day(12, 20)))));
        Assert.Equal(6, (await app.InvoicesAsync(admin)).Count);
    }

    [DatabaseFact]
    public async Task A_clock_that_goes_back_never_makes_a_date_twice()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin);
        await app.PassAsync(company);
        app.GoTo(Day(7, 15));
        await app.PassAsync(company);

        app.GoTo(Day(7, 1));
        Assert.Equal(0, await app.PassAsync(company));

        // not even when somebody pauses it, changes the series or goes on in that time
        await app.SubsAsync(admin, s => s.PauseAsync(made.Id));
        Assert.Equal(Day(8, 15), (await app.SubsAsync(admin, s => s.ResumeAsync(made.Id))).NextRunDate);
        Assert.Equal(Day(8, 15), (await app.SubsAsync(admin, s => s.UpcomingAsync(made.Id, 1)))[0]);

        // a failure whose next try lies far ahead by a clock that was wrong does not wait for that time
        app.GoTo(Day(8, 15));
        app.Probe.FailingIssue[company] = InvoicingDocuments.Invoice;
        app.GoTo(Day(8, 25));
        await app.PassAsync(company);
        app.Probe.FailingIssue.TryRemove(company, out _);
        app.GoTo(Day(8, 15));
        Assert.Equal(1, await app.PassAsync(company));
        Assert.Equal([Day(6, 15), Day(7, 15), Day(8, 15)], (await app.InvoicesAsync(admin)).Select(i => i.DocumentDate));
    }

    [DatabaseFact]
    public async Task A_paused_series_skips_the_dates_of_the_pause()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin);
        await app.PassAsync(company);
        var paused = await app.SubsAsync(admin, s => s.PauseAsync(made.Id));
        Assert.Equal((SubscriptionStatus.Paused, null, 0m), (paused.Status, paused.NextRunDate, paused.MonthlyAmount));
        Assert.Equal("subscription_not_active", await CodeAsync(() => app.RunnerAsync(admin, r => r.RunAsync(made.Id))));

        app.GoTo(Day(9, 1));
        Assert.Equal(0, await app.PassAsync(company));
        Assert.Equal(Day(9, 15), (await app.SubsAsync(admin, s => s.ResumeAsync(made.Id))).NextRunDate);
        Assert.Equal(0, await app.PassAsync(company));
        app.GoTo(Day(9, 15));
        Assert.Equal(1, await app.PassAsync(company));
        Assert.Equal([Day(6, 15), Day(9, 15)], (await app.InvoicesAsync(admin)).Select(i => i.DocumentDate));
    }

    [DatabaseFact]
    public async Task A_series_ends_on_its_contract_end()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin, s => s with { MinimumTermMonths = 3, RenewalMonths = 3, NoticeDays = 30 });
        await app.PassAsync(company);

        // 15 June to 14 September; the notice of 20 August is too late for that
        Assert.Equal(Day(9, 14), await app.SubsAsync(admin, s => s.EarliestEndAsync(made.Id)));
        Assert.Equal("invalid", await CodeAsync(() => app.SubsAsync(admin, s => s.CancelContractAsync(made.Id, Day(6, 16)))));
        app.GoTo(Day(8, 20));
        Assert.Equal(Day(12, 14), await app.SubsAsync(admin, s => s.EarliestEndAsync(made.Id)));
        var cancelled = await app.SubsAsync(admin, s => s.CancelContractAsync(made.Id, Day(8, 1)));
        Assert.Equal((Day(8, 1), Day(9, 14), SubscriptionStatus.Active), (cancelled.CancelledOn, cancelled.EndDate, cancelled.Status));

        // the dates until then still make their invoices, the last day still belongs to it
        Assert.Equal(2, await app.PassAsync(company));
        var last = await app.StoredAsync(admin, made.Id);
        Assert.Equal((SubscriptionStatus.Active, null), (last.Status, last.NextRunDate));
        app.GoTo(Day(9, 14));
        await app.PassAsync(company);
        Assert.Equal(SubscriptionStatus.Active, (await app.StoredAsync(admin, made.Id)).Status);
        app.GoTo(Day(9, 15));
        await app.PassAsync(company);
        await app.PassAsync(company);
        Assert.Equal(SubscriptionStatus.Ended, (await app.StoredAsync(admin, made.Id)).Status);
        Assert.Equal([Day(6, 15), Day(7, 15), Day(8, 15)], (await app.InvoicesAsync(admin)).Select(i => i.DocumentDate));
        Assert.Single(await app.TellsAsync(company), e => e.Type == SubscriptionsEvents.Ended);
        Assert.Equal("subscription_ended", await CodeAsync(() => app.SubsAsync(admin, s => s.ResumeAsync(made.Id))));
    }

    [DatabaseFact]
    public async Task Without_auto_issue_the_run_leaves_a_draft()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin, s => s with { AutoIssue = false, StatePeriod = false });
        Assert.Equal(1, await app.PassAsync(company));
        var draft = Assert.Single(await app.InvoicesAsync(admin));
        Assert.Equal((DocumentPhase.Draft, null, "Wartungsvertrag", Today), (draft.Phase, draft.Number, draft.Subject, draft.DocumentDate));
        var run = Assert.Single(await app.RunsAsync(admin, made.Id));
        Assert.Equal((SubscriptionRunStatus.Created, draft.Id, null, SubscriptionMailState.None), (run.Status, run.DocumentId, run.DocumentNumber, run.Mail));
        Assert.Equal("invalid", await CodeAsync(() => app.StartedAsync(admin, s => s with { AutoIssue = false, AutoSend = true })));
    }

    [DatabaseFact]
    public async Task Auto_send_hands_the_issued_invoice_to_the_mail_service()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var address = "abo-" + Guid.NewGuid().ToString("N")[..10] + "@example.com";
        var made = await app.StartedAsync(admin, s => s with { AutoSend = true }, await app.CustomerAsync(admin, c => c with { Email = address }));
        Assert.Equal(1, await app.PassAsync(company));
        Assert.Equal(SubscriptionMailState.Handed, Assert.Single(await app.RunsAsync(admin, made.Id)).Mail);

        // the program ended right after the mail service took it, before that was written down: the next pass sends nothing again
        await ForgetAsync();
        await app.PassAsync(company);
        await app.SendMailAsync();
        await ForgetAsync();
        await app.PassAsync(company);
        await app.SendMailAsync();
        Assert.Equal((1, SubscriptionMailState.Handed), (app.MailsTo(address), (await app.RunsAsync(admin, made.Id))[0].Mail));

        // there is no way for mails: the invoices are there, their mails wait; one that is cancelled by then goes to nobody
        app.Transport.IsAvailable = false;
        try
        {
            app.GoTo(Day(8, 15));
            Assert.Equal(2, await app.PassAsync(company));
        }
        finally
        {
            app.Transport.IsAvailable = true;
        }

        Assert.Equal([SubscriptionMailState.Pending, SubscriptionMailState.Pending, SubscriptionMailState.Handed], (await app.RunsAsync(admin, made.Id)).Select(r => r.Mail));
        await app.CancelAsync(admin, (await app.InvoicesAsync(admin)).Single(i => i.DocumentDate == Day(7, 15)).Id);
        await app.PassAsync(company);
        await app.SendMailAsync();
        Assert.Equal(1, app.MailsTo(address)); // not before 15 minutes are over
        app.Clock.Advance(TimeSpan.FromMinutes(15));
        await app.PassAsync(company);
        await app.SendMailAsync();
        Assert.Equal([SubscriptionMailState.Handed, SubscriptionMailState.None, SubscriptionMailState.Handed], (await app.RunsAsync(admin, made.Id)).Select(r => r.Mail));
        Assert.Equal(2, app.MailsTo(address));

        Task ForgetAsync() => app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Database.ExecuteSqlAsync(
            $"""UPDATE subscriptions."SubscriptionRun" SET "MailState" = 'Pending', "MailAttempts" = 0 WHERE "CompanyId" = {company}"""));
    }

    [DatabaseFact]
    public async Task A_series_from_the_31st_keeps_its_anchor()
    {
        var company = await app.SubscriptionCompanyAsync(Day(1, 31, 2027));
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin);
        Assert.Equal([Day(1, 31, 2027), Day(2, 28, 2027), Day(3, 31, 2027), Day(4, 30, 2027)], await app.SubsAsync(admin, s => s.UpcomingAsync(made.Id, 4)));
        foreach (var day in new[] { Day(1, 31, 2027), Day(2, 28, 2027), Day(3, 31, 2027) })
        {
            app.GoTo(day);
            Assert.Equal(1, await app.PassAsync(company));
        }

        Assert.Equal([Day(1, 31, 2027), Day(2, 28, 2027), Day(3, 31, 2027)], (await app.InvoicesAsync(admin)).Select(i => i.DocumentDate));
    }

    [DatabaseFact]
    public async Task An_issued_invoice_goes_on_as_a_series_from_its_next_date()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin, Line("Hosting", 1m, 90m), Line("Support", 2m, 30m, 10m));
        var made = await app.SubsAsync(admin, s => s.FromInvoiceAsync(invoice.Id, new FromInvoiceInput(RecurrenceInterval.Quarterly)));
        Assert.Equal((SubscriptionStatus.Paused, null, Day(9, 15), RecurrenceInterval.Quarterly, invoice.Id), (made.Status, made.Started, made.StartDate, made.Interval, made.SourceDocumentId));
        Assert.Equal((invoice.Totals.Net, null, null), (made.NetAmount, made.PaymentTermDays, made.TaxCase));
        Assert.Equal(["Hosting", "Support"], made.Lines.Select(l => l.Name));

        // the invoice of a subscription goes on without the period of that invoice in its subject
        await app.StartedAsync(admin);
        await app.PassAsync(company);
        var own = (await app.InvoicesAsync(admin)).Single(i => i.Id != invoice.Id);
        Assert.Equal("Wartungsvertrag \u00b7 15.06.2026 bis 14.07.2026", own.Subject);
        Assert.Equal("Wartungsvertrag", (await app.SubsAsync(admin, s => s.PrepareFromInvoiceAsync(own.Id, new FromInvoiceInput()))).Title);

        Assert.Equal("subscription_source", await CodeAsync(async () => await app.SubsAsync(admin, async s => await s.FromInvoiceAsync((await app.DraftAsync(admin)).Id, new FromInvoiceInput()))));
        await app.CancelAsync(admin, invoice.Id);
        Assert.Equal("subscription_source", await CodeAsync(() => app.SubsAsync(admin, s => s.FromInvoiceAsync(invoice.Id, new FromInvoiceInput()))));
    }

    [DatabaseFact]
    public async Task A_coming_date_and_the_end_of_a_contract_are_told_once()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        await app.StartedAsync(admin, s => s with { StartDate = Day(6, 20), EndDate = Day(8, 1) });
        Assert.Equal(0, await Told());
        app.GoTo(Day(6, 17));
        Assert.Equal((1, 0), (await Told(), await Told()));
        app.GoTo(Day(6, 20));
        await app.PassAsync(company);
        app.GoTo(Day(7, 5)); // 27 days before the end
        Assert.Equal((1, 0), (await Told(), await Told()));
        var tells = await app.TellsAsync(company);
        var upcoming = Assert.Single(tells, e => e.Type == SubscriptionsEvents.Upcoming).Payload;
        Assert.Equal("Wartung: in 3 Tagen, 20.06.2026", upcoming.GetProperty("name").GetString());
        Assert.Equal("Wartung: in 27 Tagen, 01.08.2026", Assert.Single(tells, e => e.Type == SubscriptionsEvents.Expiring).Payload.GetProperty("name").GetString());

        Task<int> Told() => app.RunnerAsync(TestActors.System(company), r => r.NotifyUpcomingAsync());
    }

    [DatabaseFact]
    public async Task A_change_of_the_series_moves_its_next_date_and_an_old_revision_is_a_conflict()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin);
        await app.PassAsync(company);
        var stored = await app.StoredAsync(admin, made.Id);
        var line = new DocumentLineInput { Id = stored.Lines[0].Id, Name = "Wartung", Quantity = 1m, UnitPrice = 300m, Unit = "Stk", RateClass = "standard" };
        var input = new SubscriptionInput { Id = made.Id, Name = "Wartung", ContactId = made.ContactId, Interval = RecurrenceInterval.Quarterly, StartDate = Today, AutoIssue = true, Lines = [line] };
        var changed = await app.SubsAsync(admin, s => s.SaveAsync(input, stored.Revision));
        Assert.Equal((Day(7, 15), 300m, 100m, stored.Lines[0].Id), (changed.NextRunDate, changed.NetAmount, changed.MonthlyAmount, changed.Lines[0].Id));
        Assert.Equal("conflict", await CodeAsync(() => app.SubsAsync(admin, s => s.SaveAsync(input, stored.Revision))));
        Assert.Equal("conflict", await CodeAsync(() => app.SubsAsync(admin, s => s.ChangeLineAsync(made.Id, stored.Revision, new LineChange(LineChangeKind.Remove, line.Id)))));

        // one that runs keeps a line; one with an invoice is ended, not deleted; what is over stays as it was
        Assert.Equal("no_lines", await CodeAsync(() => app.SubsAsync(admin, s => s.ChangeLineAsync(made.Id, changed.Revision, new LineChange(LineChangeKind.Remove, line.Id)))));
        Assert.Single((await app.StoredAsync(admin, made.Id)).Lines);
        Assert.Equal("subscription_used", await CodeAsync(() => DeleteAsync(made.Id)));
        Assert.Equal((SubscriptionStatus.Ended, Today), await EndAsync(made.Id));
        Assert.Equal("subscription_ended", await CodeAsync(() => app.SubsAsync(admin, s => s.SaveAsync(input, null))));

        var unused = await app.StartedAsync(admin);
        await DeleteAsync(unused.Id);
        Assert.Null(await app.SubsAsync(admin, s => s.GetAsync(unused.Id)));

        Task DeleteAsync(Guid id) => app.AsAsync(admin, sp => sp.GetRequiredService<SubscriptionService>().DeleteAsync(id, null));
        async Task<(SubscriptionStatus, DateOnly?)> EndAsync(Guid id)
        {
            var ended = await app.SubsAsync(admin, s => s.EndAsync(id));
            return (ended.Status, ended.EndDate);
        }
    }

    private async Task<(DateOnly? Next, int Count, decimal Net)> NextAsync(Kernel.Hosting.BizActor actor, Guid id)
    {
        var stored = await app.StoredAsync(actor, id);
        return (stored.NextRunDate, stored.CreatedCount, stored.NetAmount);
    }
}
