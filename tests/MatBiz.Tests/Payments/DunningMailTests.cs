using System.Net;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Modules;
using MatBiz.Payments;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Payments;

/// <summary>The letters by mail and the pages of the dunning. The mails go into memory (<see cref="PaymentsFactory.Transport"/>); each test looks for its own address.</summary>
[Collection(PaymentsCollection.Name)]
public sealed class DunningMailTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task A_notice_is_sent_with_the_template_of_its_level()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var levels = await app.DunAsync(admin, d => d.LevelsAsync());
        await app.DunAsync(admin, d => d.SaveLevelsAsync([levels.Levels[0] with { MailTemplate = "payments.dunning.2" }, .. levels.Levels.Skip(1)], levels.Revision));
        var (to, item, number) = await DueAsync(admin);
        var silent = await app.CustomerAsync(admin); // has no address
        var printed = (await app.ItemOfAsync(admin, (await app.OverdueAsync(admin, silent, 30)).Id)).Item.Id;

        var run = await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([item, printed], SendMail: true)));
        Assert.Equal((2, 1), (run.Notices.Count, run.NotSent));
        var notice = run.Notices.Single(n => n.MailTo == to);
        Assert.Equal(DunningMailState.Waiting, notice.Mail);
        var paper = run.Notices.Single(n => n.Id != notice.Id);
        Assert.Equal((DunningMailState.None, null), (paper.Mail, paper.MailTo));

        await app.SendMailAsync();
        var mail = Assert.Single(To(to));
        Assert.Equal("Zahlungserinnerung " + notice.Number, mail.Subject);
        Assert.Contains("trotz Erinnerung", mail.TextBody, StringComparison.Ordinal); // the text of the template of the second level
        Assert.Contains(number, mail.TextBody, StringComparison.Ordinal);
        Assert.Contains("238,00", mail.TextBody, StringComparison.Ordinal);
        Assert.Contains("22.06.2026", mail.TextBody, StringComparison.Ordinal);
        var attachment = Assert.IsType<MimePart>(Assert.Single(mail.Attachments), exactMatch: false);
        Assert.Equal(notice.Number + ".pdf", attachment.FileName);
        Assert.Equal((DunningMailState.Sent, false), await StateAsync(admin, notice.Id));

        // sent is sent: neither a click nor a second one at the same moment sends it again
        Assert.Equal("mail_sent", await CodeAsync(() => SendAsync(admin, notice.Id)));

        // the one without an address: at the letter, with the address typed there
        Assert.Equal("required", await CodeAsync(() => SendAsync(admin, paper.Id)));
        Assert.Equal("mail_bad_address", await CodeAsync(() => SendAsync(admin, paper.Id, "kein-at")));
        var typed = Address();
        var sent = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => CodeAsync(() => SendAsync(admin, paper.Id, typed))));
        Assert.Equal((1, 4), (sent.Count(c => c is null), sent.Count(c => c == "mail_waiting")));
        await app.SendMailAsync();
        Assert.Single(To(typed));
    }

    [DatabaseFact]
    public async Task A_mail_that_waits_or_may_have_arrived_is_never_sent_twice()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (later, first, _) = await DueAsync(admin);
        var (lost, second, _) = await DueAsync(admin);
        var (wrong, third, _) = await DueAsync(admin);
        var tries = 0;
        app.Transport.Answer = m => m.To.ToString() switch
        {
            var to when to.Contains(later, StringComparison.Ordinal) => new MailDeferredException(app.Clock.GetUtcNow().AddHours(3), "Das Tageslimit ist erreicht."),
            var to when to.Contains(lost, StringComparison.Ordinal) => new MailTransportException("Keine Antwort.") { IsFinal = true, MayHaveArrived = true },
            var to when to.Contains(wrong, StringComparison.Ordinal) && Interlocked.Increment(ref tries) == 1 => new MailTransportException("Diese Adresse gibt es nicht.") { IsFinal = true },
            _ => null,
        };
        try
        {
            var run = await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([second, third], SendMail: true)));
            Assert.Equal((2, 0), (run.Notices.Count, run.NotSent));
            await app.SendMailAsync();

            // nobody knows: shown as such, never sent again
            Assert.Equal((DunningMailState.Unclear, false), await StateAsync(admin, Of(lost)));
            Assert.Equal("mail_unclear", await CodeAsync(() => SendAsync(admin, Of(lost))));
            using (var client = app.ClientAs(admin))
            {
                var page = await client.AssertPageAsync("/payments/Dunning/Notice?id=" + Of(lost));
                Assert.Contains("data-notice-mail=\"Unclear\"", page, StringComparison.Ordinal);
                Assert.DoesNotContain("notice-send", page, StringComparison.Ordinal);
            }

            // it surely did not arrive: once more, by hand
            Assert.Equal((DunningMailState.Failed, true), await StateAsync(admin, Of(wrong)));
            await SendAsync(admin, Of(wrong));
            await app.SendMailAsync();
            Assert.Equal((DunningMailState.Sent, false), await StateAsync(admin, Of(wrong)));
            Assert.Single(To(wrong));
            Assert.Empty(To(lost));

            // a way that takes none for hours: it waits, shown with the reason, and is not sent again
            var waits = Assert.Single((await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([first], SendMail: true)))).Notices).Id;
            await app.SendMailAsync();
            Assert.Equal((DunningMailState.Waiting, false), await StateAsync(admin, waits));
            Assert.Equal("mail_waiting", await CodeAsync(() => SendAsync(admin, waits)));
            Assert.Equal("Das Tageslimit ist erreicht.", (await app.DunAsync(admin, d => d.NoticeAsync(waits)))!.MailError);
            using (var client = app.ClientAs(admin))
            {
                Assert.Contains("data-notice-mail=\"Waiting\"", await client.AssertPageAsync("/payments/Dunning/Notice?id=" + waits), StringComparison.Ordinal);
            }

            Guid Of(string to) => run.Notices.Single(n => n.MailTo == to).Id;
        }
        finally
        {
            app.Transport.Answer = null;
        }
    }

    [DatabaseFact]
    public async Task A_letter_whose_mail_is_unclear_stays_so_when_a_later_attempt_fails()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var (to, item, _) = await DueAsync(admin);
        Exception? answer = new MailTransportException("Keine Antwort.") { IsFinal = true, MayHaveArrived = true };
        app.Transport.Answer = m => m.To.ToString().Contains(to, StringComparison.Ordinal) ? answer : null;
        try
        {
            var notice = Assert.Single((await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([item], SendMail: true)))).Notices);
            await app.SendMailAsync();
            Assert.Equal((DunningMailState.Unclear, false), await StateAsync(admin, notice.Id));

            // from the mail log: this time it surely did not go out, but the first one may have arrived
            var record = new Contracts.Records.RecordRef(PaymentsNames.NoticeRecord, notice.Id);
            var mail = Assert.Single(await app.AsAsync(admin, sp => sp.GetRequiredService<IMail>().ForRecordAsync(record))).Id;
            answer = new MailTransportException("Keine Verbindung.") { IsFinal = true };
            await RetryAsync(mail);
            Assert.Equal((DunningMailState.Unclear, false), await StateAsync(admin, notice.Id));
            Assert.Equal("mail_unclear", await CodeAsync(() => SendAsync(admin, notice.Id)));

            // and now it went out
            answer = null;
            await RetryAsync(mail);
            Assert.Equal((DunningMailState.Sent, false), await StateAsync(admin, notice.Id));
        }
        finally
        {
            app.Transport.Answer = null;
        }

        async Task RetryAsync(Guid mail)
        {
            await app.AsAsync(admin, sp => sp.GetRequiredService<IMail>().RetryAsync(mail));
            await app.DispatchAsync();
        }
    }

    [DatabaseFact]
    public async Task A_letter_whose_invoices_are_settled_is_not_sent_any_more()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var (to, item, _) = await DueAsync(admin);
        var notice = Assert.Single((await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([item])))).Notices);
        Assert.Equal((DunningMailState.None, true), await StateAsync(admin, notice.Id));
        await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 238m, Allocations = [new AllocationInput(item, 238m)] }));
        Assert.Equal((DunningMailState.None, false), await StateAsync(admin, notice.Id));
        Assert.Equal("nothing_open", await CodeAsync(() => SendAsync(admin, notice.Id)));
        Assert.Empty(To(to));
    }

    [DatabaseFact]
    public async Task What_became_of_a_mail_is_learned_when_the_module_is_switched_on_again()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (to, item, _) = await DueAsync(admin);
        var notice = Assert.Single((await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([item], SendMail: true)))).Notices);
        await app.WhileOffAsync(company, ModuleIds.Payments, async () =>
        {
            await app.SendMailAsync();
            Assert.Single(To(to));
        });
        Assert.Equal((DunningMailState.Sent, false), await StateAsync(admin, notice.Id));
    }

    [DatabaseFact]
    public async Task The_run_is_confirmed_on_its_page_and_says_what_it_left_out()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, c => c with { Name = "Anker GmbH" });
        var one = await app.OverdueAsync(admin, contact, 30);
        var two = await app.OverdueAsync(admin, contact, 20);
        var items = new[] { (await app.ItemOfAsync(admin, one.Id)).Item.Id, (await app.ItemOfAsync(admin, two.Id)).Item.Id };
        using var client = app.ClientAs(admin);
        const string address = "/payments/Dunning";
        var page = await client.AssertPageAsync(address, "Mahnen");
        Assert.Contains("Anker GmbH", page, StringComparison.Ordinal);
        Assert.All(items, i => Assert.Matches($"value=\"{i}\"[^>]*checked", page));
        Assert.DoesNotMatch("<t[dh][^>]*>\\s*<input", page);

        // nothing ticked: said at the form
        using (var none = await PostAsync([]))
        {
            Assert.Equal(HttpStatusCode.OK, none.StatusCode);
            Assert.Contains("W\u00e4hle mindestens eine Rechnung.", WebUtility.HtmlDecode(await none.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        await app.PayAsync(admin, one.Id, 238m);
        string notice;
        using (var done = await PostAsync(items))
        {
            Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
            notice = done.Headers.Location!.ToString();
        }

        page = await client.TextAsync(notice);
        Assert.Contains("MA-2026-0001 ist geschrieben.", page, StringComparison.Ordinal);
        Assert.Contains($"Nicht mehr f\u00e4llig und deshalb nicht gemahnt: {one.Number}.", page, StringComparison.Ordinal);
        Assert.Contains("id=\"notice-send\"", await client.AssertPageAsync(notice), StringComparison.Ordinal);

        // the PDF for the browser, the list, and the run with nothing left to do
        using (var pdf = await client.GetAsync(new Uri(notice + "&handler=Pdf", UriKind.Relative)))
        {
            Assert.Equal((HttpStatusCode.OK, "application/pdf"), (pdf.StatusCode, pdf.Content.Headers.ContentType?.MediaType));
        }

        Assert.Contains("MA-2026-0001", await client.AssertPageAsync("/payments/Dunning/Notices", "Mahnungen"), StringComparison.Ordinal);
        Assert.Contains("Nichts zu mahnen", await client.AssertPageAsync(address), StringComparison.Ordinal);
        Assert.Contains("MA-2026-0001", await client.AssertPageAsync("/payments/Document?id=" + two.Id), StringComparison.Ordinal);

        // sent from its page
        var to = Address();
        using (var sent = await client.PostFormAsync(notice, new Dictionary<string, string> { ["Id"] = notice[(notice.LastIndexOf('=') + 1)..], ["To"] = to }, notice + "&handler=Send"))
        {
            Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        }

        await app.SendMailAsync();
        Assert.Single(To(to));

        async Task<HttpResponseMessage> PostAsync(Guid[] ticked)
        {
            var token = await client.TokenAsync(address);
            using var content = new FormUrlEncodedContent(ticked.Select(i => KeyValuePair.Create("Items", i.ToString()))
                .Append(KeyValuePair.Create("AsOf", "2026-06-15")).Append(KeyValuePair.Create("__RequestVerificationToken", token)));
            return await client.PostAsync(new Uri(address, UriKind.Relative), content);
        }
    }

    [DatabaseFact]
    public async Task A_level_has_a_page_of_its_own()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var list = await client.AssertPageAsync("/payments/Dunning/Levels", "Mahnstufen");
        Assert.Contains("7 Tage nach F\u00e4lligkeit", list, StringComparison.Ordinal);
        Assert.DoesNotContain("<input type=\"text\"", list, StringComparison.Ordinal);

        async Task<string> StoreAsync(string address, string revision, params (string Name, string Value)[] fields)
        {
            using var response = await client.PostFormAsync(
                address.Replace("&handler=Delete", string.Empty, StringComparison.Ordinal), fields.Append((Name: "Revision", Value: revision)).ToDictionary(f => f.Name, f => f.Value), address);
            return response.StatusCode == HttpStatusCode.Redirect ? string.Empty : WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        }

        async Task<string> RevisionAsync() => (await app.DunAsync(admin, d => d.LevelsAsync())).Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
        (string, string)[] fields = [("Place", "2"), ("Name", "Mahnung"), ("DaysAfter", "10"), ("PaymentDays", "5"), ("Fee", "7,50"), ("MailTemplate", "payments.dunning.2"), ("ChargeInterest", "true"), ("LetterText", "Bitte zahlen.")];
        var before = await RevisionAsync();
        Assert.Empty(await StoreAsync("/payments/Dunning/Level?place=2", before, fields));
        var stored = (await app.DunAsync(admin, d => d.LevelsAsync())).Levels[1];
        Assert.Equal(new DunningLevelDto(2, "Mahnung", 10, 7.50m, true, 5, "payments.dunning.2", "Bitte zahlen."), stored);
        Assert.Contains("value=\"7,50\"", await client.AssertPageAsync("/payments/Dunning/Level?place=2"), StringComparison.Ordinal);

        // changed by somebody else meanwhile, and a wrong number: said at the form, nothing stored
        Assert.NotEmpty(await StoreAsync("/payments/Dunning/Level?place=2", before, fields));
        Assert.Contains("0 bis 365", await StoreAsync("/payments/Dunning/Level?place=1", await RevisionAsync(), ("Place", "1"), ("Name", "x"), ("DaysAfter", "1000"), ("PaymentDays", "7")), StringComparison.Ordinal);

        // a new one comes last; only the last one can go
        Assert.Empty(await StoreAsync("/payments/Dunning/Level", await RevisionAsync(), ("Name", "Letzte"), ("DaysAfter", "7"), ("PaymentDays", "7"), ("MailTemplate", "payments.dunning.3")));
        Assert.Equal(4, (await app.DunAsync(admin, d => d.LevelsAsync())).Levels.Count);
        Assert.DoesNotContain("handler=Delete", await client.AssertPageAsync("/payments/Dunning/Level?place=1"), StringComparison.Ordinal);
        Assert.Matches("<form[^>]*action=\"/payments/Dunning/Level\\?place=4\"", await client.AssertPageAsync("/payments/Dunning/Level?place=4"));
        Assert.Empty(await StoreAsync("/payments/Dunning/Level?place=4&handler=Delete", await RevisionAsync(), ("Place", "4")));
        Assert.Equal(3, (await app.DunAsync(admin, d => d.LevelsAsync())).Levels.Count);
        using var gone = await client.GetAsync(new Uri("/payments/Dunning/Level?place=4", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [DatabaseFact]
    public async Task The_api_runs_the_dunning()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (to, item, number) = await DueAsync(admin);
        await app.DispatchAsync();
        using var client = app.ClientAs(admin);
        const string api = PaymentsFactory.PaymentsApi + "dunning/";
        var proposal = await client.GetJsonAsync<DunningProposalDto>(api + "proposal");
        Assert.Equal(item, Assert.Single(Assert.Single(proposal.Contacts).Items).ItemId);
        var run = await client.PostJsonAsync<DunningSelection, DunningRunDto>(api + "runs", new DunningSelection([item], proposal.AsOf));
        var id = Assert.Single(run.Notices).Id;
        Assert.Equal([number], (await client.PostJsonAsync<DunningSelection, DunningRunDto>(api + "runs", new DunningSelection([item], proposal.AsOf))).LeftOut);
        Assert.Equal(id, Assert.Single((await client.GetJsonAsync<Contracts.Lists.PageResult<DunningNoticeDto>>(api + "notices?mail=None")).Items).Id);
        Assert.Equal(to, (await client.GetJsonAsync<DunningNoticeDetailDto>($"{api}notices/{id}")).Email);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(await client.GetByteArrayAsync(new Uri($"{api}notices/{id}/pdf", UriKind.Relative)), 0, 4), StringComparison.Ordinal);
        Assert.Equal(DunningMailState.Waiting, (await client.PostJsonAsync<DunningMailInput, DunningNoticeDetailDto>($"{api}notices/{id}/send", new DunningMailInput())).Mail);
        Assert.Equal(3, (await client.GetJsonAsync<DunningLevelsDto>(api + "levels")).Levels.Count);

        // whoever only reads runs nothing, and there is no letter behind a foreign id
        using var reader = app.ClientAs(TestActors.Person(company, PaymentsModule.Read));
        foreach (var address in new[] { "proposal", "notices", "notices/" + id })
        {
            using var response = await reader.GetAsync(new Uri(api + address, UriKind.Relative));
            await response.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }

        using var missing = await client.GetAsync(new Uri($"{api}notices/{Guid.NewGuid()}/pdf", UriKind.Relative));
        await missing.ProblemAsync(HttpStatusCode.NotFound, "not_found");
    }

    private static string Address() => "kunde-" + Guid.NewGuid().ToString("N")[..10] + "@mahn.example";

    /// <summary>An overdue invoice of a new customer with an address for invoices.</summary>
    private async Task<(string To, Guid Item, string Number)> DueAsync(BizActor admin)
    {
        var to = Address();
        var contact = await app.CustomerAsync(admin, c => c with { Email = "zentrale@mahn.example", InvoiceEmail = to });
        var invoice = await app.OverdueAsync(admin, contact, 30);
        return (to, (await app.ItemOfAsync(admin, invoice.Id)).Item.Id, invoice.Number!);
    }

    private List<MimeMessage> To(string address) => [.. app.Transport.Sent.Where(m => m.To.ToString().Contains(address, StringComparison.Ordinal))];

    private Task<DunningNoticeDetailDto> SendAsync(BizActor actor, Guid notice, string? to = null) => app.DunAsync(actor, d => d.SendAsync(notice, new DunningMailInput(to)));

    private async Task<(DunningMailState State, bool CanSend)> StateAsync(BizActor actor, Guid notice) =>
        (await app.DunAsync(actor, d => d.NoticeAsync(notice)))! is var n ? (n.Mail, n.CanSend) : default;
}
