using MatBill.Domain.Billing;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Documents;
using MatBiz.Items.Business;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Todos;
using MatBiz.Subscriptions.Business;
using MatBiz.Tests.Documents.Editing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Subscriptions;

/// <summary>What the review of E-04 found in the rules: the time the module was off, a changed series, the tax of the invoices, the last period, a customer that is gone.</summary>
[Collection(SubscriptionsCollection.Name)]
public sealed class SubscriptionRulesTests(SubscriptionsFactory app)
{
    private const string Reason = "Steuerfrei nach \u00a7 4 Nr. 21 UStG";

    private static DateOnly Day(int month, int day, int year = 2026) => new(year, month, day);

    [DatabaseFact]
    public async Task A_pass_right_after_the_module_came_on_makes_up_for_nothing_whatever_became_of_the_switch()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        app.Transport.IsAvailable = false;
        SubscriptionDto made;
        try
        {
            made = await app.StartedAsync(admin, s => s with { AutoSend = true }, await app.CustomerAsync(admin, c => c with { Email = "abo-off@example.com" }));
            Assert.Equal(1, await app.PassAsync(company));
        }
        finally
        {
            app.Transport.IsAvailable = true;
        }

        // the module was off since then and came on today, but the process ended before anybody told the subscriptions
        app.GoTo(Day(9, 20));
        var now = app.Clock.GetUtcNow().UtcDateTime;
        await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Database.ExecuteSqlAsync(
            $"""UPDATE kernel."ModuleState" SET "EnabledDate" = {now} WHERE "CompanyId" = {company} AND "ModuleId" = 'subscriptions'"""));
        Assert.Equal(0, await app.PassAsync(company));
        Assert.Single(await app.InvoicesAsync(admin));
        Assert.Equal(Day(10, 15), (await app.StoredAsync(admin, made.Id)).NextRunDate);
        var run = Assert.Single(await app.RunsAsync(admin, made.Id));
        Assert.Equal((SubscriptionMailState.Failed, "Das Modul war aus: sende die Rechnung von Hand."), (run.Mail, run.MailError));

        // what is due since it is on is made up for as ever, also when the server was off for a while
        app.GoTo(Day(11, 20));
        Assert.Equal(2, await app.PassAsync(company));
    }

    [DatabaseFact]
    public async Task A_new_interval_goes_on_the_day_after_the_last_invoiced_period()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin);
        await app.PassAsync(company);
        Assert.Equal(Day(7, 14), (await app.StoredAsync(admin, made.Id)).InvoicedTo);

        // monthly, invoiced to 14 July, and now yearly: not in a year, and nothing of June again
        var yearly = await ChangeAsync(admin, made.Id, s => s with { Interval = RecurrenceInterval.Yearly });
        Assert.Equal(Day(7, 15), yearly.NextRunDate);
        Assert.Equal([Day(7, 15), Day(7, 15, 2027)], await app.SubsAsync(admin, s => s.UpcomingAsync(made.Id, 2)));

        // another first date changes nothing once there is an invoice
        Assert.Equal(Day(7, 15), (await ChangeAsync(admin, made.Id, s => s with { StartDate = Day(7, 1) })).NextRunDate);
        app.GoTo(Day(7, 15));
        Assert.Equal(1, await app.PassAsync(company));

        // back to weekly, while the year is paid: after it, also when it was paused for the change
        await app.SubsAsync(admin, s => s.PauseAsync(made.Id));
        await ChangeAsync(admin, made.Id, s => s with { Interval = RecurrenceInterval.Weekly });
        Assert.Equal(Day(7, 15, 2027), (await app.SubsAsync(admin, s => s.ResumeAsync(made.Id))).NextRunDate);
        app.GoTo(Day(7, 22, 2027));
        Assert.Equal(2, await app.PassAsync(company));
        var periods = (await app.InvoicesAsync(admin)).Select(i => (i.SupplyDate, i.SupplyDateTo)).ToList();
        Assert.Equal(
            [(Day(6, 15), Day(7, 14)), (Day(7, 15), Day(7, 14, 2027)), (Day(7, 15, 2027), Day(7, 21, 2027)), (Day(7, 22, 2027), Day(7, 28, 2027))],
            periods.Select(p => (p.SupplyDate!.Value, p.SupplyDateTo!.Value)));
    }

    [DatabaseFact]
    public async Task A_new_interval_before_the_first_invoice_leaves_no_day_out()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);

        // from 1 January, started in June: the next date is 1 July, also as a yearly one
        var made = await app.StartedAsync(admin, s => s with { StartDate = Day(1, 1) });
        Assert.Equal(Day(7, 1), made.NextRunDate);
        Assert.Equal(Day(7, 1), (await ChangeAsync(admin, made.Id, s => s with { Interval = RecurrenceInterval.Yearly })).NextRunDate);

        // a new first date counts while there is no invoice
        Assert.Equal(Day(8, 1), (await ChangeAsync(admin, made.Id, s => s with { StartDate = Day(8, 1) })).NextRunDate);
    }

    [DatabaseFact]
    public async Task A_shorter_interval_after_skipped_dates_goes_on_with_its_first_date_from_today()
    {
        // yearly from 1 January, started on 10 June: the next date is in January, and as a monthly one on 1 July
        var company = await app.SubscriptionCompanyAsync(Day(6, 10));
        var admin = TestActors.Admin(company);
        var late = await app.StartedAsync(admin, s => s with { Interval = RecurrenceInterval.Yearly, StartDate = Day(1, 1) });
        Assert.Equal(Day(1, 1, 2027), late.NextRunDate);
        Assert.Equal(Day(7, 1), (await ChangeAsync(admin, late.Id, s => s with { Interval = RecurrenceInterval.Monthly })).NextRunDate);
        Assert.Equal([Day(7, 1), Day(8, 1)], await app.SubsAsync(admin, s => s.UpcomingAsync(late.Id, 2)));
    }

    [DatabaseFact]
    public Task A_shorter_interval_goes_on_from_today_after_a_pause() => AfterSkippedDatesAsync(paused: true);

    [DatabaseFact]
    public Task A_shorter_interval_goes_on_from_today_after_the_module_was_off() => AfterSkippedDatesAsync(paused: false);

    private async Task AfterSkippedDatesAsync(bool paused)
    {
        var company = await app.SubscriptionCompanyAsync(Day(2, 1, 2025));
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin, s => s with { Interval = RecurrenceInterval.Yearly, StartDate = Day(2, 1, 2025) });
        Assert.Equal(1, await app.PassAsync(company));
        if (paused)
        {
            await app.SubsAsync(admin, s => s.PauseAsync(made.Id));
            app.GoTo(Day(6, 10));
            await app.SubsAsync(admin, s => s.ResumeAsync(made.Id));
        }
        else
        {
            app.GoTo(Day(6, 10));
            var now = app.Clock.GetUtcNow().UtcDateTime;
            await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Database.ExecuteSqlAsync(
                $"""UPDATE kernel."ModuleState" SET "EnabledDate" = {now} WHERE "CompanyId" = {company} AND "ModuleId" = 'subscriptions'"""));
            Assert.Equal(0, await app.PassAsync(company));
        }

        var stored = await app.StoredAsync(admin, made.Id);
        Assert.Equal((Day(1, 31), Day(2, 1, 2027)), (stored.InvoicedTo, stored.NextRunDate));
        Assert.Equal(Day(7, 1), (await ChangeAsync(admin, made.Id, s => s with { Interval = RecurrenceInterval.Monthly })).NextRunDate);
    }

    [DatabaseFact]
    public Task Weekly_by_mistake_and_back_keeps_the_end_of_the_month() => ThereAndBackAsync(RecurrenceInterval.Weekly);

    [DatabaseFact]
    public Task Yearly_by_mistake_and_back_keeps_the_end_of_the_month() => ThereAndBackAsync(RecurrenceInterval.Yearly);

    private async Task ThereAndBackAsync(RecurrenceInterval mistake)
    {
        var company = await app.SubscriptionCompanyAsync(Day(1, 31, 2027));
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin, s => s with { StartDate = Day(1, 31, 2027) });
        await app.PassAsync(company);
        app.GoTo(Day(2, 10, 2027));
        await ChangeAsync(admin, made.Id, s => s with { Interval = mistake });
        await ChangeAsync(admin, made.Id, s => s with { Interval = RecurrenceInterval.Monthly });
        Assert.Equal([Day(2, 28, 2027), Day(3, 31, 2027), Day(4, 30, 2027)], await app.SubsAsync(admin, s => s.UpcomingAsync(made.Id, 3)));

        // the same of one that goes on from an invoice and is not started yet
        app.GoTo(Day(1, 31, 2027));
        var invoice = await app.InvoiceAsync(admin);
        var from = await app.SubsAsync(admin, s => s.FromInvoiceAsync(invoice.Id, new FromInvoiceInput()));
        await ChangeAsync(admin, from.Id, s => s with { Interval = RecurrenceInterval.Quarterly });
        await ChangeAsync(admin, from.Id, s => s with { Interval = RecurrenceInterval.Monthly });
        await app.SubsAsync(admin, s => s.ResumeAsync(from.Id));
        Assert.Equal([Day(2, 28, 2027), Day(3, 31, 2027), Day(4, 30, 2027)], await app.SubsAsync(admin, s => s.UpcomingAsync(from.Id, 3)));
    }

    [DatabaseFact]
    public async Task A_weekly_series_that_becomes_monthly_comes_on_the_day_it_goes_on()
    {
        // monthly from the 31st, then one invoice of a week: the 31st is over
        var company = await app.SubscriptionCompanyAsync(Day(1, 31, 2027));
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin, s => s with { StartDate = Day(1, 31, 2027) });
        await app.PassAsync(company);
        await ChangeAsync(admin, made.Id, s => s with { Interval = RecurrenceInterval.Weekly });
        app.GoTo(Day(2, 28, 2027));
        Assert.Equal(1, await app.PassAsync(company));
        await ChangeAsync(admin, made.Id, s => s with { Interval = RecurrenceInterval.Monthly });
        Assert.Equal([Day(3, 7, 2027), Day(4, 7, 2027)], await app.SubsAsync(admin, s => s.UpcomingAsync(made.Id, 2)));
    }

    [DatabaseFact]
    public async Task A_contract_that_goes_on_after_a_shortened_period_makes_up_for_nothing_twice()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin, s => s with { EndDate = Day(7, 20) });
        app.GoTo(Day(7, 15));
        Assert.Equal(2, await app.PassAsync(company));
        var goesOn = await ChangeAsync(admin, made.Id, s => s with { EndDate = null });
        Assert.Equal((Day(7, 20), Day(7, 21)), (goesOn.InvoicedTo, goesOn.NextRunDate));
        Assert.Equal([Day(7, 21), Day(8, 21)], await app.SubsAsync(admin, s => s.UpcomingAsync(made.Id, 2)));
    }

    [DatabaseFact]
    public async Task A_running_subscription_is_not_saved_without_the_reason_its_invoices_need()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin);
        Assert.Equal("exemption_reason", await CodeAsync(() => ChangeAsync(admin, made.Id, s => s with { TaxCase = "exempt" })));
        var exempt = await app.CustomerAsync(admin, c => c with { TaxCase = "exempt" });
        Assert.Equal("exemption_reason", await CodeAsync(() => ChangeAsync(admin, made.Id, s => s with { ContactId = exempt })));
        Assert.Equal((null, made.ContactId), ((await app.StoredAsync(admin, made.Id)).TaxCase, (await app.StoredAsync(admin, made.Id)).ContactId));

        // with the reason it is; emptied again it is not; a draft is looked at by a person, and so is a paused one before it starts
        await ChangeAsync(admin, made.Id, s => s with { TaxCase = "exempt", ExemptionReason = Reason });
        Assert.Equal("exemption_reason", await CodeAsync(() => ChangeAsync(admin, made.Id, s => s with { ExemptionReason = null })));
        await ChangeAsync(admin, made.Id, s => s with { ExemptionReason = null, AutoIssue = false });
        Assert.Equal("exemption_reason", await CodeAsync(() => ChangeAsync(admin, made.Id, s => s with { AutoIssue = true })));
        await app.SubsAsync(admin, s => s.PauseAsync(made.Id));
        await ChangeAsync(admin, made.Id, s => s with { AutoIssue = true });
    }

    [DatabaseFact]
    public async Task A_series_after_an_invoice_of_the_31st_stays_at_the_end_of_the_month()
    {
        var company = await app.SubscriptionCompanyAsync(Day(1, 31, 2027));
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        var made = await app.SubsAsync(admin, s => s.FromInvoiceAsync(invoice.Id, new FromInvoiceInput()));
        Assert.Equal(Day(2, 28, 2027), made.StartDate);
        await app.SubsAsync(admin, s => s.ResumeAsync(made.Id));
        Assert.Equal([Day(2, 28, 2027), Day(3, 31, 2027), Day(4, 30, 2027)], await app.SubsAsync(admin, s => s.UpcomingAsync(made.Id, 3)));
        app.GoTo(Day(3, 31, 2027));
        Assert.Equal(2, await app.PassAsync(company));
        Assert.Equal((Day(2, 28, 2027), Day(3, 30, 2027)), Period((await app.InvoicesAsync(admin))[1]));

        // another first date is one of its own
        var other = await app.SubsAsync(admin, s => s.FromInvoiceAsync(invoice.Id, new FromInvoiceInput(StartDate: Day(4, 5, 2027))));
        Assert.Equal([Day(4, 5, 2027), Day(5, 5, 2027)], await app.SubsAsync(admin, s => s.UpcomingAsync(other.Id, 2)));
    }

    [DatabaseFact]
    public async Task The_last_period_ends_with_the_contract_and_its_invoice_waits_for_a_person()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin, s => s with { EndDate = Day(7, 20), AutoSend = true }, await app.CustomerAsync(admin, c => c with { Email = "abo-end@example.com" }));
        Assert.Equal((Day(7, 15), Day(7, 20)), await app.SubsAsync(admin, s => s.ShortenedByAsync(made.Id, Day(7, 20))));
        Assert.Null(await app.SubsAsync(admin, s => s.ShortenedByAsync(made.Id, Day(8, 14))));
        app.GoTo(Day(7, 15));
        Assert.Equal(2, await app.PassAsync(company));

        var invoices = await app.InvoicesAsync(admin);
        Assert.Equal((DocumentPhase.Issued, DocumentPhase.Draft), (invoices[0].Phase, invoices[1].Phase));
        Assert.Equal((Day(7, 15), Day(7, 20)), Period(invoices[1]));
        Assert.Equal("Wartungsvertrag \u00b7 15.07.2026 bis 20.07.2026", invoices[1].Subject);
        var run = (await app.RunsAsync(admin, made.Id))[0];
        const string told = "Der Vertrag endet am 20.07.2026 mitten im Zeitraum: pr\u00fcf den Betrag und stell die Rechnung aus.";
        Assert.Equal((SubscriptionRunStatus.Created, told, SubscriptionMailState.None), (run.Status, run.Message, run.Mail));
        var stored = await app.StoredAsync(admin, made.Id);
        Assert.Equal((null, Day(7, 20), null), (stored.NextRunDate, stored.InvoicedTo, stored.LastError));

        // it stands under "Zu erledigen" until somebody issues it; the run has its number then and nothing more to say
        var point = Assert.Single(await TodosAsync(company, admin));
        Assert.Equal(("Pr\u00fcf die letzte Rechnung von Wartung und stell sie aus.", $"/Open/{InvoicingDocuments.Invoice}/{invoices[1].Id}"), (point.Title, point.ActionHref));
        var issued = await app.IssueAsync(admin, invoices[1]);
        Assert.Empty(await TodosAsync(company, admin));
        run = (await app.RunsAsync(admin, made.Id))[0];
        Assert.Equal((issued.Number, null), (run.DocumentNumber, run.Message));
    }

    [DatabaseFact]
    public async Task A_draft_that_was_issued_later_has_its_number_in_the_run()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin, s => s with { AutoIssue = false });
        await app.PassAsync(company);
        Assert.Null(Assert.Single(await app.RunsAsync(admin, made.Id)).DocumentNumber);
        var issued = await app.IssueAsync(admin, Assert.Single(await app.InvoicesAsync(admin)));
        Assert.Equal(issued.Number, Assert.Single(await app.RunsAsync(admin, made.Id)).DocumentNumber);
        Assert.Equal((issued.Number, true), await AgainAsync(admin));

        // nobody learns it without the right to read invoices
        var runs = TestActors.Person(company, "subscriptions.read", "subscriptions.run", "invoicing.write");
        Assert.Null(Assert.Single(await app.RunsAsync(runs, made.Id)).DocumentNumber);
        Assert.Equal((null, true), await AgainAsync(runs));

        async Task<(string?, bool)> AgainAsync(BizActor actor)
        {
            var again = await app.RunnerAsync(actor, r => r.RunAsync(made.Id, date: Today));
            return (again.DocumentNumber, again.Existing);
        }
    }

    [DatabaseFact]
    public async Task The_reason_of_a_tax_exemption_reaches_the_invoice_whoever_needs_it()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);

        // a line without tax in an invoice with tax goes on with its reason
        var course = Line("Kurs", 1m, 300m) with { TaxCase = "exempt" };
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin), Line("Buch", 1m, 20m), course) with { ExemptionReason = Reason };
        var source = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input)));
        var goesOn = await app.SubsAsync(admin, s => s.FromInvoiceAsync(source.Id, new FromInvoiceInput()));
        Assert.Equal((null, Reason), (goesOn.TaxCase, goesOn.ExemptionReason));

        // a customer without tax: by itself nothing is issued without the reason, so it does not start before it is there
        var exempt = await app.CustomerAsync(admin, c => c with { TaxCase = "exempt" });
        var made = await app.StartedAsync(admin, s => s with { Start = false }, exempt);
        Assert.Equal("exemption_reason", await CodeAsync(() => app.SubsAsync(admin, s => s.ResumeAsync(made.Id))));
        Assert.Equal(SubscriptionStatus.Paused, (await app.StoredAsync(admin, made.Id)).Status);
        Assert.Equal("exemption_reason", await CodeAsync(() => app.StartedAsync(admin, contact: exempt)));
        await ChangeAsync(admin, made.Id, s => s with { ExemptionReason = Reason });
        await app.SubsAsync(admin, s => s.ResumeAsync(made.Id));

        // who needs no reason has none on the invoice
        await app.StartedAsync(admin, s => s with { ExemptionReason = Reason, Title = "Mit Steuer" });
        await app.SubsAsync(admin, s => s.ResumeAsync(goesOn.Id));
        app.GoTo(Day(7, 15));
        Assert.Equal(5, await app.PassAsync(company));
        var invoices = (await app.InvoicesAsync(admin)).Where(i => i.Id != source.Id).ToList();
        Assert.All(invoices, i => Assert.Equal(DocumentPhase.Issued, i.Phase));
        Assert.Equal((2, 3), (invoices.Count(i => i.Subject?.StartsWith("Mit Steuer", StringComparison.Ordinal) == true && i.ExemptionReason is null), invoices.Count(i => i.ExemptionReason == Reason)));
    }

    [DatabaseFact]
    public async Task Without_a_tax_case_of_its_own_a_subscription_is_a_service()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var french = await app.CustomerAsync(admin, c => c with { Name = "Lune SARL", Country = "FR", City = "Paris", PostalCode = "75001", VatId = "FR40303265045" });
        await app.StartedAsync(admin, contact: french);

        // what somebody chose counts, at the subscription and at the contact
        await app.StartedAsync(admin, s => s with { TaxCase = "intra-eu-supply" }, french);
        await app.StartedAsync(admin, contact: await app.CustomerAsync(admin, c => c with { Country = "FR", VatId = "FR40303265045", TaxCase = "intra-eu-supply" }));
        await app.PassAsync(company);
        var invoices = await app.InvoicesAsync(admin);
        Assert.Equal(["eu-service", "intra-eu-supply", "intra-eu-supply"], invoices.Select(i => i.TaxCase));

        // an invoice over goods goes on over goods, one over the service follows the customer
        Assert.Equal("intra-eu-supply", (await app.SubsAsync(admin, s => s.PrepareFromInvoiceAsync(invoices[1].Id, new FromInvoiceInput()))).TaxCase);
        Assert.Null((await app.SubsAsync(admin, s => s.PrepareFromInvoiceAsync(invoices[0].Id, new FromInvoiceInput()))).TaxCase);
    }

    [DatabaseFact]
    public async Task The_tax_case_of_a_line_of_goods_is_kept_when_the_line_is_saved_again()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var goods = await ItemAsync(admin, ItemKind.Goods);
        var made = await app.StartedAsync(admin, s => s with { Lines = [Line("Kaffee", 2m, 100m) with { ItemId = goods, TaxCase = Goods }] }, await FrenchAsync(admin));

        // the template says what is stored, not what the core would write to the invoice
        var template = (await app.SubsAsync(admin, s => s.TemplateAsync(made.Id)))!;
        Assert.Equal((Services, Goods, Goods), (template.TaxCase, template.Lines[0].OwnTaxCase, template.Lines[0].TaxCase));

        using var client = app.ClientAs(admin);
        var page = $"/subscriptions/Line?id={made.Id}&line={made.Lines[0].Id}";
        var fields = EditorForms.FormOf(await client.AssertPageAsync(page), "line-form");
        Assert.Equal(Goods, fields["Line.TaxCase"]);
        fields["Line.UnitPrice"] = "110";
        using var saved = await client.PostFormAsync(page, fields, page + "&handler=Save");
        Assert.Equal(System.Net.HttpStatusCode.Redirect, saved.StatusCode);
        var stored = await app.StoredAsync(admin, made.Id);
        Assert.Equal((110m, Goods), (stored.Lines[0].UnitPrice, stored.Lines[0].TaxCase));

        // more goods beside them get their own case too
        template = (await app.SubsAsync(admin, s => s.TemplateAsync(made.Id)))!;
        Assert.Equal(Goods, (await app.AsAsync(admin, sp => sp.GetRequiredService<IDocumentEditor>().ResolveLineAsync(InvoicingDocuments.Invoice, DocumentInputs.From(template), goods, 1m))).TaxCase);
        Assert.Equal(1, await app.PassAsync(company));
        var invoice = Assert.Single(await app.InvoicesAsync(admin));
        Assert.Equal((DocumentPhase.Issued, Goods, 0m), (invoice.Phase, invoice.Lines[0].TaxCase, invoice.Totals.Tax));
    }

    [DatabaseFact]
    public async Task Another_customer_takes_the_proposed_cases_of_the_lines_along()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var (goods, service) = (await ItemAsync(admin, ItemKind.Goods), await ItemAsync(admin, ItemKind.Service));
        var paris = await FrenchAsync(admin);
        var zurich = await app.CustomerAsync(admin, c => c with { Name = "Seeklang AG", Country = "CH", City = "Zuerich", PostalCode = "8001" });
        var hamburg = await app.CustomerAsync(admin);
        var unnumbered = await FrenchAsync(admin, c => c with { Name = "Sans Numero SARL", VatId = null });
        var agreed = await FrenchAsync(admin, c => c with { Name = "Accord SARL", TaxCase = Services });
        var made = await app.StartedAsync(
            admin,
            s => s with { Lines = [Line("Wartung", 1m, 100m) with { ItemId = service }, Line("Kaffee", 1m, 50m) with { ItemId = goods, TaxCase = Goods }] },
            paris);

        // back and forth: the goods never end under the case for services, and nothing stays that no longer fits
        await MovedAsync(zurich, null, "export", "outside-scope", "export");
        await MovedAsync(paris, null, Goods, Services, Goods);
        await MovedAsync(hamburg, null, null, "taxable", "taxable");
        await MovedAsync(paris, null, Goods, Services, Goods);
        await MovedAsync(unnumbered, null, null, "taxable", "taxable");
        await MovedAsync(paris, null, Goods, Services, Goods);

        // the case fixed at the customer holds for everything
        await MovedAsync(agreed, null, null, Services, Services);

        // what a person chose stays: at a line, and for the whole subscription
        await ChangeAsync(admin, made.Id, s => s with { ContactId = paris, Lines = [s.Lines[0] with { TaxCase = "reverse-charge" }, s.Lines[1] with { TaxCase = Services }] });
        var stored = await ChangeAsync(admin, made.Id, s => s with { ContactId = zurich });
        Assert.Equal(["reverse-charge", Services], stored.Lines.Select(l => l.TaxCase));
        await ChangeAsync(admin, made.Id, s => s with { ContactId = hamburg, TaxCase = "taxable", Lines = [.. s.Lines.Select(l => l with { TaxCase = null })] });
        stored = await ChangeAsync(admin, made.Id, s => s with { ContactId = paris });
        Assert.Equal(("taxable", null, null), (stored.TaxCase, stored.Lines[0].TaxCase, stored.Lines[1].TaxCase));

        async Task MovedAsync(Guid customer, string? ofService, string? ofGoods, params string[] billed)
        {
            var now = await ChangeAsync(admin, made.Id, s => s with { ContactId = customer });
            Assert.Equal((ofService, ofGoods), (now.Lines[0].TaxCase, now.Lines[1].TaxCase));
            var template = (await app.SubsAsync(admin, s => s.TemplateAsync(made.Id)))!;
            Assert.Equal(billed, template.Lines.Select(l => l.TaxCase));
            Assert.DoesNotContain(template.Problems, p => p.Blocking);
        }
    }

    private const string Goods = "intra-eu-supply";

    private const string Services = "eu-service";

    private Task<Guid> FrenchAsync(BizActor actor, Func<ContactInput, ContactInput>? change = null) => app.CustomerAsync(actor, c =>
    {
        var french = c with { Name = "Lune SARL", Country = "FR", City = "Paris", PostalCode = "75001", VatId = "FR40303265045" };
        return change?.Invoke(french) ?? french;
    });

    private Task<Guid> ItemAsync(BizActor actor, ItemKind kind) => app.AsAsync(actor, async sp =>
        (await sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = kind == ItemKind.Goods ? "Kaffee" : "Wartung", Kind = kind, SalesPrice = 100m })).Id);

    [DatabaseFact]
    public async Task A_locked_customer_gets_no_further_invoice()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin);
        await app.PassAsync(company);
        Assert.Equal(ContactRemoval.Locked, await app.AsAsync(admin, sp => sp.GetRequiredService<ContactService>().DeleteAsync(made.ContactId)));
        app.GoTo(Day(7, 15));
        Assert.Equal(0, await app.PassAsync(company));
        Assert.Single(await app.InvoicesAsync(admin));
        const string told = "Der Kunde ist gesperrt: w\u00e4hl einen anderen oder beende das Abo.";
        Assert.Equal((told, Day(7, 15)), ((await app.StoredAsync(admin, made.Id)).LastError, (await app.StoredAsync(admin, made.Id)).NextRunDate));
        Assert.Equal("Ein Abo konnte keine Rechnung erstellen.", Assert.Single(await TodosAsync(company, admin)).Title);

        // nor does it start for one; with another customer it goes on
        await app.SubsAsync(admin, s => s.PauseAsync(made.Id));
        Assert.Equal("contact_locked", await CodeAsync(() => app.SubsAsync(admin, s => s.ResumeAsync(made.Id))));
        Assert.Equal("contact_locked", await CodeAsync(() => app.StartedAsync(admin, contact: made.ContactId)));
        var other = await app.CustomerAsync(admin);
        await ChangeAsync(admin, made.Id, s => s with { ContactId = other });
        await app.SubsAsync(admin, s => s.ResumeAsync(made.Id));
        Assert.Equal(1, await app.PassAsync(company));
    }

    [DatabaseFact]
    public async Task What_everybody_who_reads_subscriptions_is_told_names_neither_the_invoice_nor_the_customer()
    {
        var company = await app.SubscriptionCompanyAsync();
        var admin = TestActors.Admin(company);
        var made = await app.StartedAsync(admin, s => s with { AutoSend = true });
        Assert.Equal(0, await app.PassAsync(company));
        Assert.Equal("Der Kunde hat keine E-Mail-Adresse: trag sie beim Kontakt ein.", (await app.StoredAsync(admin, made.Id)).LastError);

        // the mail of an invoice that could not be handed over, five times
        await app.MoveCustomerAsync(admin, made.ContactId, "Elbchaussee 1", "abo-told@example.com");
        app.Transport.IsAvailable = false;
        try
        {
            await app.RunnerAsync(admin, r => r.RunAsync(made.Id));
            for (var hour = 0; hour < 8; hour++)
            {
                app.Clock.Advance(TimeSpan.FromHours(4));
                await app.PassAsync(company);
            }
        }
        finally
        {
            app.Transport.IsAvailable = true;
        }

        var number = Assert.Single(await app.InvoicesAsync(admin)).Number!;
        Assert.Equal(SubscriptionMailState.Failed, (await app.RunsAsync(admin, made.Id))[0].Mail);
        var failed = (await app.TellsAsync(company)).Where(e => e.Type == SubscriptionsEvents.RunFailed).Select(e => e.Payload).ToList();
        Assert.Equal(2, failed.Count);
        Assert.Equal("Wartung: eine Rechnung ging nicht per E-Mail raus", failed[1].GetProperty("name").GetString());
        Assert.All(failed, e =>
        {
            Assert.DoesNotContain(number, e.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain("Elbblick", System.Text.RegularExpressions.Regex.Unescape(e.GetRawText()), StringComparison.Ordinal);
            Assert.False(e.TryGetProperty("documentId", out var document) && document.ValueKind != System.Text.Json.JsonValueKind.Null);
        });
    }

    private static (DateOnly, DateOnly) Period(DocumentDto invoice) => (invoice.SupplyDate!.Value, invoice.SupplyDateTo!.Value);

    private async Task<List<TodoDto>> TodosAsync(long company, BizActor actor)
    {
        await app.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);
        return [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items.Where(t => t.Module == ModuleIds.Subscriptions)];
    }

    /// <summary>Saves the whole template of a stored one again, with <paramref name="change"/>.</summary>
    private async Task<SubscriptionDto> ChangeAsync(BizActor actor, Guid id, Func<SubscriptionInput, SubscriptionInput> change)
    {
        var s = await app.StoredAsync(actor, id);
        var input = new SubscriptionInput
        {
            Id = s.Id, Name = s.Name, ContactId = s.ContactId, Interval = s.Interval, StartDate = s.StartDate, EndDate = s.EndDate, AutoIssue = s.AutoIssue, AutoSend = s.AutoSend, Title = s.Title,
            StatePeriod = s.StatePeriod, TaxCase = s.TaxCase, ExemptionReason = s.ExemptionReason, PriceMode = s.PriceMode,
            Lines = [.. s.Lines.Select(l => new DocumentLineInput { Id = l.Id, Kind = l.Kind, ItemId = l.ItemId, Name = l.Name, Quantity = l.Quantity, UnitPrice = l.UnitPrice, Unit = l.Unit, RateClass = l.RateClass, TaxCase = l.TaxCase })],
        };
        return await app.SubsAsync(actor, x => x.SaveAsync(change(input), s.Revision));
    }
}
