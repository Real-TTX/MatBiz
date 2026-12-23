using System.Net;
using MatBiz.Automation.Business;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Notifications;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Todos;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Tests.Client;
using MatBiz.Tests.Notifications;
using MatBiz.Tests.Rules;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using UglyToad.PdfPig;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Payments;

/// <summary>What the review of the module found in the dunning: each test was red before its repair.</summary>
[Collection(PaymentsCollection.Name)]
public sealed class DunningReviewTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task A_letter_that_fails_does_not_keep_the_others_from_going_out()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var due = new List<(string To, Guid Item, string Number)> { await DueAsync(admin), await DueAsync(admin), await DueAsync(admin) };
        app.FailingNumbers[company] = 2;
        var run = await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([.. due.Select(d => d.Item)], SendMail: true)));
        Assert.Equal((2, 0, 0), (run.Notices.Count, run.LeftOut.Count, run.NotSent));
        Assert.Equal([due[1].Number], run.Failed);

        // the first and the third have their letters, and their mails wait for the way out
        var written = (await app.DunAsync(admin, d => d.NoticesAsync(Contracts.Lists.ListRequest.Default))).Items;
        Assert.Equal([due[0].To, due[2].To], written.OrderBy(n => n.Number).Select(n => n.MailTo));
        Assert.All(written, n => Assert.Equal(DunningMailState.Waiting, n.Mail));

        // the second is proposed again, and the page says so
        app.FailingNumbers[company] = 1;
        using (var client = app.ClientAs(admin))
        {
            using var posted = await client.PostFormAsync("/payments/Dunning", new Dictionary<string, string> { ["Items"] = due[1].Item.ToString(), ["AsOf"] = "2026-06-15" }, "/payments/Dunning");
            Assert.Contains($"Nicht geschrieben, mahne sie noch einmal: {due[1].Number}.", await client.TextAsync(posted.Headers.Location!.ToString()), StringComparison.Ordinal);
        }

        Assert.Equal([due[1].Number], (await app.DunAsync(admin, d => d.ProposeAsync())).Contacts.SelectMany(c => c.Items).Select(i => i.DocumentNumber));
    }

    [DatabaseFact]
    public async Task A_letter_that_no_longer_holds_is_not_sent_any_more()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var to = Address();
        var contact = await app.CustomerAsync(admin, c => c with { InvoiceEmail = to });
        var one = await app.OverdueAsync(admin, contact, 30);
        var two = await app.OverdueAsync(admin, contact, 20);
        var notice = await RunAsync(admin, one.Id, two.Id);
        Assert.True((await app.DunAsync(admin, d => d.NoticeAsync(notice)))!.CanSend);

        await app.PayAsync(admin, one.Id, 238m);
        await RefusedAsync(notice);

        // with a credit taken off: asked for 138.00 of 238.00, and 50.00 paid since then
        var other = await app.CustomerAsync(admin, c => c with { InvoiceEmail = to });
        var third = await app.OverdueAsync(admin, other, 30);
        await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 100m, ContactId = other }));
        var reduced = await RunAsync(admin, third.Id);
        Assert.True((await app.DunAsync(admin, d => d.NoticeAsync(reduced)))!.CanSend);
        await app.PayAsync(admin, third.Id, 50m);
        await RefusedAsync(reduced);
        await app.SendMailAsync();
        Assert.Empty(To(to));

        Task RefusedAsync(Guid id) => this.RefusedAsync(admin, id, "Mahnlauf fragt nach dem, was offen ist.");
    }

    [DatabaseFact]
    public async Task A_letter_holds_when_the_credit_it_took_off_goes_to_its_invoice()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var to = Address();
        var contact = await app.CustomerAsync(admin, c => c with { InvoiceEmail = to });
        var invoice = await app.OverdueAsync(admin, contact, 30);
        var rest = await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 100m, ContactId = contact }));
        var notice = await RunAsync(admin, invoice.Id);
        Assert.Equal((138m, 100m), ((await NoticeAsync(admin, notice)).Open, (await NoticeAsync(admin, notice)).Credit));

        // allocated since then: 138.00 is asked for, and 138.00 is open
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;
        await app.PayAsync(admin, p => p.AllocateAsync(rest.Id, new AllocateInput([new AllocationInput(item, 100m)])));
        Assert.Equal(138m, (await app.AgreeAsync(admin, invoice.Id)).Open);
        Assert.Equal((true, false), ((await NoticeAsync(admin, notice)).CanSend, (await NoticeAsync(admin, notice)).Changed));
        await app.DunAsync(admin, d => d.SendAsync(notice, new DunningMailInput()));
        await app.SendMailAsync();
        Assert.Contains("138,00", Assert.Single(To(to)).TextBody, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_letter_does_not_go_out_once_the_money_is_there_without_an_invoice()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var to = Address();
        var contact = await app.CustomerAsync(admin, c => c with { InvoiceEmail = to });
        var invoice = await app.OverdueAsync(admin, contact, 30);
        var notice = await RunAsync(admin, invoice.Id);
        Assert.True((await NoticeAsync(admin, notice)).CanSend);

        // the money of somebody else, and in another currency, changes nothing
        await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 238m, Currency = "CHF", ContactId = contact }));
        var other = await app.CustomerAsync(admin);
        await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 238m, ContactId = other }));
        Assert.True((await NoticeAsync(admin, notice)).CanSend);

        await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 238m, ContactId = contact }));
        await RefusedAsync(admin, notice, "Mahnlauf fragt nach dem, was offen ist.");
        await app.SendMailAsync();
        Assert.Empty(To(to));
    }

    [DatabaseFact]
    public async Task A_letter_without_a_contact_looks_at_its_own_invoice()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        List<(Guid Item, Guid Invoice)> due = [];
        for (var i = 0; i < 2; i++)
        {
            var invoice = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(Contracts.Invoicing.InvoicingDocuments.Invoice, new Contracts.Documents.DocumentInput
            {
                DocumentDate = Today.AddDays(-44),
                Contact = new Contracts.Documents.DocumentPartyDto { Name = "Laufkunde", Country = "DE" },
                BillingAddress = new Contracts.Documents.DocumentAddressDto { Name = "Laufkunde", Street = "Kaistrasse 7", PostalCode = "22767", City = "Hamburg", Country = "DE" },
                Lines = [Line("Kabel", 1m, 100m)],
            })));
            await app.DispatchAsync();
            due.Add(((await app.ItemOfAsync(admin, invoice.Id)).Item.Id, invoice.Id));
        }

        var notice = await RunAsync(admin, due[0].Invoice);
        await app.PayAsync(admin, due[1].Invoice, 119m); // no money of this one
        Assert.False((await NoticeAsync(admin, notice)).Changed);
        await app.PayAsync(admin, due[0].Invoice, 19m);
        Assert.True((await NoticeAsync(admin, notice)).Changed);
    }

    [DatabaseFact]
    public async Task After_the_last_level_no_further_run_is_promised()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var levels = await app.DunAsync(admin, d => d.LevelsAsync());
        var only = await app.DunAsync(admin, d => d.SaveLevelsAsync([levels.Levels[0]], levels.Revision));
        var invoice = await app.OverdueAsync(admin, await app.CustomerAsync(admin, c => c with { InvoiceEmail = Address() }), 30);
        var notice = await RunAsync(admin, invoice.Id);
        await app.PayAsync(admin, invoice.Id, 100m);
        await RefusedAsync(admin, notice, "Schreib dem Kunden selbst.");

        // with a level after it the next run asks
        await app.DunAsync(admin, d => d.SaveLevelsAsync([levels.Levels[0], levels.Levels[1]], only.Revision));
        await RefusedAsync(admin, notice, "Mahnlauf fragt nach dem, was offen ist.");
    }

    [DatabaseFact]
    public async Task A_letter_to_a_partly_paid_invoice_says_so_and_shows_both_amounts()
    {
        await using var own = new PaymentsFactory();
        var admin = TestActors.Admin(await own.CompanyAsync());
        foreach (var (language, wrong, column) in new[] { ("de", "keine Zahlung", "Betrag Offen"), ("en", "not received the payment", "Amount Open") })
        {
            var to = Address();
            var contact = await own.CustomerAsync(admin, c => c with { Language = language, InvoiceEmail = to });
            var invoice = await own.OverdueAsync(admin, contact, 30);
            var item = (await own.ItemOfAsync(admin, invoice.Id)).Item.Id;
            var first = Assert.Single((await own.DunAsync(admin, d => d.RunAsync(new DunningSelection([item])))).Notices);
            Assert.DoesNotContain(column, await TextAsync(own, admin, first.Id), StringComparison.Ordinal); // nothing is paid: one amount per invoice is enough
            await own.PayAsync(admin, invoice.Id, 100m);
            own.Clock.Advance(TimeSpan.FromDays(14));
            var second = Assert.Single((await own.DunAsync(admin, d => d.RunAsync(new DunningSelection([item], SendMail: true)))).Notices);
            var text = await TextAsync(own, admin, second.Id);
            Assert.Contains(language == "de" ? "238,00" : "238.00", text, StringComparison.Ordinal);
            Assert.Contains(language == "de" ? "138,00" : "138.00", text, StringComparison.Ordinal);
            Assert.DoesNotContain(wrong, text, StringComparison.Ordinal);
            Assert.Contains(column, text, StringComparison.Ordinal);
            await own.SendMailAsync();
            Assert.DoesNotContain(wrong, Assert.Single(own.Transport.Sent, m => m.To.ToString().Contains(to, StringComparison.Ordinal)).TextBody, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task Invoices_of_different_levels_share_a_letter_that_claims_nothing_wrong()
    {
        await using var own = new PaymentsFactory();
        var company = await own.CompanyAsync();
        var admin = TestActors.Admin(company);
        await own.SetPaymentsAsync(company, (PaymentsModule.InterestKey, "10"));
        var levels = await own.DunAsync(admin, d => d.LevelsAsync());
        await own.DunAsync(admin, d => d.SaveLevelsAsync([levels.Levels[0], levels.Levels[1], levels.Levels[2] with { ChargeInterest = true, Fee = 5m }], levels.Revision));
        foreach (var (language, claims, interest) in new[] { ("de", "trotz unserer", 4.76m), ("en", "despite our", 6.59m) })
        {
            var to = Address();
            var contact = await own.CustomerAsync(admin, c => c with { Language = language, InvoiceEmail = to });
            var old = await own.OverdueAsync(admin, contact, 45);
            var item = (await own.ItemOfAsync(admin, old.Id)).Item.Id;
            for (var level = 1; level < 3; level++)
            {
                Assert.Equal(level, Assert.Single((await own.DunAsync(admin, d => d.RunAsync(new DunningSelection([item])))).Notices).Level);
                own.Clock.Advance(TimeSpan.FromDays(14));
            }

            // 73 days overdue: 10 % of 238.00 for a fifth of a year (the clock went on 28 days before the second customer: 101); the younger one is at the first level, which asks for none
            var young = await own.InvoiceForAsync(admin, contact, d => d with { DocumentDate = DateOnly.FromDateTime(own.Clock.GetUtcNow().UtcDateTime).AddDays(-24) }, Line("Anlage", 1m, 1000m));
            await own.DispatchAsync();
            var other = (await own.ItemOfAsync(admin, young.Id)).Item.Id;
            var notice = Assert.Single((await own.DunAsync(admin, d => d.RunAsync(new DunningSelection([item, other], SendMail: true)))).Notices);
            var detail = (await own.DunAsync(admin, d => d.NoticeAsync(notice.Id)))!;
            Assert.Equal([(3, interest), (1, 0m)], detail.Items.Select(i => (i.Level, i.Interest)));
            Assert.Equal((3, 5m, interest, 1433m + interest), (detail.Level, detail.Fee, detail.Interest, detail.Total));
            var text = await TextAsync(own, admin, notice.Id);
            Assert.DoesNotContain(claims, text, StringComparison.Ordinal);
            Assert.Contains(young.Number!, text, StringComparison.Ordinal);
            await own.SendMailAsync();
            var mail = Assert.Single(own.Transport.Sent, m => m.To.ToString().Contains(to, StringComparison.Ordinal)).TextBody;
            Assert.DoesNotContain(claims, mail, StringComparison.Ordinal);
            Assert.Contains(young.Number!, mail, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task The_next_level_waits_until_the_days_to_pay_are_over()
    {
        await using var own = new PaymentsFactory();
        var admin = TestActors.Admin(await own.CompanyAsync());
        var levels = await own.DunAsync(admin, d => d.LevelsAsync());
        await own.DunAsync(admin, d => d.SaveLevelsAsync([levels.Levels[0] with { PaymentDays = 14 }, .. levels.Levels.Skip(1)], levels.Revision));
        var invoice = await own.OverdueAsync(admin, await own.CustomerAsync(admin), 30);
        var item = (await own.ItemOfAsync(admin, invoice.Id)).Item.Id;
        var until = Assert.Single((await own.DunAsync(admin, d => d.RunAsync(new DunningSelection([item])))).Notices).PayUntil;
        Assert.Equal(Today.AddDays(14), until);
        Assert.Empty((await own.DunAsync(admin, d => d.ProposeAsync(until))).Contacts);
        Assert.Equal(2, Assert.Single((await own.DunAsync(admin, d => d.ProposeAsync(until.AddDays(1)))).Contacts).Level);
    }

    [DatabaseFact]
    public async Task The_next_level_waits_for_the_day_the_last_letter_of_the_invoice_says()
    {
        await using var own = new PaymentsFactory();
        var admin = TestActors.Admin(await own.CompanyAsync());
        var levels = await own.DunAsync(admin, d => d.LevelsAsync());
        levels = await own.DunAsync(admin, d => d.SaveLevelsAsync([levels.Levels[0], levels.Levels[1] with { PaymentDays = 21 }, levels.Levels[2]], levels.Revision));
        var contact = await own.CustomerAsync(admin);
        var old = (await own.ItemOfAsync(admin, (await own.OverdueAsync(admin, contact, 45)).Id)).Item.Id;
        await own.DunAsync(admin, d => d.RunAsync(new DunningSelection([old])));
        own.Clock.Advance(TimeSpan.FromDays(14));
        var day = Today.AddDays(14);

        // one letter over both, of the second level: the younger invoice gets the first one, whose days would be over earlier
        var young = await own.InvoiceForAsync(admin, contact, d => d with { DocumentDate = day.AddDays(-24) });
        await own.DispatchAsync();
        var other = (await own.ItemOfAsync(admin, young.Id)).Item.Id;
        var notice = Assert.Single((await own.DunAsync(admin, d => d.RunAsync(new DunningSelection([old, other])))).Notices);
        Assert.Equal((2, day.AddDays(21)), (notice.Level, notice.PayUntil));
        await own.DunAsync(admin, d => d.SaveLevelsAsync([.. levels.Levels.Select(l => l with { PaymentDays = 0 })], levels.Revision)); // changed later: the letter says what it said
        Assert.Empty((await own.DunAsync(admin, d => d.ProposeAsync(day.AddDays(14)))).Contacts);
        Assert.Empty((await own.DunAsync(admin, d => d.ProposeAsync(notice.PayUntil))).Contacts);
        var next = Assert.Single((await own.DunAsync(admin, d => d.ProposeAsync(notice.PayUntil.AddDays(1)))).Contacts);
        Assert.Equal([3, 2], next.Items.Select(i => i.Level));
    }

    [DatabaseFact]
    public async Task The_own_text_of_a_level_is_for_customers_in_the_language_of_the_company()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var levels = await app.DunAsync(admin, d => d.LevelsAsync());
        await app.DunAsync(admin, d => d.SaveLevelsAsync([levels.Levels[0] with { Text = "Bitte zahlen." }, .. levels.Levels.Skip(1)], levels.Revision));
        var german = await app.OverdueAsync(admin, await app.CustomerAsync(admin), 30);
        var english = await app.OverdueAsync(admin, await app.CustomerAsync(admin, c => c with { Language = "en" }), 30);
        Assert.Contains("Bitte zahlen.", await TextAsync(app, admin, await RunAsync(admin, german.Id)), StringComparison.Ordinal);
        var text = await TextAsync(app, admin, await RunAsync(admin, english.Id));
        Assert.DoesNotContain("Bitte zahlen.", text, StringComparison.Ordinal);
        Assert.Contains("may have slipped your mind", text, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Who_may_not_send_a_letter_does_not_send_it_with_the_run()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (to, item, _) = await DueAsync(admin);
        var half = TestActors.Person(company, PaymentsModule.Read, PaymentsModule.Dunning, PaymentScope.ReadInvoices);
        Assert.Equal("forbidden", await CodeAsync(() => app.DunAsync(half, d => d.RunAsync(new DunningSelection([item], SendMail: true)))));
        Assert.Equal(0, (await app.DunAsync(admin, d => d.NoticesAsync(Contracts.Lists.ListRequest.Default))).Total);
        using (var client = app.ClientAs(half))
        {
            Assert.DoesNotContain("name=\"Mail\"", await client.AssertPageAsync("/payments/Dunning"), StringComparison.Ordinal);
        }

        // writing them is allowed
        Assert.Single((await app.DunAsync(half, d => d.RunAsync(new DunningSelection([item])))).Notices);
        await app.SendMailAsync();
        Assert.Empty(To(to));
    }

    [DatabaseFact]
    public async Task Why_a_mail_failed_is_said_to_whoever_may_read_the_address()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (to, item, _) = await DueAsync(admin);
        app.Transport.Answer = m => m.To.ToString().Contains(to, StringComparison.Ordinal) ? new MailTransportException($"550 5.1.1 <{to}>: Recipient address rejected") { IsFinal = true } : null;
        try
        {
            var notice = Assert.Single((await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([item], SendMail: true)))).Notices).Id;
            await app.SendMailAsync();
            Assert.Contains(to, (await app.DunAsync(admin, d => d.NoticeAsync(notice)))!.MailError, StringComparison.Ordinal);
            var half = TestActors.Person(company, PaymentsModule.Read, PaymentScope.ReadInvoices);
            var seen = (await app.DunAsync(half, d => d.NoticeAsync(notice)))!;
            Assert.Equal((DunningMailState.Failed, null), (seen.Mail, seen.MailError));
            using var client = app.ClientAs(half);
            var page = await client.AssertPageAsync("/payments/Dunning/Notice?id=" + notice);
            Assert.Contains("data-notice-mail=\"Failed\"", page, StringComparison.Ordinal);
            Assert.DoesNotContain(to, page, StringComparison.Ordinal);
        }
        finally
        {
            app.Transport.Answer = null;
        }
    }

    [DatabaseFact]
    public async Task A_notification_of_a_letter_needs_the_right_to_read_invoices()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        async Task<BizActor> PersonAsync(string role, params string[] rights)
        {
            await app.AsAsync(admin, async sp =>
            {
                var roles = sp.GetRequiredService<RoleService>();
                var saved = await roles.SaveAsync(new Contracts.Rights.RoleInput { Key = role, Name = role }, null);
                await roles.SetRightsAsync(saved.Id, rights, saved.Revision);
            });
            var person = await app.CreatePersonAsync(company, role);
            return TestActors.Person(company, rights) with { PersonId = person.PersonId };
        }

        var bare = await PersonAsync("kasse", PaymentsModule.Read);
        var half = await PersonAsync("buch", PaymentsModule.Read, PaymentScope.ReadInvoices);
        Assert.DoesNotContain(await app.NotificationsAsync(bare, n => n.SubscribableAsync()), e => e.Type.StartsWith("payments.", StringComparison.Ordinal));
        Assert.Contains(await app.NotificationsAsync(half, n => n.SubscribableAsync()), e => e.Type == PaymentsEvents.DunningSent);
        await app.NotificationsAsync(half, n => n.SetSubscriptionsAsync([PaymentsEvents.DunningSent]));

        // one from the time when the person still had the right
        await app.AsAsync(TestActors.System(company), async sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>();
            db.Add(new NotificationSubscription { AccountId = bare.PersonId!.Value, EventType = PaymentsEvents.DunningSent });
            await db.SaveChangesAsync();
        });
        var (_, item, _) = await DueAsync(admin);
        var number = Assert.Single((await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([item])))).Notices).Number;
        await app.DispatchAsync();
        Assert.Empty((await app.NotificationsAsync(bare, n => n.ListAsync(new Contracts.Notifications.NotificationQuery()))).Items);
        Assert.Contains(number, Assert.Single((await app.NotificationsAsync(half, n => n.ListAsync(new Contracts.Notifications.NotificationQuery()))).Items).Body, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_task_of_a_rule_on_letters_is_seen_by_whoever_may_read_the_letter()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Automation, withRequirements: true));
        await app.AsAsync(admin, sp => sp.GetRequiredService<RuleService>().SaveAsync(
            new RuleInput { Name = "Nachfassen", EventType = PaymentsEvents.DunningSent, Actions = [AutomationFactory.Todo("Nachfassen {number}: {total}")] }));
        var (_, item, _) = await DueAsync(admin);
        var notice = Assert.Single((await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([item])))).Notices);
        await app.DispatchAsync();

        Assert.Empty(await PointsAsync(TestActors.Person(company, PaymentScope.ReadInvoices)));
        Assert.Empty(await PointsAsync(TestActors.Person(company, PaymentsModule.Read)));
        var point = Assert.Single(await PointsAsync(TestActors.Person(company, PaymentsModule.Read, PaymentScope.ReadInvoices)));
        Assert.Contains(notice.Number, point.Title, StringComparison.Ordinal);
        Assert.Equal("/payments/Dunning/Notice?id=" + notice.Id, point.ActionHref);

        async Task<List<TodoDto>> PointsAsync(BizActor actor) =>
            [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items.Where(t => t.Title.Contains("Nachfassen", StringComparison.Ordinal))];
    }

    [DatabaseFact]
    public async Task A_run_over_many_invoices_reaches_its_page()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        await DueAsync(admin);
        using var client = app.ClientAs(admin);
        var token = await client.TokenAsync("/payments/Dunning");
        using var content = new FormUrlEncodedContent(Enumerable.Range(0, 1100).Select(_ => KeyValuePair.Create("Items", Guid.NewGuid().ToString()))
            .Append(KeyValuePair.Create("AsOf", "2026-06-15")).Append(KeyValuePair.Create("__RequestVerificationToken", token)));
        using var response = await client.PostAsync(new Uri("/payments/Dunning", UriKind.Relative), content);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode); // the handler read them all: none of them exists
    }

    [DatabaseFact]
    public async Task A_run_sent_twice_says_that_the_letters_are_written()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var (_, item, number) = await DueAsync(admin);
        using var client = app.ClientAs(admin);
        var token = await client.TokenAsync("/payments/Dunning");
        async Task<string> PostAsync()
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["Items"] = item.ToString(), ["AsOf"] = "2026-06-15", ["__RequestVerificationToken"] = token });
            using var response = await client.PostAsync(new Uri("/payments/Dunning", UriKind.Relative), content);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            return response.Headers.Location!.ToString();
        }

        await client.TextAsync(await PostAsync());
        var target = await PostAsync();
        Assert.Equal("/payments/Dunning/Notices", target);
        var page = await client.TextAsync(target);
        Assert.DoesNotContain("nicht gemahnt", page, StringComparison.Ordinal);
        Assert.Contains($"Heute schon gemahnt: {number}.", page, StringComparison.Ordinal);
    }

    private async Task<DunningNoticeDetailDto> NoticeAsync(BizActor admin, Guid id) => (await app.DunAsync(admin, d => d.NoticeAsync(id)))!;

    /// <summary>The letter is not sent any more: the page and the refusal say <paramref name="why"/>.</summary>
    private async Task RefusedAsync(BizActor admin, Guid id, string why)
    {
        var detail = await NoticeAsync(admin, id);
        Assert.Equal((false, true), (detail.CanSend, detail.Changed));
        using var client = app.ClientAs(admin);
        var page = await client.AssertPageAsync("/payments/Dunning/Notice?id=" + id);
        Assert.Contains("Seitdem hat sich etwas ge\u00e4ndert", page, StringComparison.Ordinal);
        Assert.Contains(why, page, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"notice-send\"", page, StringComparison.Ordinal);
        using var refused = await client.PostJsonAsync($"/api/apps/v1/payments/dunning/notices/{id}/send", new DunningMailInput());
        Assert.Contains(why, (await refused.ProblemAsync(HttpStatusCode.UnprocessableEntity, "notice_changed")).GetProperty("detail").GetString()!, StringComparison.Ordinal);
    }

    private static string Address() => "kunde-" + Guid.NewGuid().ToString("N")[..10] + "@mahn.example";

    private async Task<(string To, Guid Item, string Number)> DueAsync(BizActor admin)
    {
        var to = Address();
        var invoice = await app.OverdueAsync(admin, await app.CustomerAsync(admin, c => c with { InvoiceEmail = to }), 30);
        return (to, (await app.ItemOfAsync(admin, invoice.Id)).Item.Id, invoice.Number!);
    }

    private List<MimeMessage> To(string address) => [.. app.Transport.Sent.Where(m => m.To.ToString().Contains(address, StringComparison.Ordinal))];

    /// <summary>Writes one letter over <paramref name="invoices"/>.</summary>
    private async Task<Guid> RunAsync(BizActor admin, params Guid[] invoices)
    {
        var items = new List<Guid>();
        foreach (var invoice in invoices)
        {
            items.Add((await app.ItemOfAsync(admin, invoice)).Item.Id);
        }

        return Assert.Single((await app.DunAsync(admin, d => d.RunAsync(new DunningSelection(items)))).Notices).Id;
    }

    private static async Task<string> TextAsync(PaymentsFactory app, BizActor admin, Guid notice)
    {
        using var document = PdfDocument.Open((await app.DunAsync(admin, d => d.NoticePdfAsync(notice)))!.Content);
        return string.Join(' ', document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text)).Replace('\u00a0', ' ');
    }
}
