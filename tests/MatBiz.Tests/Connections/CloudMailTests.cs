using System.Net;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Domain.Mail;
using MatBiz.Host.Accounts;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Accounts;
using MatBiz.Tests.Backup;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Connections;

/// <summary>Mails through MatCloud (C-05) against <see cref="FakeMatCloud"/>: what goes out, what waits, what is never sent twice, and what the pages say.</summary>
[Collection(CloudCollection.Name)]
public sealed class CloudMailTests(CloudFactory app)
{
    private const string Page = "/Settings/Connections/MatCloud";

    [DatabaseFact]
    public async Task A_mail_through_MatCloud_carries_the_company_as_sender_name_and_reply_to()
    {
        await app.ConnectedAsync();
        var company = await CompanyAsync("Klangwerk", "info@klangwerk.test");
        var name = await NameAsync(company.Id);
        var subject = Subject("Rechnung");

        var queued = await QueueAsync(company.Id, new MailRequest(
            "kunde@example.com; zweiter@example.com", "kopie@example.com", subject, "Guten Tag,\n\nanbei die Rechnung für Müller.",
            [new MailAttachment("RE-1.pdf", "application/pdf", [1, 2, 3, 4])]));
        Assert.Equal((MailDeliveryState.Pending, MailWay.MatCloud), (queued.State, queued.Way));
        await SendAsync();

        var mail = Assert.Single(app.Cloud.With(subject));
        Assert.Equal((name, "info@klangwerk.test"), (mail.SenderName, mail.ReplyTo));
        Assert.Equal(["kunde@example.com", "zweiter@example.com"], mail.To);
        Assert.Equal(["kopie@example.com"], mail.Cc);
        Assert.StartsWith("Guten Tag,", mail.Text, StringComparison.Ordinal);
        Assert.Contains("für Müller", mail.Text, StringComparison.Ordinal);
        var attachment = Assert.Single(mail.Attachments);
        Assert.Equal(("RE-1.pdf", "application/pdf"), (attachment.FileName, attachment.ContentType));
        Assert.Equal([1, 2, 3, 4], attachment.Content);

        var row = Assert.Single(await RowsAsync(company.Id));
        Assert.Equal((MailDeliveryState.Sent, MailWay.MatCloud, 1), (row.State, row.Way, row.Attempts));

        // a second pass has nothing to do
        await SendAsync();
        Assert.Single(app.Cloud.With(subject));

        // the page says the way with the address of MatCloud, the API too
        var status = await StatusAsync(company.Id);
        Assert.Equal((true, MailWay.MatCloud, FakeMatCloud.Sender), (status.Available, status.Way, status.FromAddress));
        var page = await app.ClientAs(TestActors.Admin(company.Id)).AssertPageAsync("/Settings/Mail");
        Assert.Contains(Text.In("de", "mail.Way.MatCloud.As", FakeMatCloud.Sender), page, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_daily_limit_defers_the_rest_and_counts_no_failed_attempt()
    {
        await app.ConnectedAsync();
        var first = await CompanyAsync("Erste");
        var second = await CompanyAsync("Zweite");
        app.Cloud.DailyLimit = 2;
        var subject = Subject("Mahnung");
        for (var i = 1; i <= 4; i++)
        {
            await QueueAsync(first.Id, new MailRequest("kunde@example.com", null, $"{subject} {i}", "Text"));
        }

        await QueueAsync(second.Id, new MailRequest("kunde@example.com", null, subject + " andere", "Text"));
        var start = app.Clock.GetUtcNow();
        await SendAsync();

        // two went out, the third heard the limit, the fourth and the other company were not even tried
        Assert.Equal([$"{subject} 1", $"{subject} 2"], app.Cloud.Mails.Select(m => m.Subject));
        Assert.Equal(3, app.Cloud.Count("/api/v1/mail/send"));
        var rows = await RowsAsync(first.Id);
        Assert.Equal([MailDeliveryState.Sent, MailDeliveryState.Sent, MailDeliveryState.Pending, MailDeliveryState.Pending], rows.Select(r => r.State));
        foreach (var row in rows.Skip(2).Concat(await RowsAsync(second.Id)))
        {
            Assert.Equal((0, (DateTime?)null, start.UtcDateTime + TimeSpan.FromHours(1)), (row.Attempts, row.LastAttemptAt, row.NextAttemptAt));
            Assert.False(string.IsNullOrEmpty(row.Error));
        }

        // the first says it in the words of MatCloud, the other company in ours: it never talked to MatCloud
        Assert.Contains(FakeMatCloud.LimitWords, rows[2].Error, StringComparison.Ordinal);
        Assert.Equal(Text.In("de", "mail.Cloud.Limit"), Assert.Single(await RowsAsync(second.Id)).Error);

        // both companies see it: in the status, on the page of mail
        foreach (var company in new[] { first.Id, second.Id })
        {
            var status = await StatusAsync(company);
            Assert.Equal((true, "mail.Cloud.Limit", start + TimeSpan.FromHours(1)), (status.Available, status.MessageKey, status.PausedUntil));
            Assert.Contains("Das Mail-Limit von MatCloud ist erreicht", await app.ClientAs(TestActors.Admin(company)).AssertPageAsync("/Settings/Mail"), StringComparison.Ordinal);
        }

        Assert.Contains("Das Mail-Limit von MatCloud ist erreicht", await app.ClientAs(TestActors.Administrator()).AssertPageAsync("/Settings/Connections"), StringComparison.Ordinal);

        // nobody asks during the hour, also for a mail that comes in now
        app.Clock.Advance(TimeSpan.FromMinutes(50));
        await QueueAsync(second.Id, new MailRequest("kunde@example.com", null, subject + " später", "Text"));
        await SendAsync();
        Assert.Equal(3, app.Cloud.Count("/api/v1/mail/send"));

        // the next day
        app.Cloud.SentToday = 0;
        app.Cloud.DailyLimit = 200;
        app.Clock.Advance(TimeSpan.FromMinutes(11));
        await SendAsync();
        Assert.All((await RowsAsync(first.Id)).Concat(await RowsAsync(second.Id)), r => Assert.Equal((MailDeliveryState.Sent, 1, null), (r.State, r.Attempts, r.Error)));
        Assert.Equal(6, app.Cloud.Mails.Count);
        Assert.Null((await StatusAsync(second.Id)).PausedUntil);
    }

    [DatabaseFact]
    public async Task A_mail_too_large_or_with_too_many_recipients_is_refused_before_MatCloud_is_asked()
    {
        await app.ConnectedAsync();
        var company = await CompanyAsync("Grenzen", language: "en");
        app.Cloud.MaxRecipients = 3;
        app.Cloud.MaxMessageBytes = 2 * 1024 * 1024;
        var subject = Subject("Viele");

        await QueueAsync(company.Id, new MailRequest("a@example.com, b@example.com, c@example.com", "d@example.com", subject, "Text"));
        await QueueAsync(company.Id, new MailRequest("a@example.com", null, subject + " groß", "Text", [new MailAttachment("a.bin", "application/octet-stream", new byte[2 * 1024 * 1024])]));
        await SendAsync();

        var rows = await RowsAsync(company.Id);
        Assert.All(rows, r => Assert.Equal((MailDeliveryState.Failed, (DateTime?)null), (r.State, r.NextAttemptAt)));
        Assert.Equal([Text.In("en", "mail.Error.TooManyRecipients", 3), Text.In("en", "mail.Error.TooLarge", 2)], rows.Select(r => r.Error));
        Assert.Equal(0, app.Cloud.Count("/api/v1/mail/send"));

        // they close the way for nobody
        Assert.Null((await StatusAsync(company.Id)).PausedUntil);
    }

    [DatabaseFact]
    public async Task A_mail_whose_answer_is_missing_is_never_sent_again_by_itself()
    {
        await app.ConnectedAsync();
        var company = await CompanyAsync("Stille");
        var subject = Subject("Rechnung");
        var lost = await QueueAsync(company.Id, new MailRequest("kunde@example.com", null, subject, "Text"));
        await QueueAsync(company.Id, new MailRequest("kunde@example.com", null, subject + " danach", "Text"));
        app.Cloud.LosesMailAnswer = true;
        await SendAsync();

        // MatCloud has it, MatBiz does not know: it says so and keeps the content; the next mail waits ten minutes
        Assert.Single(app.Cloud.With(subject));
        var rows = await RowsAsync(company.Id);
        Assert.Equal((MailDeliveryState.Failed, 1, (DateTime?)null, Text.In("de", "connections.MatCloud.Mail.Unknown")), (rows[0].State, rows[0].Attempts, rows[0].NextAttemptAt, rows[0].Error));
        Assert.Equal((MailDeliveryState.Pending, 0, Text.In("de", "mail.Cloud.Silent")), (rows[1].State, rows[1].Attempts, rows[1].Error));

        // whoever sent it for a purpose hears that it may have arrived (V-10)
        var news = await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<KernelDbContext>().OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company.Id && m.Type == MailEvents.Failed).Select(m => m.Payload).SingleAsync());
        Assert.True(JsonSerializer.Deserialize<MailEvent>(news, BizJson.Options)!.Unclear);

        // days later: still not sent again; the other one went out
        app.Cloud.LosesMailAnswer = false;
        app.Clock.Advance(TimeSpan.FromMinutes(11));
        await SendAsync();
        app.Clock.Advance(TimeSpan.FromDays(2));
        await SendAsync();
        Assert.Single(app.Cloud.With(subject));
        Assert.Single(app.Cloud.With(subject + " danach"));

        // a person looked and sends it once more
        var again = await app.AsAsync(TestActors.Person(company.Id, KernelRights.MailManage), sp => sp.GetRequiredService<IMail>().RetryAsync(lost.Id));
        Assert.Equal((MailDeliveryState.Sent, 2), (again.State, again.Attempts));
        Assert.Equal(2, app.Cloud.With(subject).Count);
    }

    [DatabaseFact]
    public async Task A_mail_that_never_left_is_tried_again()
    {
        await app.ConnectedAsync();
        var company = await CompanyAsync("Leitung");
        var subject = Subject("Rechnung");
        await QueueAsync(company.Id, new MailRequest("kunde@example.com", null, subject, "Text"));
        app.Cloud.Unreachable = true;
        await SendAsync();

        var row = Assert.Single(await RowsAsync(company.Id));
        Assert.Equal((MailDeliveryState.Pending, 1), (row.State, row.Attempts));
        Assert.NotNull(row.NextAttemptAt);
        app.Cloud.Unreachable = false;
        app.Clock.Advance(TimeSpan.FromMinutes(11));
        await SendAsync();
        Assert.Equal(MailDeliveryState.Sent, Assert.Single(await RowsAsync(company.Id)).State);
        Assert.Single(app.Cloud.With(subject));
    }

    [DatabaseFact]
    public async Task A_mail_in_flight_when_the_process_ended_is_not_sent_again()
    {
        await app.ConnectedAsync();
        var company = await CompanyAsync("Absturz");
        var subject = Subject("Rechnung");
        await QueueAsync(company.Id, new MailRequest("kunde@example.com", null, subject, "Text"));

        // as the process left it: the attempt was noted, its outcome never
        var began = app.Clock.GetUtcNow().UtcDateTime;
        await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<KernelDbContext>().Set<MailDelivery>()
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Way, MailWay.MatCloud).SetProperty(d => d.Attempts, 1).SetProperty(d => d.LastAttemptAt, began).SetProperty(d => d.NextAttemptAt, (DateTime?)null)));

        await SendAsync();
        Assert.Equal(MailDeliveryState.Pending, Assert.Single(await RowsAsync(company.Id)).State);
        app.Clock.Advance(MailService.Unsettled + TimeSpan.FromMinutes(1));
        await SendAsync();

        var row = Assert.Single(await RowsAsync(company.Id));
        Assert.Equal((MailDeliveryState.Failed, 1, Text.In("de", "connections.MatCloud.Mail.Unknown")), (row.State, row.Attempts, row.Error));
        Assert.Empty(app.Cloud.With(subject));
    }

    [DatabaseFact]
    public async Task Mails_wait_while_MatCloud_stopped_them_and_the_words_are_quoted()
    {
        await app.ConnectedAsync();
        var company = await CompanyAsync("Gesperrt", language: "en");
        var subject = Subject("Reminder");
        await QueueAsync(company.Id, new MailRequest("kunde@example.com", null, subject, "Text"));
        app.Cloud.MailStopped = true;
        await SendAsync();

        // the words of MatCloud stay German, behind a sentence in the language of the company
        var row = Assert.Single(await RowsAsync(company.Id));
        Assert.Equal((MailDeliveryState.Pending, 0, Text.In("en", "connections.MatCloud.Says.NotAllowed", FakeMatCloud.StoppedWords)), (row.State, row.Attempts, row.Error));
        Assert.Equal("mail.Cloud.Stopped", (await StatusAsync(company.Id)).MessageKey);

        app.Cloud.MailStopped = false;
        app.Clock.Advance(TimeSpan.FromMinutes(61));
        await SendAsync();
        Assert.Single(app.Cloud.With(subject));
    }

    [DatabaseFact]
    public async Task A_device_removed_in_MatCloud_stops_mail_through_it()
    {
        await app.ConnectedAsync();
        var company = await CompanyAsync("Entfernt");
        var admin = app.ClientAs(TestActors.Admin(company.Id));
        await ServerAsync(MailRoute.MatCloud);
        try
        {
            Assert.Equal(MailWay.MatCloud, (await StatusAsync(company.Id)).Way);
            app.Cloud.DeviceRemoved = true;
            await app.CloudAsync(c => c.CheckAsync());

            // no way, with the reason, and no quiet change to another way
            var status = await StatusAsync(company.Id);
            Assert.Equal((false, MailWay.None, "mail.Cloud.Lost"), (status.Available, status.Way, status.MessageKey));
            Assert.Contains("Die Verbindung zu MatCloud ist verloren", await admin.AssertPageAsync("/Settings/Mail"), StringComparison.Ordinal);
            var refused = await Assert.ThrowsAsync<BizException>(() => QueueAsync(company.Id, new MailRequest("kunde@example.com", null, Subject("Nie"), "Text")));
            Assert.Equal(("mail_not_configured", "mail.Cloud.Lost"), (refused.Code, refused.TextKey));
        }
        finally
        {
            await ServerAsync(MailRoute.Auto);
        }

        // with "Automatisch" it is the same: nothing else is set up
        Assert.Equal((MailWay.None, "mail.Cloud.Lost"), ((await StatusAsync(company.Id)).Way, (await StatusAsync(company.Id)).MessageKey));
        Assert.Equal(0, app.Cloud.Count("/api/v1/mail/send"));
    }

    [DatabaseFact]
    public async Task The_route_MatCloud_is_offered_only_while_connected()
    {
        await app.FreshAsync();
        var company = await CompanyAsync("Wege");
        var admin = app.ClientAs(TestActors.Admin(company.Id));
        Assert.DoesNotContain("value=\"MatCloud\"", await admin.AssertPageAsync("/Settings/Mail"), StringComparison.Ordinal);

        // without a connection the page of MatCloud has no switch and nothing about backups
        var page = await admin.AssertPageAsync(Page);
        Assert.DoesNotContain("name=\"UseCloud\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("cloud-backups", page, StringComparison.Ordinal);

        await app.ConnectedAsync();
        Assert.Contains("value=\"MatCloud\"", await admin.AssertPageAsync("/Settings/Mail"), StringComparison.Ordinal);

        // chosen and then disconnected: it stays chosen, says why nothing goes out, and the form does not change it silently
        await ServerAsync(MailRoute.MatCloud);
        try
        {
            await app.CloudAsync(c => c.DisconnectAsync());
            Assert.Equal("mail.Cloud.NotConnected", (await StatusAsync(company.Id)).MessageKey);
            Assert.Contains("value=\"MatCloud\"", await admin.AssertPageAsync("/Settings/Mail"), StringComparison.Ordinal);
        }
        finally
        {
            await ServerAsync(MailRoute.Auto);
        }
    }

    [DatabaseFact]
    public async Task The_switch_on_the_page_of_MatCloud_takes_its_mails_and_says_so()
    {
        var client = await app.ConnectedAsync();
        var company = await CompanyAsync("Schalter");
        app.Cloud.SentToday = 14;
        await app.CloudAsync(c => c.CheckAsync());

        // the numbers were heard at the check; opening the pages asks nobody
        app.Cloud.Requests.Clear();
        var page = await client.AssertPageAsync(Page, "MatCloud");
        Assert.Contains("name=\"UseCloud\"", page, StringComparison.Ordinal);
        Assert.Contains("Heute 14 von 200", page, StringComparison.Ordinal);
        Assert.Contains("Mails gehen über MatCloud · heute 14 von 200", await client.AssertPageAsync("/Settings/Connections"), StringComparison.Ordinal);
        Assert.Empty(app.Cloud.Requests);

        var last = await LastAuditAsync();
        try
        {
            using (var off = await client.PostFormAsync(Page, new Dictionary<string, string>(), Page + "?handler=Mail"))
            {
                Assert.Equal(HttpStatusCode.Redirect, off.StatusCode);
            }

            Assert.Equal((MailWay.None, "mail.Cloud.Off"), ((await StatusAsync(company.Id)).Way, (await StatusAsync(company.Id)).MessageKey));
            var entry = Assert.Single(await AuditAsync(last));
            Assert.Equal("settings.changed", entry.Action);
            Assert.Contains("mail.useCloud", (string)(await app.ScalarAsync($"SELECT a::text FROM kernel.\"AuditLog\" a WHERE \"Id\" = {entry.Id}"))!, StringComparison.Ordinal);
        }
        finally
        {
            using var on = await client.PostFormAsync(Page, new Dictionary<string, string> { ["UseCloud"] = "true" }, Page + "?handler=Mail");
            Assert.Equal(HttpStatusCode.Redirect, on.StatusCode);
        }

        Assert.Equal(MailWay.MatCloud, (await StatusAsync(company.Id)).Way);

        // the own server goes first, and both pages say so
        await ServerAsync(MailRoute.Auto, "smtp.eigen.test", "rechnung@eigen.test");
        try
        {
            var status = await StatusAsync(company.Id);
            Assert.Equal((MailWay.Smtp, true), (status.Way, status.OwnServerFirst));
            Assert.Contains(Text.In("de", "connections.Mail.OwnServer"), await client.AssertPageAsync(Page), StringComparison.Ordinal);
            Assert.Contains("Vorrang vor MatCloud", await app.ClientAs(TestActors.Admin(company.Id)).AssertPageAsync("/Settings/Mail"), StringComparison.Ordinal);
        }
        finally
        {
            await ServerAsync(MailRoute.Auto);
        }
    }

    [DatabaseFact]
    public async Task Only_an_administrator_of_the_installation_switches_the_mails_and_sees_the_backups()
    {
        await app.ConnectedAsync();
        var company = await CompanyAsync("Rechte");
        var manager = TestActors.Person(company.Id, KernelRights.MailManage, KernelRights.MailRead);

        var refused = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(manager, async sp =>
        {
            await sp.GetRequiredService<MailSettingsService>().SaveUseCloudAsync(false);
            return true;
        }));
        Assert.Equal("forbidden", refused.Code);
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(manager, sp => Task.FromResult(sp.GetRequiredService<MailSettingsService>().Cloud())))).Code);
        foreach (var ask in new Func<Kernel.Connections.ICloudAccount, Task>[]
                 {
                     c => c.ListBackupsAsync(), c => c.DeleteBackupAsync("bk_1"), c => c.DownloadBackupAsync("bk_1", Stream.Null),
                     c => c.UploadBackupAsync("x", new MemoryStream([1]), 10, true),
                 })
        {
            Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(manager, async sp =>
            {
                await ask(sp.GetRequiredService<Kernel.Connections.ICloudAccount>());
                return true;
            }))).Code);
        }

        Assert.Equal(0, app.Cloud.Count("/api/v1/backups"));
        Assert.Equal(HttpStatusCode.Forbidden, (await app.ClientAs(manager).VisitAsync(Page)).Status);

        // the mails of the company still go this way: that needs no right on the connection
        var subject = Subject("Rechnung");
        await app.AsAsync(manager, sp => sp.GetRequiredService<IMail>().QueueAsync(new MailRequest("kunde@example.com", null, subject, "Text")));
        await SendAsync();
        Assert.Single(app.Cloud.With(subject));
    }

    [DatabaseFact]
    public async Task Switched_on_again_in_MatCloud_the_mails_go_out_by_themselves()
    {
        await app.ConnectedAsync();
        var company = await CompanyAsync("Ausgeschaltet");
        var subject = Subject("Rechnung");
        await QueueAsync(company.Id, new MailRequest("kunde@example.com", null, subject, "Text"));
        app.Cloud.AppSwitchedOff = true;
        Assert.Equal(CloudState.SwitchedOff, (await app.CloudAsync(c => c.CheckAsync())).State);

        // off for two rounds: the mail waits, and says why
        for (var i = 0; i < 2; i++)
        {
            await SendAsync();
            var waiting = Assert.Single(await RowsAsync(company.Id));
            Assert.Equal((MailDeliveryState.Pending, 0, Text.In("de", "mail.Cloud.SwitchedOff")), (waiting.State, waiting.Attempts, waiting.Error));
            app.Clock.Advance(TimeSpan.FromMinutes(61));
        }

        // switched on over there, and nobody presses "Prüfen"
        app.Cloud.AppSwitchedOff = false;
        await SendAsync();

        Assert.Equal(MailDeliveryState.Sent, Assert.Single(await RowsAsync(company.Id)).State);
        Assert.Single(app.Cloud.With(subject));
        Assert.Equal(CloudState.Connected, (await app.CloudAsync(c => c.StatusAsync())).State);
    }

    [DatabaseFact]
    public async Task A_pause_that_cannot_be_written_changes_nothing_about_the_mail()
    {
        await app.ConnectedAsync();
        var company = await CompanyAsync("Datenbank");
        foreach (var command in new[] { "FROM kernel.\"Setting\"", "UPDATE kernel.\"Setting\"" })
        {
            // a pause that is over by now stands in the database
            app.Cloud.LosesMailAnswer = true;
            await QueueAsync(company.Id, new MailRequest("kunde@example.com", null, Subject("Vorher"), "Text"));
            await SendAsync();
            app.Clock.Advance(TimeSpan.FromMinutes(11));

            // the mail is over there; then the database does not take that the pause ended, or that one began
            foreach (var lost in new[] { false, true })
            {
                var subject = Subject("Rechnung");
                await QueueAsync(company.Id, new MailRequest("kunde@example.com", null, subject, "Text"));
                app.Cloud.LosesMailAnswer = lost;
                app.Cloud.MailTaken = () => app.DatabaseBreak.Next = command;
                var broken = app.DatabaseBreak.Broken;
                await SendAsync();
                Assert.Equal(broken + 1, app.DatabaseBreak.Broken);

                app.Cloud.MailTaken = null;
                app.Cloud.LosesMailAnswer = false;
                app.Clock.Advance(TimeSpan.FromMinutes(11));
                await SendAsync();
                Assert.Single(app.Cloud.With(subject));
                Assert.Equal(lost ? MailDeliveryState.Failed : MailDeliveryState.Sent, Assert.Single(await RowsAsync(company.Id), r => r.Subject == subject).State);
            }
        }
    }

    [DatabaseFact]
    public async Task The_limit_of_thirty_days_is_not_called_a_daily_one()
    {
        await app.ConnectedAsync();
        var first = await CompanyAsync("Monat");
        var second = await CompanyAsync("Andere");
        app.Cloud.MailLimitReached = true;
        app.Cloud.LimitSays = FakeMatCloud.MonthWords;
        foreach (var company in new[] { first.Id, second.Id })
        {
            await QueueAsync(company, new MailRequest("kunde@example.com", null, Subject("Rechnung"), "Text"));
        }

        await SendAsync();

        Assert.Contains(FakeMatCloud.MonthWords, Assert.Single(await RowsAsync(first.Id)).Error, StringComparison.Ordinal);
        Assert.DoesNotContain("Tag", Assert.Single(await RowsAsync(second.Id)).Error, StringComparison.Ordinal);
        Assert.DoesNotContain("Tageslimit", await app.ClientAs(TestActors.Admin(second.Id)).AssertPageAsync("/Settings/Mail"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Nobody_says_a_mail_did_not_go_out_when_that_is_unclear()
    {
        await app.ConnectedAsync();
        var company = await CompanyAsync("Unklar");
        await QueueAsync(company.Id, new MailRequest("kunde@example.com", null, Subject("Rechnung"), "Text"));
        app.Cloud.LosesMailAnswer = true;
        await SendAsync();
        app.Clock.Advance(TimeSpan.FromMinutes(11));

        var admin = app.ClientAs(TestActors.Admin(company.Id), followRedirects: true);
        var id = Assert.Single(await RowsAsync(company.Id)).AppId.ToString();
        var unknown = Text.In("de", "connections.MatCloud.Mail.Unknown");
        using (var retry = await admin.PostFormAsync("/Settings/Mail/Log?id=" + id, new Dictionary<string, string> { ["Id"] = id }, "/Settings/Mail/Log?handler=Retry"))
        {
            var page = await AccountKit.TextOf(retry);
            Assert.Contains(Text.In("de", "mail.Log.RetryFailed", unknown), page, StringComparison.Ordinal);
            Assert.DoesNotContain("nicht hinaus", page, StringComparison.Ordinal);
        }

        app.Clock.Advance(TimeSpan.FromMinutes(11));
        using (var test = await admin.PostFormAsync("/Settings/Mail", new Dictionary<string, string> { ["TestTo"] = "pruefer@example.com" }, "/Settings/Mail?handler=Test"))
        {
            var page = await AccountKit.TextOf(test);
            Assert.Contains(Text.In("de", "mail.Test.Failed", unknown), page, StringComparison.Ordinal);
            Assert.DoesNotContain("nicht hinaus", page, StringComparison.Ordinal);
        }

        // a mail with a link that may have gone out and is sent again after the link has expired
        app.Clock.Advance(TimeSpan.FromMinutes(11));
        var link = Subject("Link");
        await QueueAsync(company.Id, new MailRequest("kunde@example.com", null, link, "Text") { ValidUntil = app.Clock.GetUtcNow().AddMinutes(30) });
        await SendAsync();
        Assert.Single(app.Cloud.With(link));
        app.Clock.Advance(TimeSpan.FromMinutes(31));
        id = Assert.Single(await RowsAsync(company.Id), r => r.Subject == link).AppId.ToString();
        using (var late = await admin.PostFormAsync("/Settings/Mail/Log?id=" + id, new Dictionary<string, string> { ["Id"] = id }, "/Settings/Mail/Log?handler=Retry"))
        {
            var page = await AccountKit.TextOf(late);
            Assert.Contains("Der Link in der Mail ist abgelaufen.", page, StringComparison.Ordinal);
            Assert.DoesNotContain("hinausgehen", page, StringComparison.Ordinal);
        }

        Assert.Single(app.Cloud.With(link));
    }

    [DatabaseFact]
    public async Task While_mails_wait_no_link_for_a_new_password_is_made_and_none_arrives_dead()
    {
        await app.ConnectedAsync();
        await app.EnsureAdministratorAsync();
        await PublicUrlAsync("https://biz.example.test");
        try
        {
            var company = await CompanyAsync("Kennwort");
            var person = await app.CreateAccountAsync(companies: company);
            var invited = "neu-" + Guid.NewGuid().ToString("N")[..8] + "@example.test";
            var account = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IAccounts>().CreateAsync(new AccountInput { Name = "Neu", Email = invited }));
            Task ResetAsync() => app.InScopeAsync(async sp =>
            {
                await sp.GetRequiredService<AccountMailService>().RequestResetAsync(person.Email);
                return true;
            });

            // this mail hears the limit itself and waits an hour, its link lives half of that
            app.Cloud.MailLimitReached = true;
            await ResetAsync();
            await SendAsync();
            Assert.Equal(MailDeliveryState.Pending, Assert.Single(await RowsAsync(company.Id)).State);

            // from now on a request makes neither a link nor a mail; an invitation lives seven days and waits
            await ResetAsync();
            Assert.Single(await RowsAsync(company.Id));
            Assert.Equal(1L, await app.CountAsync($"SELECT count(*) FROM host.\"AccountLink\" WHERE \"AccountId\" = {person.PersonId}"));
            Assert.Null(await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IAccountInvitations>().InviteAsync(account.Id)));

            // the hour is over: the dead link stays here, the invitation goes out, and the reset is there again
            app.Cloud.MailLimitReached = false;
            app.Clock.Advance(TimeSpan.FromMinutes(61));
            await SendAsync();
            var dead = Assert.Single(await RowsAsync(company.Id), r => r.TemplateKey == AccountMailService.ResetTemplate);
            Assert.Equal((MailDeliveryState.Failed, Text.In("de", "mail.Error.Expired")), (dead.State, dead.Error));
            Assert.DoesNotContain(app.Cloud.Mails, m => m.To.Contains(person.Email));
            Assert.Single(app.Cloud.Mails, m => m.To.Contains(invited));
            Assert.Contains("login-forgot", await app.NewClient().TextAsync("/Account/Login"), StringComparison.Ordinal);
            await ResetAsync();
            await SendAsync();
            Assert.Single(app.Cloud.Mails, m => m.To.Contains(person.Email));
        }
        finally
        {
            await PublicUrlAsync(null);
        }
    }

    [DatabaseFact]
    public async Task While_MatCloud_refuses_mails_no_page_tells_whether_an_account_exists()
    {
        await app.ConnectedAsync();
        await app.EnsureAdministratorAsync();
        await PublicUrlAsync("https://biz.example.test");
        try
        {
            var company = await CompanyAsync("Fremde");
            var person = await app.CreateAccountAsync(companies: company);
            app.Cloud.MailLimitReached = true;

            // an unknown address, the time a mail needs, and the pages again; then the same with an address that has an account, whose mail begins the pause
            var unknown = await LookAsync("niemand-" + Guid.NewGuid().ToString("N")[..8] + "@example.test");
            Assert.Empty(await RowsAsync(company.Id));
            var known = await LookAsync(person.Email);
            Assert.NotNull((await StatusAsync(company.Id)).PausedUntil);
            Assert.Equal(unknown, known);
            Assert.Contains("login-forgot", known.Login, StringComparison.Ordinal);
            Assert.Contains("forgot-form", known.Forgot, StringComparison.Ordinal);

            // and once more while the mails wait: the same sentence, and no link that would arrive dead
            Assert.Equal(unknown, await LookAsync(person.Email));
            Assert.Single(await RowsAsync(company.Id));
            Assert.Contains(Text.In("de", "account.Forgot.Sent"), known.Sent, StringComparison.Ordinal);
        }
        finally
        {
            await PublicUrlAsync(null);
        }

        async Task<(string Sent, string Login, string Forgot)> LookAsync(string email)
        {
            var stranger = app.NewClient();
            using var sent = await stranger.PostFormAsync("/Account/Forgot", new Dictionary<string, string> { ["Email"] = email });
            var answer = await AccountKit.TextOf(sent);
            await SendAsync();
            app.Clock.Advance(TimeSpan.FromMinutes(1));
            return (Plain(answer), Plain(await stranger.TextAsync("/Account/Login")), Plain(await stranger.TextAsync("/Account/Forgot")));
        }

        // the token of a form is another one every time
        static string Plain(string html) => System.Text.RegularExpressions.Regex.Replace(html, "CfDJ8[A-Za-z0-9_-]+", string.Empty);
    }

    [DatabaseFact]
    public async Task Signing_in_never_waits_for_MatCloud_and_an_old_no_is_asked_again_beside_it()
    {
        await app.ConnectedAsync();
        await app.EnsureAdministratorAsync();
        await PublicUrlAsync("https://biz.example.test");
        var question = app.Services.GetRequiredService<MailQuestion>();
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var limit = TimeSpan.FromSeconds(60);
        try
        {
            var person = await app.CreateAccountAsync();

            // what is known is good: nobody asks, however old it is
            await app.CloudAsync(c => c.CheckAsync());
            app.Clock.Advance(TimeSpan.FromMinutes(6));
            app.Cloud.Requests.Clear();
            Assert.Contains("login-forgot", await app.NewClient().TextAsync("/Account/Login"), StringComparison.Ordinal);
            await app.LoginAsync(person.Email);
            Assert.Empty(app.Cloud.Requests);

            // what is known is a "no", and MatCloud does not answer: the page and the sign-in are there all the same
            app.Cloud.MailAvailable = false;
            await app.CloudAsync(c => c.CheckAsync());
            app.Cloud.MailAvailable = true;
            app.Cloud.AskingMail = _ => answer.Task;
            app.Clock.Advance(TimeSpan.FromMinutes(6));
            Assert.DoesNotContain("login-forgot", await app.NewClient().TextAsync("/Account/Login").WaitAsync(limit), StringComparison.Ordinal);
            await app.LoginAsync(person.Email).WaitAsync(limit);
            Assert.False(question.Last.IsCompleted);

            // the answer comes, and the next visit knows it; however many looked, it was one question (the other one was the check)
            answer.SetResult();
            await question.Last.WaitAsync(limit);
            Assert.Contains("login-forgot", await app.NewClient().TextAsync("/Account/Login"), StringComparison.Ordinal);
            Assert.Equal(2, app.Cloud.Count("/api/v1/mail"));
        }
        finally
        {
            answer.TrySetResult();
            await PublicUrlAsync(null);
        }
    }

    private static string Subject(string word) => word + " " + Guid.NewGuid().ToString("N")[..8];

    private Task<TestCompany> CompanyAsync(string name, string? email = null, string language = "de") => app.AsAsync(TestActors.System(null), async sp =>
    {
        var companies = sp.GetRequiredService<Kernel.Companies.CompanyService>();
        var company = await companies.CreateAsync(new Contracts.Companies.CompanyInput { Name = $"{name} {Guid.NewGuid().ToString("N")[..8]}", Email = email, Language = language });
        return new TestCompany(await companies.IdOfAsync(company.Id) ?? 0, company.Id, company.Slug);
    });

    private async Task<string> NameAsync(long company) => (string)(await app.ScalarAsync($"SELECT \"Name\" FROM kernel.\"Company\" WHERE \"Id\" = {company}"))!;

    private Task<MailDeliveryDto> QueueAsync(long company, MailRequest request) =>
        app.AsAsync(TestActors.Person(company), sp => sp.GetRequiredService<IMail>().QueueAsync(request));

    private Task<MailStatusDto> StatusAsync(long company) => app.AsAsync(TestActors.Person(company), sp => sp.GetRequiredService<IMail>().StatusAsync());

    private Task<List<MailDelivery>> RowsAsync(long company) =>
        app.AsAsync(TestActors.System(company), sp => sp.GetRequiredService<KernelDbContext>().Set<MailDelivery>().AsNoTracking().OrderBy(d => d.Id).ToListAsync());

    private async Task SendAsync()
    {
        while (await app.Services.GetRequiredService<MailSender>().SendDueAsync() == MailSender.BatchSize)
        {
        }
    }

    private Task PublicUrlAsync(string? url) => app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<SettingsService>().SaveAsync(
        "kernel", SettingScope.Global, new SettingsInput(new Dictionary<string, string?> { [KernelSettings.PublicUrl] = url ?? string.Empty })));

    /// <summary>The route and the own server of the installation (none without a host).</summary>
    private Task ServerAsync(MailRoute route, string? host = null, string? from = null) => app.AsAsync(TestActors.Administrator(), sp =>
        sp.GetRequiredService<MailSettingsService>().SaveServerAsync(new MailServerInput(route, host, null, MailSecurity.Auto, null, null, true, from)));

    private Task<List<AuditLog>> AuditAsync(long after) => app.AsAsync(TestActors.System(null), sp =>
        sp.GetRequiredService<KernelDbContext>().Set<AuditLog>().AsNoTracking().Where(a => a.Id > after && a.Action == "settings.changed").OrderBy(a => a.Id).ToListAsync());

    private async Task<long> LastAuditAsync() => (await AuditAsync(0)).LastOrDefault()?.Id ?? 0;
}
