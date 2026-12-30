using System.Net;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Sales;
using MatBiz.Invoicing;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Sales;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Documents.Dispatch;

/// <summary>Issued documents go out by mail or are noted as sent (V-11). The mails go into memory; each test looks for its own address.</summary>
[Collection(DispatchCollection.Name)]
public sealed class DispatchTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task A_draft_is_not_sent_and_an_issued_document_is_sent_with_its_stored_pdf()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var to = DispatchKit.Address();
        var draft = await app.QuoteDraftAsync(admin, to);
        Assert.Equal("document_not_issued", await CodeAsync(() => app.SendingAsync(admin, d => d.ProposeAsync(draft.Id))));
        Assert.Equal("document_not_issued", await CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(draft.Id, new DispatchInput()))));
        Assert.Equal("document_not_issued", await CodeAsync(() => app.SendingAsync(admin, d => d.MarkSentAsync(draft.Id, DispatchChannel.Post))));

        // "Als versendet markieren" issues it and mails nothing
        var quote = await app.ActAsync(admin, draft, QuoteActions.Send);
        await app.SendMailAsync();
        Assert.Empty(app.MailsTo(to));

        var stored = await app.StoredAsync(admin, quote.Id);
        var proposal = await app.SendingAsync(admin, d => d.ProposeAsync(quote.Id));
        Assert.Equal((to, 1, null, true), (proposal.To, proposal.Attempt, proposal.Last, proposal.CanMail));
        var offered = Assert.Single(proposal.Attachments);
        Assert.Equal(("Angebot-" + quote.Number + ".pdf", stored.Sha256, stored.Content.LongLength), (offered.FileName, offered.Sha256, offered.Length));

        var sent = await app.SendingAsync(admin, d => d.SendAsync(quote.Id, new DispatchInput()));
        Assert.Equal((DispatchState.Waiting, to), (sent.State, sent.To));
        await app.SendMailAsync();
        Assert.Equal([("Angebot-" + quote.Number + ".pdf", stored.Sha256)], DispatchKit.FilesOf(Assert.Single(app.MailsTo(to))));
    }

    [DatabaseFact]
    public async Task An_XRechnung_is_sent_as_xml_with_a_pdf_copy_and_a_zugferd_invoice_as_one_pdf()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var (standard, hybrid) = (DispatchKit.Address(), DispatchKit.Address());
        var xrechnung = await app.InvoiceForMailAsync(admin, standard, d => d with { EInvoiceFormat = EInvoiceFormat.XRechnung, BuyerReference = "04011000-12345-03" });
        var zugferd = await app.InvoiceForMailAsync(admin, hybrid, d => d with { EInvoiceFormat = EInvoiceFormat.Zugferd });
        await app.SendingAsync(admin, d => d.SendAsync(xrechnung.Id, new DispatchInput()));
        await app.SendingAsync(admin, d => d.SendAsync(zugferd.Id, new DispatchInput()));
        await app.SendMailAsync();

        // the XML is the invoice, so it comes first
        var (xml, copy) = (await app.StoredAsync(admin, xrechnung.Id, xml: true), await app.StoredAsync(admin, xrechnung.Id));
        var name = "Rechnung-" + xrechnung.Number;
        Assert.Equal([(name + ".xml", xml.Sha256), (name + ".pdf", copy.Sha256)], DispatchKit.FilesOf(Assert.Single(app.MailsTo(standard))));
        Assert.Equal([("Rechnung-" + zugferd.Number + ".pdf", (await app.StoredAsync(admin, zugferd.Id)).Sha256)], DispatchKit.FilesOf(Assert.Single(app.MailsTo(hybrid))));
    }

    [DatabaseFact]
    public async Task Every_attempt_is_written_down_and_a_failure_names_its_reason()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var to = DispatchKit.Address();
        var invoice = await app.InvoiceForMailAsync(admin, to);
        var tries = 0;
        app.Transport.Answer = m => m.To.ToString().Contains(to, StringComparison.Ordinal) && Interlocked.Increment(ref tries) == 1
            ? new MailTransportException("Diese Adresse gibt es nicht.") { IsFinal = true }
            : null;
        try
        {
            await app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(Cc: "buchhaltung@example.com", Subject: "Ihre Rechnung", Body: "Hallo")));
            await app.SendMailAsync();
            var failed = Assert.Single(await app.DispatchesAsync(admin, invoice.Id));
            Assert.Equal((DispatchState.Failed, "Diese Adresse gibt es nicht.", 1, null), (failed.State, failed.Error, failed.Attempts, failed.Sent));
            Assert.Null((await app.GetAsync(admin, invoice.Id)).LastSentDate);

            // it surely did not arrive: once more
            await app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(Cc: "buchhaltung@example.com", Subject: "Ihre Rechnung", Body: "Hallo")));
            await app.SendMailAsync();
        }
        finally
        {
            app.Transport.Answer = null;
        }

        await app.SendingAsync(admin, d => d.MarkSentAsync(invoice.Id, DispatchChannel.Post, "Einschreiben"));
        var all = await app.DispatchesAsync(admin, invoice.Id);
        Assert.Equal([(DispatchChannel.Post, DispatchState.Sent), (DispatchChannel.Mail, DispatchState.Sent), (DispatchChannel.Mail, DispatchState.Failed)], all.Select(d => (d.Channel, d.State)));
        Assert.Equal("Einschreiben", all[0].Note);
        Assert.Equal((to, "buchhaltung@example.com", "Ihre Rechnung", null, "Diese Adresse gibt es nicht."), (all[1].To, all[1].Cc, all[1].Subject, all[1].Error, all[2].Error));
        var mail = Assert.Single(app.MailsTo(to));
        Assert.Equal(("Ihre Rechnung", "Hallo"), (mail.Subject, mail.TextBody!.Trim()));
        Assert.Contains("buchhaltung@example.com", mail.Cc.ToString(), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Sending_sets_the_sent_dates_but_not_the_hash()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceForMailAsync(admin, DispatchKit.Address());
        Assert.NotNull(invoice.ContentHash);
        await app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput()));

        // it waits: nothing went out yet
        Assert.Null((await app.GetAsync(admin, invoice.Id)).FirstSentDate);
        await app.SendMailAsync();
        var sent = await app.GetAsync(admin, invoice.Id);
        Assert.Equal((app.Day(), app.Day(), invoice.ContentHash), (sent.FirstSentDate, sent.LastSentDate, sent.ContentHash));
        Assert.True(sent.Revision > invoice.Revision);
        Assert.True((await app.DocsAsync(admin, d => d.VerifyAsync(invoice.Id))).IsValid);
        Assert.Equal(app.Day(), (await app.InvoicesAsync(admin, i => i.ListAsync(new Contracts.Lists.ListRequest()))).Items.Single(i => i.Id == invoice.Id).LastSentDate);

        var told = Assert.Single(await app.EventsAsync<DocumentSentEvent>(company, DocumentEvents.Sent));
        Assert.Equal(new DocumentSentEvent(invoice.Id, InvoicingDocuments.Invoice, invoice.Number, DispatchChannel.Mail, false), told);
    }

    [DatabaseFact]
    public async Task The_template_of_the_document_type_fills_its_placeholders_in_the_language_of_the_document()
    {
        var admin = TestActors.Admin(await app.CompanyAsync()); // the person reads German; the customer gets the language of the document
        var name = await app.AsAsync(admin, async sp => (await sp.GetRequiredService<Contracts.Companies.ICompanyReader>().CurrentAsync()).Name);
        await InLanguageAsync(admin, name, "de", "Rechnung ", "Rechnung-", "238,00", "Guten Tag", "Angebot ", "bis zum");
        await InLanguageAsync(admin, name, "en", "Invoice ", "Invoice-", "238.00", "Hello", "Quote ", "valid until");
    }

    private async Task InLanguageAsync(BizActor admin, string name, string language, string subject, string file, string amount, string greeting, string quoteSubject, string valid)
    {
        var format = Rendering.DocFmt.For(language);
        var invoice = await app.InvoiceForMailAsync(admin, DispatchKit.Address(), d => d with { Language = language });
        var mail = await app.SendingAsync(admin, d => d.ProposeAsync(invoice.Id));
        Assert.Equal((language, subject + invoice.Number), (mail.Language, mail.Subject));
        Assert.StartsWith(file, Assert.Single(mail.Attachments).FileName, StringComparison.Ordinal);
        Assert.StartsWith(greeting, mail.Body, StringComparison.Ordinal);
        Assert.All([invoice.Number!, amount, format.Date(app.Day()), format.Date(app.Day().AddDays(14)), name], t => Assert.Contains(t, mail.Body, StringComparison.Ordinal));
        Assert.DoesNotContain("{", mail.Body, StringComparison.Ordinal);

        // whether the files go with it is decided later: the text names no attachment
        Assert.DoesNotMatch("Anhang|attached", mail.Body);

        // a quote without an end leaves the sentence about it out
        var until = await app.QuoteAsync(admin, DispatchKit.Address(), d => d with { Language = language, ValidUntil = app.Day().AddDays(16) });
        var open = await app.QuoteAsync(admin, DispatchKit.Address(), d => d with { Language = language, ValidUntil = null });
        var (with, without) = (await app.SendingAsync(admin, d => d.ProposeAsync(until.Id)), await app.SendingAsync(admin, d => d.ProposeAsync(open.Id)));
        Assert.Equal(quoteSubject + until.Number, with.Subject);
        Assert.Contains(valid + " " + format.Date(app.Day().AddDays(16)), with.Body, StringComparison.Ordinal);
        Assert.Null(open.ValidUntil);
        Assert.DoesNotContain(valid, without.Body, StringComparison.Ordinal);
        Assert.DoesNotContain('\u0001', without.Body);
    }

    [DatabaseFact]
    public async Task The_mail_of_a_cancellation_has_the_name_of_its_paper()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        foreach (var (language, title) in new[] { ("de", "Stornorechnung"), ("en", "Cancellation invoice") })
        {
            var invoice = await app.InvoiceForMailAsync(admin, DispatchKit.Address(), d => d with { Language = language });
            await app.CancelAsync(admin, invoice.Id);
            var note = Assert.Single(await app.CreditNotesAsync(admin, invoice.Id));
            var mail = await app.SendingAsync(admin, d => d.ProposeAsync(note.Id));
            Assert.Equal(title + " " + note.Number, mail.Subject);
            Assert.Contains(title + " " + note.Number, mail.Body, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task The_preview_of_a_template_names_its_own_paper_in_its_language()
    {
        using var client = app.ClientAs(TestActors.Admin(await app.CompanyAsync()));
        foreach (var (language, title) in new[] { ("de", "Gutschrift"), ("en", "Credit note") })
        {
            var page = WebUtility.HtmlDecode(await client.AssertPageAsync($"/Settings/Mail/Templates/Edit?key={InvoicingDocuments.CreditNote}&language={language}"));
            Assert.Contains(title + " RE-2026-0431", page, StringComparison.Ordinal);
            Assert.DoesNotContain("Rechnung RE-2026-0431", page, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task Two_people_who_send_at_once_send_one_mail()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var to = DispatchKit.Address();
        var invoice = await app.InvoiceForMailAsync(admin, to);
        var codes = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(Attempt: 1))))));
        Assert.Equal((1, 5), (codes.Count(c => c is null), codes.Count(c => c == "mail_waiting")));
        await app.SendMailAsync();
        Assert.Single(app.MailsTo(to));

        // the form that was open all the time, and a program that does not look
        Assert.Equal("mail_changed", await CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(Attempt: 1)))));
        Assert.Equal("mail_sent", await CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput()))));

        // "Erneut senden" by somebody who saw the first one; MatBiz by itself never
        Assert.Equal("mail_sent", await CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(Attempt: 3), automatic: true))));
        await app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(Attempt: 3)));
        await app.SendMailAsync();
        Assert.Equal(2, app.MailsTo(to).Count);

        // a second click on "Vermerken" is the same note
        var notes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => app.SendingAsync(admin, d => d.MarkSentAsync(invoice.Id, DispatchChannel.Handover))));
        Assert.Single(notes.Select(n => n.Id).Distinct());
    }

    [DatabaseFact]
    public async Task A_mail_that_may_have_arrived_is_not_sent_again_by_itself_and_the_page_says_so()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var to = DispatchKit.Address();
        var invoice = await app.InvoiceForMailAsync(admin, to);
        app.Transport.Answer = m => m.To.ToString().Contains(to, StringComparison.Ordinal) ? new MailTransportException("Keine Antwort.") { IsFinal = true, MayHaveArrived = true } : null;
        try
        {
            await app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(), automatic: true));
            await app.SendMailAsync();
        }
        finally
        {
            app.Transport.Answer = null;
        }

        var row = Assert.Single(await app.DispatchesAsync(admin, invoice.Id));
        Assert.Equal((DispatchState.Unclear, true), (row.State, row.IsAutomatic));
        Assert.Equal("mail_unclear", await CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput()))));
        Assert.Equal("mail_unclear", await CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(Attempt: 3), automatic: true))));
        app.Clock.Advance(TimeSpan.FromHours(1));
        await app.SendMailAsync();
        Assert.Empty(app.MailsTo(to));

        using var client = app.ClientAs(admin);
        Assert.Contains("data-dispatch-unclear", await client.AssertPageAsync("/doc/Dispatch?id=" + invoice.Id), StringComparison.Ordinal);
        Assert.Contains("data-send-last=\"Unclear\"", await client.AssertPageAsync("/doc/Send?id=" + invoice.Id), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_customer_gets_the_whole_paper_whatever_the_sender_may_see()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 2m, 100m));
        var delivery = await app.ShipAsync(admin, order);
        var packer = TestActors.Person(company, SalesModule.DeliveriesRead, SalesModule.DeliveriesWrite); // no order, no price
        var to = DispatchKit.Address();
        var sent = await app.SendingAsync(packer, d => d.SendAsync(delivery.Id, new DispatchInput(To: to)));
        await app.SendMailAsync();
        var mail = Assert.Single(app.MailsTo(to));
        Assert.Equal("Lieferschein " + delivery.Number, mail.Subject);
        Assert.Equal([("Lieferschein-" + delivery.Number + ".pdf", (await app.StoredAsync(TestActors.System(company), delivery.Id)).Sha256)], DispatchKit.FilesOf(mail));
        Assert.DoesNotContain("\u20ac", mail.TextBody, StringComparison.Ordinal);
        Assert.Equal(DispatchChannel.Mail, sent.Channel);

        // the right to read is not enough to send
        var reader = TestActors.Person(company, SalesModule.DeliveriesRead);
        Assert.Equal("forbidden", await CodeAsync(() => app.SendingAsync(reader, d => d.SendAsync(delivery.Id, new DispatchInput(To: to)))));
        Assert.Equal("forbidden", await CodeAsync(() => app.SendingAsync(reader, d => d.ProposeAsync(delivery.Id))));
        Assert.Single(await app.DispatchesAsync(reader, delivery.Id));
        Assert.Equal("forbidden", await CodeAsync(() => app.DispatchesAsync(TestActors.Person(company, InvoicingModule.Read), delivery.Id)));
    }

    [DatabaseFact]
    public async Task Without_an_address_a_way_or_anything_to_send_nothing_is_queued()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var invoice = await app.InvoiceForMailAsync(admin, null);
        Assert.Null((await app.SendingAsync(admin, d => d.ProposeAsync(invoice.Id))).To);
        Assert.Equal("required", await CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput()))));
        Assert.Equal("mail_bad_address", await CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(To: "kein-at")))));
        Assert.Equal("mail_bad_address", await CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(To: "a@example.com", Cc: "b@example.com, kein-at")))));
        Assert.Equal("nothing_to_send", await CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(To: "a@example.com", AttachFiles: false)))));
        app.Transport.IsAvailable = false;
        try
        {
            Assert.Equal("mail_not_configured", await CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(To: "a@example.com")))));
            using var client = app.ClientAs(admin);
            var page = await client.AssertPageAsync("/doc/Send?id=" + invoice.Id);
            Assert.Contains("href=\"/Settings/Mail\"", page, StringComparison.Ordinal);
            Assert.Contains("kind=pdf", page, StringComparison.Ordinal);
            Assert.DoesNotContain("id=\"doc-send\"", page, StringComparison.Ordinal);
        }
        finally
        {
            app.Transport.IsAvailable = true;
        }

        Assert.Empty(await app.DispatchesAsync(admin, invoice.Id));

        // a cancelled invoice is not sent any more
        await app.CancelAsync(admin, invoice.Id);
        Assert.Equal("document_cancelled", await CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(To: "a@example.com")))));
    }

    [DatabaseFact]
    public async Task A_person_sends_from_the_document_and_the_list_says_so()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var to = DispatchKit.Address();
        var invoice = await app.InvoiceForMailAsync(admin, to);
        using var client = app.ClientAs(admin);
        var details = "/invoicing/Invoices/Details?id=" + invoice.Id;
        var view = await client.AssertPageAsync(details);
        Assert.Contains("href=\"/doc/Send?id=" + invoice.Id, view, StringComparison.Ordinal);
        Assert.Contains("href=\"/doc/Dispatch?id=" + invoice.Id, view, StringComparison.Ordinal);
        Assert.DoesNotContain("data-doc-dispatch", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Versendet", await client.AssertPageAsync("/invoicing/Invoices"), StringComparison.Ordinal);

        var url = "/doc/Send?id=" + invoice.Id;
        var form = await client.AssertPageAsync(url);
        Assert.Contains("value=\"" + to + "\"", form, StringComparison.Ordinal);
        var fields = new Dictionary<string, string> { ["Id"] = invoice.Id.ToString(), ["Attempt"] = "1", ["To"] = "kein-at", ["Subject"] = "Ihre Rechnung", ["Body"] = "Hallo", ["AttachFiles"] = "true" };
        using (var wrong = await client.PostFormAsync(url, fields))
        {
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.Contains("kein-at", await wrong.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        fields["To"] = to;
        foreach (var _ in Enumerable.Range(0, 2))
        {
            // a double click: the second one lands on the same page and sends nothing; the waiting page has no form, so its value comes from another one
            using var done = await client.PostFormAsync("/doc/Sent?id=" + invoice.Id, fields, url);
            Assert.Equal((HttpStatusCode.Redirect, "/doc/Dispatch?id=" + invoice.Id), (done.StatusCode, done.Headers.Location?.OriginalString));
        }

        Assert.Contains("data-dispatch=\"Waiting\"", await client.AssertPageAsync("/doc/Dispatch?id=" + invoice.Id), StringComparison.Ordinal);
        await app.SendMailAsync();
        Assert.Equal("Ihre Rechnung", Assert.Single(app.MailsTo(to)).Subject);
        Assert.Contains("per Mail an " + to, WebUtility.HtmlDecode(await client.AssertPageAsync(details)), StringComparison.Ordinal);
        Assert.Contains("Versendet", await client.AssertPageAsync("/invoicing/Invoices"), StringComparison.Ordinal);

        // noted by hand
        using (var marked = await client.PostFormAsync("/doc/Sent?id=" + invoice.Id, new Dictionary<string, string> { ["Id"] = invoice.Id.ToString(), ["Channel"] = "Post", ["Note"] = "Einschreiben" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, marked.StatusCode);
        }

        Assert.Equal((DispatchChannel.Post, "Einschreiben"), (await app.DispatchesAsync(admin, invoice.Id)).Select(d => (d.Channel, d.Note)).First());

        // who may only read sees what happened, and no way to send
        using var reader = app.ClientAs(TestActors.Person(company, InvoicingModule.Read));
        var tab = await reader.AssertPageAsync("/doc/Dispatch?id=" + invoice.Id);
        Assert.Contains("data-dispatch=\"Sent\"", tab, StringComparison.Ordinal);
        Assert.DoesNotContain("/doc/Send?", tab, StringComparison.Ordinal);
        foreach (var page in new[] { "Send", "Sent", "Share" })
        {
            using var refused = await reader.GetAsync(new Uri("/doc/" + page + "?id=" + invoice.Id, UriKind.Relative));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task A_client_sends_and_shares_an_invoice() => await ClientAsync("invoicing/invoices/", InvoicingModule.Read, InvoicingModule.Write);

    [DatabaseFact]
    public async Task A_client_sends_and_shares_a_quote() => await ClientAsync("sales/quotes/", SalesModule.QuotesRead, SalesModule.QuotesWrite);

    [DatabaseFact]
    public async Task A_client_sends_and_shares_a_delivery_note() => await ClientAsync("sales/deliveries/", SalesModule.DeliveriesRead, SalesModule.DeliveriesWrite);

    private async Task ClientAsync(string address, string read, string write)
    {
        await app.SetPublicUrlAsync();
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var to = DispatchKit.Address();
        var id = address switch
        {
            "invoicing/invoices/" => (await app.InvoiceForMailAsync(admin, to)).Id,
            "sales/quotes/" => (await app.QuoteAsync(admin, to)).Id,
            _ => (await app.ShipAsync(admin, await app.OrderAsync(admin, null, Line("Lautsprecher", 2m, 100m)))).Id,
        };
        var root = "/api/apps/v1/" + address + id;
        using var client = app.ClientAs(TestActors.Person(company, read, write));
        var mail = await client.GetJsonAsync<DispatchProposalDto>(root + "/mail");
        Assert.Equal((id, 1, true), (mail.DocumentId, mail.Attempt, mail.CanLink));
        var sent = await client.PostJsonAsync<DispatchInput, DispatchDto>(root + "/send", new DispatchInput(To: to, Attempt: mail.Attempt));
        Assert.Equal((DispatchState.Waiting, to), (sent.State, sent.To));
        using (var twice = await client.PostJsonAsync(root + "/send", new DispatchInput(To: to, Attempt: mail.Attempt)))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, twice.StatusCode);
            Assert.Contains("mail_waiting", await twice.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Equal(DispatchChannel.Client, (await client.PostJsonAsync<MarkSentInput, DispatchDto>(root + "/sent", new MarkSentInput(DispatchChannel.Client))).Channel);
        Assert.Equal(2, (await client.GetJsonAsync<List<DispatchDto>>(root + "/dispatches")).Count);
        using (var created = await client.PostJsonAsync(root + "/shares", new ShareInput(Days: 5)))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        var share = Assert.Single(await client.GetJsonAsync<List<ShareDto>>(root + "/shares"));
        Assert.StartsWith(DispatchKit.PublicUrl + "/s/", share.Url, StringComparison.Ordinal);

        // the right to read: what happened, no link, nothing to do
        using var reader = app.ClientAs(TestActors.Person(company, read));
        Assert.Equal(2, (await reader.GetJsonAsync<List<DispatchDto>>(root + "/dispatches")).Count);
        Assert.Null(Assert.Single(await reader.GetJsonAsync<List<ShareDto>>(root + "/shares")).Url);
        using var noMail = await reader.GetAsync(new Uri(root + "/mail", UriKind.Relative));
        using var noSend = await reader.PostJsonAsync(root + "/send", new DispatchInput(To: to));
        using var noNote = await reader.PostJsonAsync(root + "/sent", new MarkSentInput(DispatchChannel.Post));
        using var noShare = await reader.PostJsonAsync(root + "/shares", new ShareInput());
        using var noEnd = await reader.DeleteAsync(new Uri(root + "/shares/" + share.Id, UriKind.Relative));
        Assert.All([noMail, noSend, noNote, noShare, noEnd], r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));

        using var ended = await client.DeleteAsync(new Uri(root + "/shares/" + share.Id, UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, ended.StatusCode);
        Assert.Equal((ShareState.Revoked, null), (await client.GetJsonAsync<List<ShareDto>>(root + "/shares")).Select(s => (s.State, s.Url)).Single());

        // a document of another type is not found under this address
        var other = address.StartsWith("invoicing", StringComparison.Ordinal) ? "sales/quotes/" : "invoicing/invoices/";
        using var all = app.ClientAs(admin);
        using var strange = await all.GetAsync(new Uri("/api/apps/v1/" + other + id + "/dispatches", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, strange.StatusCode);
    }

    [DatabaseFact]
    public async Task Every_type_that_can_be_sent_has_its_template()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        await app.AsAsync(admin, async sp =>
        {
            var types = sp.GetRequiredService<IDocumentTypes>().All.Select(t => t.Definition.MailTemplate).OfType<string>().ToHashSet();
            Assert.Superset(new HashSet<string> { SalesDocuments.Quote, SalesDocuments.Order, SalesDocuments.Delivery, InvoicingDocuments.Invoice, InvoicingDocuments.CreditNote }, types);
            var templates = sp.GetRequiredService<IMailTemplates>();
            foreach (var type in types)
            {
                var (german, english) = (await templates.RenderAsync(type, "de", new Dictionary<string, string>()), await templates.RenderAsync(type, "en", new Dictionary<string, string>()));
                Assert.Contains("{Number}", german.Subject, StringComparison.Ordinal);
                Assert.Contains("{Company}", english.Body, StringComparison.Ordinal);
                Assert.NotEqual(german.Body, english.Body);
            }
        });
    }
}
