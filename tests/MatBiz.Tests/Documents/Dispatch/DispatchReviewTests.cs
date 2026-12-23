using System.Net;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Sales;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Documents.Dispatch;

/// <summary>What the review of the sending found (V-11): a mail that waits, several mails of one document, the day it went out, and what the person wrote.</summary>
[Collection(DispatchCollection.Name)]
public sealed class DispatchReviewTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task A_document_cancelled_while_its_mail_waits_is_not_mailed()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var to = DispatchKit.Address();
        var invoice = await app.InvoiceForMailAsync(admin, to);
        await app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput()));
        await app.CancelAsync(admin, invoice.Id);
        await app.SendMailAsync();
        await AssertNotSentAsync();

        // nor from the mail log, where it can be sent once more
        Assert.Equal(MailDeliveryState.Failed, (await app.RetryAsync(admin, Assert.Single(await app.DispatchesAsync(admin, invoice.Id)))).State);
        await app.SendMailAsync();
        await AssertNotSentAsync();

        // another mail about the document (a rule that tells the staff) is none of the sending and goes out
        var staff = DispatchKit.Address();
        await app.AsAsync(admin, sp => sp.GetRequiredService<IMail>().QueueAsync(new MailRequest(staff, null, "Storniert", "Hallo", Record: new RecordRef(DocumentRecord.Type, invoice.Id))));
        await app.SendMailAsync();
        Assert.Single(app.MailsTo(staff));

        async Task AssertNotSentAsync()
        {
            Assert.Empty(app.MailsTo(to));
            var row = Assert.Single(await app.DispatchesAsync(admin, invoice.Id));
            Assert.Equal((DispatchState.Failed, "Der Beleg ist storniert und wird nicht mehr versendet.", null), (row.State, row.Error, row.Sent));
            var now = await app.GetAsync(admin, invoice.Id);
            Assert.Equal((null, null), (now.FirstSentDate, now.LastSentDate));
        }
    }

    [DatabaseFact]
    public async Task All_mails_of_a_document_decide_whether_another_one_follows()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var to = DispatchKit.Address();
        var invoice = await app.InvoiceForMailAsync(admin, to);
        await FailAsync(admin, invoice, to, null);
        await FailAsync(admin, invoice, to, null);
        var first = (await app.DispatchesAsync(admin, invoice.Id))[^1];

        // the first one waits again: nothing else goes out, whatever became of the second
        await AnsweringAsync(to, () => new MailDeferredException(app.Clock.GetUtcNow().AddHours(1), "Das Tageslimit ist erreicht."), () => app.RetryAsync(admin, first));
        Assert.Equal((first.Id, DispatchState.Waiting, 3), Decides(await app.SendingAsync(admin, d => d.ProposeAsync(invoice.Id))));
        Assert.Equal("mail_waiting", await SendAsync(admin, invoice, 3));
        using var client = app.ClientAs(admin);
        Assert.DoesNotContain("id=\"doc-send\"", await client.AssertPageAsync("/doc/Send?id=" + invoice.Id), StringComparison.Ordinal);
        Assert.DoesNotContain("/doc/Send?", await client.AssertPageAsync("/doc/Dispatch?id=" + invoice.Id), StringComparison.Ordinal);
        Assert.Contains("Mail an " + to + " wartet", await client.AssertPageAsync("/invoicing/Invoices/Details?id=" + invoice.Id), StringComparison.Ordinal);

        // it went out: only who saw that sends another one
        app.Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        await app.SendMailAsync();
        Assert.Single(app.MailsTo(to));
        Assert.Equal((first.Id, DispatchState.Sent, 4), Decides(await app.SendingAsync(admin, d => d.ProposeAsync(invoice.Id))));
        Assert.Contains("per Mail an " + to, await client.AssertPageAsync("/invoicing/Invoices/Details?id=" + invoice.Id), StringComparison.Ordinal);
        Assert.Equal("mail_sent", await SendAsync(admin, invoice));
        Assert.Equal("mail_sent", await SendAsync(admin, invoice, automatic: true));
        Assert.Equal("mail_changed", await SendAsync(admin, invoice, 3));
        Assert.Null(await SendAsync(admin, invoice, 4));
        await app.SendMailAsync();

        // the first one is unclear, the second surely did not arrive
        var other = await app.InvoiceForMailAsync(admin, to);
        await FailAsync(admin, other, to, null, mayHaveArrived: true);
        await FailAsync(admin, other, to, 3);
        Assert.Equal(DispatchState.Unclear, (await app.SendingAsync(admin, d => d.ProposeAsync(other.Id))).Last!.State);
        Assert.Equal("mail_unclear", await SendAsync(admin, other));
        Assert.Equal("mail_unclear", await SendAsync(admin, other, automatic: true));

        static (Guid, DispatchState, int) Decides(DispatchProposalDto proposal) => (proposal.Last!.Id, proposal.Last.State, proposal.Attempt);
    }

    [DatabaseFact]
    public async Task A_page_that_was_open_while_the_failed_mail_went_out_after_all_sends_no_second_one()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        foreach (var unclear in new[] { false, true })
        {
            var to = DispatchKit.Address();
            var invoice = await app.InvoiceForMailAsync(admin, to);
            await FailAsync(admin, invoice, to, null);
            var seen = (await app.SendingAsync(admin, d => d.ProposeAsync(invoice.Id))).Attempt;
            var failed = Assert.Single(await app.DispatchesAsync(admin, invoice.Id));
            await AnsweringAsync(to, () => unclear ? new MailTransportException("Keine Antwort.") { IsFinal = true, MayHaveArrived = true } : null, () => app.RetryAsync(admin, failed));
            await app.DispatchAsync();

            Assert.Equal("mail_changed", await SendAsync(admin, invoice, seen));
            Assert.Equal(unclear ? 0 : 1, app.MailsTo(to).Count);
            Assert.Null(await SendAsync(admin, invoice, (await app.SendingAsync(admin, d => d.ProposeAsync(invoice.Id))).Attempt));
        }
    }

    [DatabaseFact]
    public async Task A_mail_that_failed_after_an_earlier_one_went_out_still_shows()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var (wrong, right) = (DispatchKit.Address(), DispatchKit.Address());
        var invoice = await app.InvoiceForMailAsync(admin, wrong);
        Assert.Null(await SendAsync(admin, invoice));
        await app.SendMailAsync();
        var seen = await app.SendingAsync(admin, d => d.ProposeAsync(invoice.Id));
        Assert.Null(seen.Failed);
        app.Clock.Advance(TimeSpan.FromMinutes(5));
        await app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(To: right, Attempt: seen.Attempt)));
        await AnsweringAsync(right, () => new MailTransportException("Diese Adresse gibt es nicht.") { IsFinal = true }, () => app.SendMailAsync());

        var now = await app.SendingAsync(admin, d => d.ProposeAsync(invoice.Id));
        Assert.Equal((wrong, DispatchState.Sent, right, DispatchState.Failed), (now.Last!.To, now.Last.State, now.Failed!.To, now.Failed.State));
        using var client = app.ClientAs(admin);
        var page = await client.AssertPageAsync("/doc/Send?id=" + invoice.Id);
        Assert.Contains("Schon gesendet an " + wrong, page, StringComparison.Ordinal);
        Assert.Contains("Die letzte Mail an " + right + " ging nicht hinaus: Diese Adresse gibt es nicht.", page, StringComparison.Ordinal);
        Assert.Contains("Mail an " + right, await client.AssertPageAsync("/invoicing/Invoices/Details?id=" + invoice.Id), StringComparison.Ordinal);

        // sent once more from the mail log it is the last thing that happened, and nothing failed any more
        app.Clock.Advance(TimeSpan.FromMinutes(5));
        await app.RetryAsync(admin, now.Failed);
        await app.DispatchAsync();
        Assert.Null((await app.SendingAsync(admin, d => d.ProposeAsync(invoice.Id))).Failed);
        Assert.Contains("per Mail an " + right, await client.AssertPageAsync("/invoicing/Invoices/Details?id=" + invoice.Id), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_unclear_mail_stays_unclear_until_it_went_out()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var to = DispatchKit.Address();
        var invoice = await app.InvoiceForMailAsync(admin, to);
        await FailAsync(admin, invoice, to, null, mayHaveArrived: true);
        await AnsweringAsync(to, () => new MailTransportException("Keine Verbindung.") { IsFinal = true }, async () => await app.RetryAsync(admin, await OnlyAsync()));
        await app.DispatchAsync();
        var row = await OnlyAsync();
        Assert.Equal((DispatchState.Unclear, "Keine Verbindung."), (row.State, row.Error));
        Assert.Equal("mail_unclear", await SendAsync(admin, invoice));
        Assert.Equal("mail_unclear", await SendAsync(admin, invoice, automatic: true));

        await app.RetryAsync(admin, row);
        await app.DispatchAsync();
        row = await OnlyAsync();
        Assert.Equal((DispatchState.Sent, null), (row.State, row.Error));
        Assert.Equal("mail_sent", await SendAsync(admin, invoice, automatic: true));

        async Task<DispatchDto> OnlyAsync() => Assert.Single(await app.DispatchesAsync(admin, invoice.Id));
    }

    [DatabaseFact]
    public async Task The_sent_date_is_the_day_the_mail_went_out_where_the_company_is()
    {
        const string zone = "Pacific/Auckland";
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.AsAsync(admin, async sp =>
        {
            var current = await sp.GetRequiredService<Contracts.Companies.ICompanyReader>().CurrentAsync();
            await sp.GetRequiredService<CompanyService>().SaveAsync(current.Id, current.ToInput() with { TimeZone = zone }, current.Revision);
        });
        var invoice = await app.InvoiceForMailAsync(admin, DispatchKit.Address());
        await app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput()));

        // it goes out in the evening here, when the next day has begun there
        while (DayIn(zone) == DayIn(BizActor.DefaultTimeZone))
        {
            app.Clock.Advance(TimeSpan.FromHours(1));
        }

        var (day, moment) = (DayIn(zone), app.Clock.GetUtcNow().UtcDateTime);
        await app.Services.GetRequiredService<MailSender>().SendDueAsync();

        // the news of it comes days later: MatBiz was stopped in between
        app.Clock.Advance(TimeSpan.FromDays(3));
        await app.DispatchAsync();
        var sent = await app.GetAsync(admin, invoice.Id);
        Assert.Equal((day, day), (sent.FirstSentDate, sent.LastSentDate));
        Assert.Equal(moment, Assert.Single(await app.DispatchesAsync(admin, invoice.Id)).Sent!.Value, TimeSpan.FromSeconds(1));

        DateOnly DayIn(string id) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(app.Clock.GetUtcNow(), id).Date);
    }

    [DatabaseFact]
    public async Task What_a_person_emptied_is_not_filled_in_again()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var to = DispatchKit.Address();
        var invoice = await app.InvoiceForMailAsync(admin, to);
        var url = "/doc/Send?id=" + invoice.Id;
        var fields = new Dictionary<string, string> { ["Id"] = invoice.Id.ToString(), ["Attempt"] = "1", ["To"] = to, ["Subject"] = " ", ["Body"] = string.Empty, ["AttachFiles"] = "true" };
        using var client = app.ClientAs(admin);
        using (var wrong = await client.PostFormAsync(url, fields))
        {
            // nobody sends a mail without a subject: said at its field, which stays empty
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            var page = WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync());
            Assert.Contains("Trage einen Betreff ein.", page, StringComparison.Ordinal);
            Assert.DoesNotContain("value=\"Rechnung " + invoice.Number, page, StringComparison.Ordinal);
        }

        Assert.Empty(await app.DispatchesAsync(admin, invoice.Id));
        fields["Subject"] = "Ihre Rechnung";
        using (var done = await client.PostFormAsync(url, fields))
        {
            Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        }

        await app.SendMailAsync();
        var mail = Assert.Single(app.MailsTo(to));
        Assert.Equal(("Ihre Rechnung", string.Empty), (mail.Subject, mail.TextBody!.Trim()));

        // the same for a client: null is the proposal, an empty text is empty
        Assert.Equal("required", await CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(Subject: string.Empty, Attempt: 3)))));
        Assert.Equal("Rechnung " + invoice.Number, (await app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(Body: string.Empty, Attempt: 3)))).Subject);
        await app.SendMailAsync();
        Assert.Equal(string.Empty, app.MailsTo(to)[^1].TextBody!.Trim());
    }

    [DatabaseFact]
    public async Task Whoever_may_not_see_the_prices_sends_the_paper_only_to_the_customer()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var packer = TestActors.Person(company, SalesModule.DeliveriesRead, SalesModule.DeliveriesWrite); // no order, no price
        await app.SetKernelAsync(company, (DocumentDispatchService.CopyToSetting, "archiv@example.com; buch@example.com"));
        await app.DeliveryPricesAsync(company, true);
        var to = DispatchKit.Address();
        var delivery = await app.DeliveryForMailAsync(admin, to);
        var proposal = await app.SendingAsync(packer, d => d.ProposeAsync(delivery.Id));
        Assert.Equal((true, to), (proposal.RecipientFixed, proposal.To));
        Assert.False((await app.SendingAsync(admin, d => d.ProposeAsync(delivery.Id))).RecipientFixed);
        foreach (var input in new[] { new DispatchInput(To: "ich@example.com"), new DispatchInput(To: to + ", ich@example.com"), new DispatchInput(Cc: "ich@example.com"), new DispatchInput(Cc: "archiv@example.com, ich@example.com") })
        {
            Assert.Equal("recipient_fixed", await CodeAsync(() => app.SendingAsync(packer, d => d.SendAsync(delivery.Id, input))));
        }

        Assert.Empty(await app.DispatchesAsync(admin, delivery.Id));

        // the page shows both fields, but nobody types in them; what somebody posts all the same is refused
        var url = "/doc/Send?id=" + delivery.Id;
        var fields = new Dictionary<string, string> { ["Id"] = delivery.Id.ToString(), ["Attempt"] = "1", ["To"] = "ich@example.com", ["Subject"] = "Ihre Lieferung", ["Body"] = "Hallo", ["AttachFiles"] = "true" };
        using var client = app.ClientAs(packer);
        var page = await client.AssertPageAsync(url);
        Assert.All(["To", "Cc"], name => Assert.Matches($"<input(?=[^>]*name=\"{name}\")(?=[^>]*\\sdisabled)[^>]*>", page));
        Assert.Contains("value=\"" + to + "\"", page, StringComparison.Ordinal);
        using (var refused = await client.PostFormAsync(url, fields))
        {
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            Assert.Contains("Diesen Beleg kannst du nur an den Kunden senden, weil er Preise zeigt.", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        Assert.Empty(await app.DispatchesAsync(admin, delivery.Id));
        fields.Remove("To");
        using (var done = await client.PostFormAsync(url, fields))
        {
            Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        }

        await app.SendMailAsync();
        Assert.Equal("archiv@example.com, buch@example.com", string.Join(", ", Assert.Single(app.MailsTo(to)).Cc.Mailboxes.Select(m => m.Address)));

        // one of the two copies or none is fine, and so is the customer written another way
        Assert.Null(await CodeAsync(() => app.SendingAsync(packer, d => d.SendAsync(delivery.Id, new DispatchInput(To: to.ToUpperInvariant(), Cc: "buch@example.com", Attempt: 3)))));

        // nobody to send it to: the address belongs to the customer
        var silent = await app.DeliveryForMailAsync(admin, null);
        Assert.Equal("required", await CodeAsync(() => app.SendingAsync(packer, d => d.SendAsync(silent.Id, new DispatchInput()))));
        Assert.Equal("recipient_fixed", await CodeAsync(() => app.SendingAsync(packer, d => d.SendAsync(silent.Id, new DispatchInput(To: "ich@example.com")))));

        // a paper without prices goes wherever the person says
        await app.DeliveryPricesAsync(company, false);
        var plain = await app.DeliveryForMailAsync(admin, null);
        Assert.False((await app.SendingAsync(packer, d => d.ProposeAsync(plain.Id))).RecipientFixed);
        Assert.Null(await CodeAsync(() => app.SendingAsync(packer, d => d.SendAsync(plain.Id, new DispatchInput(To: "ich@example.com")))));
    }

    [DatabaseFact]
    public async Task Every_tab_of_a_document_shows_all_its_tabs()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var invoice = await app.InvoiceForMailAsync(admin, DispatchKit.Address());
        await app.DispatchAsync();
        using var client = app.ClientAs(admin);
        string[] tabs = ["/invoicing/Invoices/Details?id=" + invoice.Id + "&tab=attachments", "/doc/Dispatch?id=" + invoice.Id, "/payments/Document?id=" + invoice.Id];
        foreach (var page in tabs.Append("/invoicing/Invoices/Details?id=" + invoice.Id))
        {
            var html = await client.AssertPageAsync(page);
            Assert.All(tabs, tab => Assert.Contains("href=\"" + tab + "\"", html, StringComparison.Ordinal));
            Assert.Equal(1, html.Split("href=\"" + tabs[0] + "\"").Length - 1);
        }
    }

    private Task<string?> SendAsync(BizActor actor, DocumentDto document, int? attempt = null, bool automatic = false) =>
        CodeAsync(() => app.SendingAsync(actor, d => d.SendAsync(document.Id, new DispatchInput(Attempt: attempt), automatic)));

    /// <summary>A mail of the document that fails for good.</summary>
    private async Task FailAsync(BizActor actor, DocumentDto document, string to, int? attempt, bool mayHaveArrived = false)
    {
        Assert.Null(await SendAsync(actor, document, attempt));
        await AnsweringAsync(to, () => new MailTransportException("Diese Adresse gibt es nicht.") { IsFinal = true, MayHaveArrived = mayHaveArrived }, () => app.SendMailAsync());
    }

    /// <summary>Runs <paramref name="action"/> while every mail to <paramref name="to"/> ends as <paramref name="answer"/> says.</summary>
    private async Task AnsweringAsync(string to, Func<Exception?> answer, Func<Task> action)
    {
        app.Transport.Answer = m => m.To.ToString().Contains(to, StringComparison.Ordinal) ? answer() : null;
        try
        {
            await action();
        }
        finally
        {
            app.Transport.Answer = null;
        }
    }
}
