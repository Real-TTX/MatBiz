using System.Net;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Domain.Mail;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace MatBiz.Tests.Mail;

/// <summary>Queueing, sending, trying again and the log of the mail service (K-20), with the test way of <see cref="MailFactory"/>.</summary>
[Collection(MailCollection.Name)]
public sealed class MailDeliveryTests(MailFactory app)
{
    [DatabaseFact]
    public async Task A_test_mail_is_finished_also_when_the_person_leaves_the_page()
    {
        var company = await app.CompanyAsync("Verlassen");
        using var left = new CancellationTokenSource();
        app.Transport.Preparing = async ct =>
        {
            await left.CancelAsync();
            ct.ThrowIfCancellationRequested();
        };
        try
        {
            Assert.Null(await app.AsAsync(TestActors.Person(company.Id, KernelRights.MailManage), sp => sp.GetRequiredService<IMail>().SendTestAsync("kunde@example.com", left.Token)));
        }
        finally
        {
            app.Transport.Preparing = null;
        }

        Assert.True(left.IsCancellationRequested);
        Assert.Equal(MailDeliveryState.Sent, Assert.Single(await app.DeliveriesAsync(company.Id)).State);
    }

    [DatabaseFact]
    public async Task A_queued_mail_is_sent_and_its_content_is_removed()
    {
        var company = await app.CompanyAsync("Versand");
        var subject = "Rechnung " + MailFactory.Tag();
        var record = new RecordRef("invoicing.invoice", Guid.NewGuid());
        var queued = await app.QueueAsync(TestActors.Person(company.Id), new MailRequest(
            "kunde@example.com; zweiter@example.com",
            "kopie@example.com",
            subject,
            "Guten Tag,\n\nanbei die Rechnung.",
            [new MailAttachment("RE-1.pdf", "application/pdf", [1, 2, 3, 4])],
            TemplateKey: "invoicing.invoice",
            Record: record));

        Assert.Equal(MailDeliveryState.Pending, queued.State);
        Assert.Equal(MailWay.Smtp, queued.Way);
        Assert.Equal(["RE-1.pdf"], queued.AttachmentNames);
        Assert.Equal(1, await app.ContentsAsync(company.Id));
        Assert.Empty(app.Transport.With(subject));

        await app.SendAllDueAsync();

        var message = Assert.Single(app.Transport.With(subject));
        Assert.Equal(["kunde@example.com", "zweiter@example.com"], message.To.Mailboxes.Select(m => m.Address));
        Assert.Equal(["kopie@example.com"], message.Cc.Mailboxes.Select(m => m.Address));
        var attachment = Assert.Single(message.Attachments.OfType<MimePart>());
        Assert.Equal("RE-1.pdf", attachment.FileName);
        Assert.StartsWith("Guten Tag,", message.TextBody, StringComparison.Ordinal);

        var row = Assert.Single(await app.DeliveriesAsync(company.Id));
        Assert.Equal(MailDeliveryState.Sent, row.State);
        Assert.Equal(1, row.Attempts);
        Assert.Equal(app.Clock.GetUtcNow().UtcDateTime, row.SentAt);
        Assert.Null(row.Error);
        Assert.Equal(0, await app.ContentsAsync(company.Id));

        // the event says what went out, never the text
        var sent = Assert.Single(await app.EventsAsync(company.Id, MailEvents.Sent));
        var payload = JsonSerializer.Deserialize<MailEvent>(sent.Payload, BizJson.Options)!;
        Assert.Equal(queued.Id, payload.Delivery);
        Assert.Equal(record, payload.Record);
        Assert.Equal("invoicing.invoice", payload.Template);
        Assert.Contains("kopie@example.com", payload.To);
        Assert.DoesNotContain("anbei", sent.Payload, StringComparison.Ordinal);

        // the log of the record
        var forRecord = await app.AsAsync(TestActors.Person(company.Id, KernelRights.MailRead), sp => sp.GetRequiredService<IMail>().ForRecordAsync(record));
        Assert.Equal(queued.Id, Assert.Single(forRecord).Id);
        Assert.False(forRecord[0].CanRetry);
    }

    [DatabaseFact]
    public async Task A_failed_mail_is_tried_three_times_with_growing_gaps_and_then_stays_failed()
    {
        var company = await app.CompanyAsync("Wiederholung");
        var subject = "Mahnung " + MailFactory.Tag();
        app.Transport.Failing[subject] = true;
        var queued = await app.QueueAsync(TestActors.Person(company.Id), new MailRequest("kunde@example.com", null, subject, "Text"));

        var start = app.Clock.GetUtcNow().UtcDateTime;
        await app.SendAllDueAsync();
        var row = Assert.Single(await app.DeliveriesAsync(company.Id));
        Assert.Equal((1, MailDeliveryState.Pending), (row.Attempts, row.State));
        Assert.Equal(start + TimeSpan.FromMinutes(10), row.NextAttemptAt);
        Assert.Equal(Text.In("de", "mail.Error.Unreachable"), row.Error);

        // not due yet
        app.Clock.Advance(TimeSpan.FromMinutes(9));
        await app.SendAllDueAsync();
        Assert.Equal(1, Assert.Single(await app.DeliveriesAsync(company.Id)).Attempts);

        app.Clock.Advance(TimeSpan.FromMinutes(1));
        await app.SendAllDueAsync();
        row = Assert.Single(await app.DeliveriesAsync(company.Id));
        Assert.Equal((2, MailDeliveryState.Pending), (row.Attempts, row.State));
        var second = app.Clock.GetUtcNow().UtcDateTime;
        Assert.Equal(second + TimeSpan.FromHours(1), row.NextAttemptAt);

        app.Clock.Advance(TimeSpan.FromMinutes(59));
        await app.SendAllDueAsync();
        Assert.Equal(2, Assert.Single(await app.DeliveriesAsync(company.Id)).Attempts);

        app.Clock.Advance(TimeSpan.FromMinutes(1));
        await app.SendAllDueAsync();
        row = Assert.Single(await app.DeliveriesAsync(company.Id));
        Assert.Equal((3, MailDeliveryState.Failed), (row.Attempts, row.State));
        Assert.Null(row.NextAttemptAt);
        Assert.Single(await app.EventsAsync(company.Id, MailEvents.Failed));

        // it stays failed, its content stays for a try by hand
        app.Clock.Advance(TimeSpan.FromDays(1));
        await app.SendAllDueAsync();
        Assert.Equal(3, Assert.Single(await app.DeliveriesAsync(company.Id)).Attempts);
        Assert.Equal(1, await app.ContentsAsync(company.Id));
        Assert.Empty(app.Transport.With(subject));

        // by hand: needs the right, then one attempt
        var log = await app.AsAsync(TestActors.Person(company.Id, KernelRights.MailRead), sp => sp.GetRequiredService<IMail>().GetAsync(queued.Id));
        Assert.True(log!.CanRetry);
        var refused = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(TestActors.Person(company.Id, KernelRights.MailRead), sp => sp.GetRequiredService<IMail>().RetryAsync(queued.Id)));
        Assert.Equal("forbidden", refused.Code);

        app.Transport.Failing.TryRemove(subject, out _);
        var retried = await app.AsAsync(TestActors.Person(company.Id, KernelRights.MailManage), sp => sp.GetRequiredService<IMail>().RetryAsync(queued.Id));
        Assert.Equal((4, MailDeliveryState.Sent), (retried.Attempts, retried.State));
        Assert.Single(app.Transport.With(subject));
        Assert.Equal(0, await app.ContentsAsync(company.Id));
    }

    [DatabaseFact]
    public async Task The_content_of_a_failed_mail_goes_30_days_after_its_last_attempt()
    {
        var company = await app.CompanyAsync("Aufbewahrung");
        var subject = "Alt " + MailFactory.Tag();
        app.Transport.Failing[subject] = true;
        var queued = await app.QueueAsync(TestActors.Person(company.Id), new MailRequest("kunde@example.com", null, subject, "Text"));
        for (var i = 0; i < MailService.MaxAttempts; i++)
        {
            await app.SendAllDueAsync();
            app.Clock.Advance(TimeSpan.FromHours(2));
        }

        Assert.Equal(MailDeliveryState.Failed, Assert.Single(await app.DeliveriesAsync(company.Id)).State);
        app.Clock.Advance(TimeSpan.FromDays(29));
        await app.SendAllDueAsync();
        Assert.Equal(1, await app.ContentsAsync(company.Id));

        app.Clock.Advance(TimeSpan.FromDays(1));
        await app.SendAllDueAsync();
        Assert.Equal(0, await app.ContentsAsync(company.Id));
        var log = await app.AsAsync(TestActors.Person(company.Id, KernelRights.MailRead), sp => sp.GetRequiredService<IMail>().GetAsync(queued.Id));
        Assert.False(log!.CanRetry);
        var gone = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IMail>().RetryAsync(queued.Id)));
        Assert.Equal("invalid", gone.Code);
    }

    [DatabaseFact]
    public async Task The_same_dedup_key_is_sent_once()
    {
        var company = await app.CompanyAsync("Einmal");
        var subject = "Zahlungserinnerung " + MailFactory.Tag();
        var key = "event-" + Guid.NewGuid();
        var request = new MailRequest("kunde@example.com", null, subject, "Text", DedupKey: key);

        var first = await app.QueueAsync(TestActors.Person(company.Id), request);
        var second = await app.QueueAsync(TestActors.Person(company.Id), request with { Body = "anderer Text" });
        await app.SendAllDueAsync();
        var third = await app.QueueAsync(TestActors.Person(company.Id), request);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.Id, third.Id);
        Assert.Equal(MailDeliveryState.Sent, third.State);
        Assert.Single(await app.DeliveriesAsync(company.Id));
        Assert.Single(app.Transport.With(subject));

        // the key holds per company
        var other = await app.CompanyAsync("Andere");
        var elsewhere = await app.QueueAsync(TestActors.Person(other.Id), request);
        Assert.NotEqual(first.Id, elsewhere.Id);
    }

    [DatabaseFact]
    public async Task Without_a_way_a_mail_is_refused_in_words()
    {
        var company = await app.CompanyAsync("Ohne Weg");
        app.Transport.IsAvailable = false;
        try
        {
            var status = await app.AsAsync(TestActors.Person(company.Id), sp => sp.GetRequiredService<IMail>().StatusAsync());
            Assert.Equal(new MailStatusDto(false, MailWay.None, null, false), status);

            var refused = await Assert.ThrowsAsync<BizException>(() =>
                app.QueueAsync(TestActors.Person(company.Id), new MailRequest("kunde@example.com", null, "Betreff", "Text")));
            Assert.Equal("mail_not_configured", refused.Code);
            var words = Text.In("de", refused.TextKey, [.. refused.Args]);
            Assert.NotEqual(refused.TextKey, words);
            Assert.Contains("kein Weg", words, StringComparison.Ordinal);
            Assert.Empty(await app.DeliveriesAsync(company.Id));
        }
        finally
        {
            app.Transport.IsAvailable = true;
        }

        var ready = await app.AsAsync(TestActors.Person(company.Id), sp => sp.GetRequiredService<IMail>().StatusAsync());
        Assert.Equal(new MailStatusDto(true, MailWay.Smtp, TestMailTransport.Address, false), ready);
    }

    [DatabaseFact]
    public async Task Reply_to_and_sender_name_come_from_the_company()
    {
        var company = await app.CompanyAsync("Absender", email: "info@absender.test");
        var name = await app.AsAsync(TestActors.Admin(company.Id), async sp => (await sp.GetRequiredService<MailSettingsService>().GetAsync()).Company!.CompanyName);
        var subject = "Angebot " + MailFactory.Tag();
        await app.QueueAsync(TestActors.Person(company.Id), new MailRequest("kunde@example.com", null, subject, "Text"));
        await app.SendAllDueAsync();

        var message = Assert.Single(app.Transport.With(subject));
        var from = Assert.Single(message.From.Mailboxes);
        Assert.Equal((name, TestMailTransport.Address), (from.Name, from.Address));
        Assert.Equal("info@absender.test", Assert.Single(message.ReplyTo.Mailboxes).Address);
        Assert.Empty(message.Bcc);
        Assert.Equal("Text", message.TextBody?.TrimEnd());

        // the company's own sender name, address for answers, blind copy and signature
        await app.AsAsync(TestActors.Person(company.Id, KernelRights.MailManage), sp => sp.GetRequiredService<MailSettingsService>().SaveCompanyAsync(
            new MailCompanyInput("Buchhaltung Absender", "buchhaltung@absender.test", "archiv@absender.test", "Absender GmbH\nMusterweg 1")));
        var second = "Angebot 2 " + MailFactory.Tag();
        await app.QueueAsync(TestActors.Person(company.Id), new MailRequest("kunde@example.com", null, second, "Text"));
        await app.SendAllDueAsync();

        message = Assert.Single(app.Transport.With(second));
        Assert.Equal("Buchhaltung Absender", Assert.Single(message.From.Mailboxes).Name);
        Assert.Equal("buchhaltung@absender.test", Assert.Single(message.ReplyTo.Mailboxes).Address);
        Assert.Equal("archiv@absender.test", Assert.Single(message.Bcc.Mailboxes).Address);
        Assert.EndsWith("-- \nAbsender GmbH\nMusterweg 1", (message.TextBody ?? string.Empty).TrimEnd().Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);

        // another company keeps its own
        var other = await app.CompanyAsync("Fremd");
        var third = "Angebot 3 " + MailFactory.Tag();
        await app.QueueAsync(TestActors.Person(other.Id), new MailRequest("kunde@example.com", null, third, "Text"));
        await app.SendAllDueAsync();
        message = Assert.Single(app.Transport.With(third));
        Assert.StartsWith("Fremd ", Assert.Single(message.From.Mailboxes).Name, StringComparison.Ordinal);
        Assert.Empty(message.ReplyTo);
        Assert.Empty(message.Bcc);
    }

    [DatabaseFact]
    public async Task Another_company_never_sees_the_log()
    {
        var mine = await app.CompanyAsync("Meine");
        var theirs = await app.CompanyAsync("Fremde");
        var record = new RecordRef("invoicing.invoice", Guid.NewGuid());
        var queued = await app.QueueAsync(TestActors.Person(mine.Id), new MailRequest("kunde@example.com", null, "Geheim " + MailFactory.Tag(), "Text", Record: record));

        var reader = TestActors.Person(theirs.Id, KernelRights.MailRead, KernelRights.MailManage);
        var list = await app.AsAsync(reader, sp => sp.GetRequiredService<IMail>().ListAsync(new MailLogQuery()));
        Assert.Equal(0, list.Total);
        Assert.Null(await app.AsAsync(reader, sp => sp.GetRequiredService<IMail>().GetAsync(queued.Id)));
        Assert.Empty(await app.AsAsync(reader, sp => sp.GetRequiredService<IMail>().ForRecordAsync(record)));
        var retry = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(reader, sp => sp.GetRequiredService<IMail>().RetryAsync(queued.Id)));
        Assert.Equal("not_found", retry.Code);

        // nor through the API or the page
        var client = app.ClientAs(reader);
        var api = await client.GetJsonAsync<JsonElement>("/api/apps/v1/mail/deliveries");
        Assert.Equal(0, api.GetProperty("total").GetInt32());
        using (var page = await client.GetAsync($"/Settings/Mail/Log?id={queued.Id}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        }

        // and the own company sees it
        var own = await app.AsAsync(TestActors.Person(mine.Id, KernelRights.MailRead), sp => sp.GetRequiredService<IMail>().ListAsync(new MailLogQuery()));
        Assert.Equal(queued.Id, Assert.Single(own.Items).Id);
    }

    [DatabaseFact]
    public async Task The_limits_hold_on_every_way_before_anything_is_queued()
    {
        var company = await app.CompanyAsync("Grenzen");
        var actor = TestActors.Person(company.Id);
        async Task<string> Refused(MailRequest request) =>
            (await Assert.ThrowsAsync<BizException>(() => app.QueueAsync(actor, request))).Code;

        var many = string.Join(", ", Enumerable.Range(1, MailLimits.MaxRecipients).Select(i => $"k{i}@example.com"));
        Assert.Equal("mail_too_large", await Refused(new MailRequest(many, "noch-einer@example.com", "Viele", "Text")));
        var attachments = Enumerable.Range(1, MailLimits.MaxAttachments + 1).Select(i => new MailAttachment($"a{i}.txt", "text/plain", [1])).ToList();
        Assert.Equal("mail_too_large", await Refused(new MailRequest("kunde@example.com", null, "Anhaenge", "Text", attachments)));
        var big = new MailAttachment("gross.bin", "application/octet-stream", new byte[MailLimits.MaxBytes]);
        Assert.Equal("mail_too_large", await Refused(new MailRequest("kunde@example.com", null, "Gross", "Text", [big])));
        Assert.Equal("mail_no_recipient", await Refused(new MailRequest(" ; ", null, "Leer", "Text")));
        Assert.Equal("mail_bad_address", await Refused(new MailRequest("kunde@example.com, kein-at", null, "Falsch", "Text")));
        Assert.Empty(await app.DeliveriesAsync(company.Id));

        // exactly at the limits it goes
        var fifty = await app.QueueAsync(actor, new MailRequest(many, null, "Genau " + MailFactory.Tag(), "Text", [.. attachments.Take(MailLimits.MaxAttachments)]));
        Assert.Equal(MailDeliveryState.Pending, fifty.State);
    }

    [DatabaseFact]
    public async Task The_api_says_the_state_lists_the_log_and_sends_again()
    {
        var company = await app.CompanyAsync("Schnittstelle");
        var subject = "API " + MailFactory.Tag();
        app.Transport.Failing[subject] = true;
        var record = new RecordRef("invoicing.invoice", Guid.NewGuid());
        var queued = await app.QueueAsync(TestActors.Person(company.Id), new MailRequest("kunde@example.com", null, subject, "Text", Record: record));
        for (var i = 0; i < MailService.MaxAttempts; i++)
        {
            await app.SendAllDueAsync();
            app.Clock.Advance(TimeSpan.FromHours(2));
        }

        var client = app.ClientAs(TestActors.Person(company.Id, KernelRights.MailRead, KernelRights.MailManage));
        var state = await client.GetJsonAsync<JsonElement>("/api/apps/v1/mail");
        Assert.True(state.GetProperty("available").GetBoolean());
        Assert.Equal("Smtp", state.GetProperty("way").GetString());
        Assert.Equal(TestMailTransport.Address, state.GetProperty("fromAddress").GetString());

        var forRecord = await client.GetJsonAsync<JsonElement>($"/api/apps/v1/mail/deliveries?recordType={record.Type}&recordId={record.Id}");
        var entry = Assert.Single(forRecord.EnumerateArray());
        Assert.Equal("Failed", entry.GetProperty("state").GetString());
        Assert.Equal(Text.In("de", "mail.Error.Unreachable"), entry.GetProperty("error").GetString());

        app.Transport.Failing.TryRemove(subject, out _);
        using (var retried = await client.PostAsync($"/api/apps/v1/mail/deliveries/{queued.Id}/retry", null))
        {
            Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
            var body = JsonSerializer.Deserialize<JsonElement>(await retried.Content.ReadAsStringAsync());
            Assert.Equal("Sent", body.GetProperty("state").GetString());
        }

        using (var again = await client.PostAsync($"/api/apps/v1/mail/deliveries/{queued.Id}/retry", null))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, again.StatusCode);
        }

        // without the right
        var stranger = app.ClientAs(TestActors.Person(company.Id));
        using (var list = await stranger.GetAsync("/api/apps/v1/mail/deliveries"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        }

        using (var retry = await stranger.PostAsync($"/api/apps/v1/mail/deliveries/{queued.Id}/retry", null))
        {
            Assert.Equal(HttpStatusCode.Forbidden, retry.StatusCode);
        }
    }
}
