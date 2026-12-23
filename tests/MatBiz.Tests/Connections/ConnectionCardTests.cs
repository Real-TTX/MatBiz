using System.Globalization;
using System.Net;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Backup;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Devices;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Mail;
using MatBiz.Host.Backup;
using MatBiz.Host.Connections.Cards;
using MatBiz.Host.Data;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Devices;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Backup;
using MatBiz.Tests.Client;
using MatBiz.Tests.Mail;
using MatBiz.Tests.Support;
using MatPlatform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatBiz.Tests.Connections;

/// <summary>
/// The cards of what the core connects itself (C-10): MatIdentity, mail, NAS and the devices on <c>/Settings/Connections</c>, with <see cref="CardFactory"/>.
/// No test needs what another one left.
/// </summary>
public sealed class ConnectionCardTests(CardFactory app) : IClassFixture<CardFactory>
{
    private const string Overview = "/Settings/Connections";
    private const string Devices = "/Settings/Connections/Devices";

    private static readonly Dictionary<string, string> Nothing = [];

    [DatabaseFact]
    public async Task Each_card_says_its_state_with_and_without_its_service()
    {
        // without: an installation of its own, where nobody set anything up
        await using (var plain = new BizFactory())
        {
            var html = await plain.ClientAs(TestActors.Administrator()).AssertPageAsync(Overview, "Verbindungen");

            Assert.Contains("0 von 5 verbunden", html, StringComparison.Ordinal);
            Assert.DoesNotContain("Alle prüfen", html, StringComparison.Ordinal);
            Assert.DoesNotContain("handler=CheckOne", html, StringComparison.Ordinal);
            Says(html, "identity", "NotConnected", "Nicht verbunden", "Eine Anmeldung für alle Apps, Rechte je Person.", "href=\"/Settings/Connections#connections-more\"");
            Says(html, "mail", "NotSetUp", "Nicht eingerichtet", "Verbinde einen Mailserver, damit MatBiz Mails senden kann.", "href=\"/Settings/Mail\">Verbinden<");
            Says(html, "nas", "NotConnected", "Nicht verbunden", "Sicherung auf ein Laufwerk im eigenen Netz.", "href=\"/Settings/Backup/Targets/Edit\">Verbinden<");
            Says(html, "devices", "NotConnected", "Nicht verbunden", "Neues Gerät: Wähle im Client „Server verbinden“ und bestätige hier im Browser.", $"href=\"{Devices}\">Alle Geräte<");
            Assert.DoesNotContain("data-strip", html, StringComparison.Ordinal);
        }

        // with
        var client = await FreshAsync();
        var checks = app.Nas.Checks;
        await MailServerAsync("mail.example.com", 587);
        var plan = await app.PlanAsync(await app.NasTargetAsync(Tag("Schrank")));
        var person = await app.CreateAccountAsync();
        await app.DeviceTokenAsync(person, "ANNA-PC");
        await LinkAsync(person);

        var page = await client.AssertPageAsync(Overview, "Verbindungen");

        Assert.Contains("4 von 5 verbunden", page, StringComparison.Ordinal);
        Says(page, "identity", "Connected", "Verbunden", "Anmeldung über identity.test", "Endet die Sitzung in MatIdentity, endet sie auch hier", "Über die Umgebung eingestellt",
            "href=\"http://identity.test/\" target=\"_blank\"", ">Prüfen<");
        Assert.Matches("[0-9]+ Person(en)?<", Card(page, "identity"));
        Assert.DoesNotContain(">Trennen<", Card(page, "identity"), StringComparison.Ordinal);
        Says(page, "mail", "Connected", "Verbunden", "Mails gehen über einen eigenen Mailserver", "Absender rechnung@example.com", ">Prüfen<");
        Says(page, "nas", "Connected", "Verbunden", "Sicherung täglich um 02:30 Uhr auf \\\\nas\\backup", ">Prüfen<", ">Trennen<");
        Says(page, "devices", "Connected", "verbunden", "MatBiz · ANNA-PC", person.Email, ">Trennen<");

        // opening the page asked nobody
        Assert.Empty(app.Identity.Requests);
        Assert.Equal(checks, app.Nas.Checks);
        Assert.Equal("nas", (await app.AdminAsync(sp => sp.GetRequiredService<IBackupTargets>().FindAsync(plan.TargetId)))?.Host);
    }

    [DatabaseFact]
    public async Task Checking_identity_reads_the_discovery_document_and_says_a_failure_in_words()
    {
        var client = await FreshAsync();

        await CheckAsync(client, "identity");

        // the discovery document and nothing else, without a key or a cookie
        Assert.Equal(["GET http://identity.test/.well-known/openid-configuration"], app.Identity.Requests);
        var page = await client.AssertPageAsync(Overview);
        Assert.Contains("MatIdentity ist geprüft.", page, StringComparison.Ordinal);
        Says(page, "identity", "Connected", "Verbunden", "Geprüft ");

        var failures = new (string Text, Func<HttpResponseMessage> Answer)[]
        {
            ("MatIdentity ist nicht erreichbar. Prüfe die Adresse und das Netz.", () => throw new HttpRequestException(HttpRequestError.ConnectionError, FakeIdentity.RawMessage)),
            ("MatIdentity ist nicht erreichbar. Prüfe die Adresse und das Netz.", () => throw new TaskCanceledException(FakeIdentity.RawMessage)),
            ("MatIdentity hat kein gültiges Zertifikat. Erneuere es dort.", () => throw new HttpRequestException(HttpRequestError.SecureConnectionError, FakeIdentity.RawMessage)),
            ("MatIdentity hat gerade ein Problem. Prüfe es später noch einmal.", () => FakeIdentity.Json(FakeIdentity.RawMessage, HttpStatusCode.BadGateway)),
            ("Unter der Adresse antwortet kein MatIdentity. Prüfe die Adresse.", () => FakeIdentity.Json(FakeIdentity.RawMessage, HttpStatusCode.NotFound)),
            ("Unter der Adresse antwortet kein MatIdentity. Prüfe die Adresse.", () => FakeIdentity.Json($"<html>{FakeIdentity.RawMessage}</html>")),
            ("Unter der Adresse antwortet kein MatIdentity. Prüfe die Adresse.", () => FakeIdentity.Json($$"""{"message":"{{FakeIdentity.RawMessage}}"}""")),
            ("Unter der Adresse antwortet kein MatIdentity. Prüfe die Adresse.", () => FakeIdentity.Json(new string('x', (1024 * 1024) + 1))),
            ("Unter der Adresse antwortet kein MatIdentity. Prüfe die Adresse.", () => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("http://elsewhere.test/") } }),
        };
        foreach (var (text, answer) in failures)
        {
            app.Identity.Requests.Clear();
            app.Identity.Answer = answer;
            await CheckAsync(client, "identity");

            // one request: a redirect is not followed
            Assert.Single(app.Identity.Requests);
            page = await client.AssertPageAsync(Overview);
            Says(page, "identity", "Problem", "Prüfung fehlgeschlagen", text);
            Assert.DoesNotContain(FakeIdentity.RawMessage, page, StringComparison.Ordinal);
        }

        // it answers again: the sentence is gone
        app.Identity.Answer = FakeIdentity.Discovery;
        await CheckAsync(client, "identity");
        Says(await client.AssertPageAsync(Overview), "identity", "Connected", "Verbunden");
        Assert.DoesNotContain(app.Log.Lines, l => l.Contains(FakeIdentity.RawMessage, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("https://id.example.com", null, "https://id.example.com/.well-known/openid-configuration")]
    [InlineData("https://id.example.com/", "http://matidentity:8080", "http://matidentity:8080/.well-known/openid-configuration")]
    [InlineData("https://admin:geheim@id.example.com", null, null)]
    [InlineData("nonsense", null, null)]
    public async Task The_check_of_identity_goes_to_the_address_of_the_server_and_never_with_a_name_in_it(string authority, string? inside, string? asked)
    {
        var settings = MatPlatformSettings.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [MatPlatformSettings.AuthorityVariable] = authority,
            [MatPlatformSettings.InternalUrlVariable] = inside,
            [MatPlatformSettings.ClientSecretVariable] = "test-secret",
        }).Build(), "matbiz");
        var identity = new FakeIdentity();

        var problem = await new IdentityProbe(new OneClient(identity), settings, NullLogger<IdentityProbe>.Instance).CheckAsync(CancellationToken.None);

        Assert.Equal(asked is null ? "connections.Identity.Check.NoIdentity" : null, problem);
        Assert.Equal(asked is null ? [] : ["GET " + asked], identity.Requests);
    }

    [DatabaseFact]
    public async Task Checking_mail_signs_in_without_sending()
    {
        await using var sink = new SmtpSink();
        await sink.StartAsync();
        var client = await FreshAsync();
        await MailServerAsync("127.0.0.1", sink.Port);

        await CheckAsync(client, "mail");

        Assert.Equal(SmtpSink.User, Assert.Single(sink.SignedIn));
        Assert.Empty(sink.Received);
        var page = await client.AssertPageAsync(Overview);
        Assert.Contains("Mail ist geprüft.", page, StringComparison.Ordinal);
        Says(page, "mail", "Connected", "Verbunden", "Geprüft ");

        // a wrong password in words
        await MailServerAsync("127.0.0.1", sink.Port, "falsch-4711");
        await CheckAsync(client, "mail");
        page = await client.AssertPageAsync(Overview);
        Says(page, "mail", "Problem", "Prüfung fehlgeschlagen", Text.In("de", "mail.Error.AuthFailed"));
        Assert.Single(sink.SignedIn);

        // another server: the check before says nothing about it
        await MailServerAsync("mail.example.com", 587);
        page = await client.AssertPageAsync(Overview);
        Says(page, "mail", "Connected", "Verbunden");
        Assert.DoesNotContain("Geprüft ", Card(page, "mail"), StringComparison.Ordinal);

        // nobody there any more
        await sink.DisposeAsync();
        await MailServerAsync("127.0.0.1", sink.Port);
        await CheckAsync(client, "mail");
        page = await client.AssertPageAsync(Overview);
        Says(page, "mail", "Problem", "Prüfung fehlgeschlagen", Text.In("de", "mail.Error.Unreachable"));

        // neither the user nor a password: on the page, in the log, in the settings of the check
        Assert.All(new[] { SmtpSink.Secret, "falsch-4711" }, secret =>
        {
            Assert.DoesNotContain(secret, page, StringComparison.Ordinal);
            Assert.DoesNotContain(app.Log.Lines, l => l.Contains(secret, StringComparison.Ordinal));
        });
        var last = await app.AdminAsync(sp => sp.GetRequiredService<ConnectionChecks>().LastAsync("mail"));
        Assert.Equal($"127.0.0.1:{sink.Port}", last?.Note);
    }

    [DatabaseFact]
    public async Task The_nas_card_shows_seven_days_and_only_smb_targets()
    {
        var client = await FreshAsync();
        var folder = BackupKit.NewFolder();
        var local = await app.PlanAsync(await app.LocalTargetAsync(folder, Tag("Ordner")), new BackupPlanInput { Name = Tag("Ordner") });
        await app.BackupRunAsync(local, 0, BackupRunStatus.Failed);

        // a folder of the server is no connection
        var page = await client.AssertPageAsync(Overview);
        Says(page, "nas", "NotConnected", "Nicht verbunden", ">Verbinden<");
        Assert.DoesNotContain("data-strip", Card(page, "nas"), StringComparison.Ordinal);

        // without a plan: what to do
        var target = await app.NasTargetAsync(Tag("Schrank"), "matbiz");
        Says(await client.AssertPageAsync(Overview), "nas", "Connected", "Verbunden", "\\\\nas\\matbiz", "Richte einen Plan ein, damit MatBiz auf das NAS sichert.");

        // the last day is today; the newest run of a day counts, eight days ago is not shown
        var plan = await app.PlanAsync(target, new BackupPlanInput { Name = Tag("Nachts") });
        await app.BackupRunAsync(plan, 7, BackupRunStatus.Failed);
        await app.BackupRunAsync(plan, 5, BackupRunStatus.Ok, 1024);
        await app.BackupRunAsync(plan, 4, BackupRunStatus.Failed, hour: 1);
        await app.BackupRunAsync(plan, 4, BackupRunStatus.Ok, 2048, hour: 5);
        await app.BackupRunAsync(plan, 1, BackupRunStatus.Failed);
        await app.BackupRunAsync(plan, 0, BackupRunStatus.Ok, 3 * 1024 * 1024);
        page = await client.AssertPageAsync(Overview);
        var card = Card(page, "nas");
        Assert.Equal(["None", "Ok", "Ok", "None", "None", "Failed", "Ok"], card.Split("data-day=\"").Skip(1).Select(d => d[..d.IndexOf('"', StringComparison.Ordinal)]));
        var german = CultureInfo.GetCultureInfo("de").DateTimeFormat;
        Assert.Equal(
            Enumerable.Range(-6, 7).Select(n => german.GetAbbreviatedDayName(app.Clock.GetUtcNow().AddDays(n).DayOfWeek)),
            card.Split("<span class=\"mat-hint\" aria-hidden=\"true\">").Skip(1).Select(d => d[..d.IndexOf('<', StringComparison.Ordinal)]));
        Assert.Contains(": gesichert<", card, StringComparison.Ordinal);
        Assert.Contains(": fehlgeschlagen<", card, StringComparison.Ordinal);
        Assert.Contains("Sicherung täglich um 02:30 Uhr auf \\\\nas\\matbiz", card, StringComparison.Ordinal);
        Assert.Matches(@"Letzte Sicherung .+ · 3([.,]0)?\sMB", card);
        Assert.DoesNotContain("aufbewahrt", card, StringComparison.Ordinal);
        Assert.Contains($"href=\"/Settings/Backup/Targets/Edit?id={target.Id}\"", card, StringComparison.Ordinal);

        // "Prüfen" counts what lies there, and it is remembered
        app.Nas.Files = [.. Enumerable.Range(1, 30).Select(n => new BackupFileDto("b" + n, new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc), 200L * 1024 * 1024, true))];
        await CheckAsync(client, "nas");
        page = await client.AssertPageAsync(Overview);
        Says(page, "nas", "Connected", "Verbunden", "Geprüft ");
        Assert.Matches(@"30 Sicherungen aufbewahrt · 5[.,]9\sGB", Card(page, "nas"));

        // it does not answer: in words of MatBiz, and what was counted stays
        app.Nas.Answers = false;
        await CheckAsync(client, "nas");
        page = await client.AssertPageAsync(Overview);
        Says(page, "nas", "Problem", "Prüfung fehlgeschlagen", "Das NAS antwortet nicht richtig. Öffne das Ziel und prüfe es dort.", "30 Sicherungen aufbewahrt",
            $"href=\"/Settings/Backup/Targets/Edit?id={target.Id}\">Öffnen<");
        Assert.DoesNotContain(FakeIdentity.RawMessage, page, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeNas.Password, page, StringComparison.Ordinal);
        Assert.DoesNotContain("sicherung@", page, StringComparison.Ordinal);
        Assert.DoesNotContain(app.Log.Lines, l => l.Contains(FakeNas.Password, StringComparison.Ordinal) || l.Contains(FakeIdentity.RawMessage, StringComparison.Ordinal));

        // a second target: the check before did not ask it
        app.Nas.Answers = true;
        await app.NasTargetAsync(Tag("Zweites"), "zweites");
        page = await client.AssertPageAsync(Overview);
        Says(page, "nas", "Connected", "Verbunden", "href=\"/Settings/Backup/Targets\"");
        Assert.DoesNotContain("aufbewahrt", Card(page, "nas"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_administrator_disconnects_a_device_of_another_person_and_its_key_stops_working()
    {
        var client = await FreshAsync();
        var owner = await app.CreateAccountAsync();
        var other = await app.CreateAccountAsync();
        var name = Tag("IDA-PC");
        var token = await app.DeviceTokenAsync(owner, name);
        var kept = await app.DeviceTokenAsync(owner, Tag("IDA-MAC"));
        var device = (await MineAsync(owner)).Single(d => d.DeviceName == name);
        var fromCard = $"{Devices}?handler=Disconnect&id={device.Id}&card=true";

        // the button asks first
        var card = Card(await client.AssertPageAsync(Overview), "devices");
        Assert.Contains($"action=\"{fromCard}\"", card, StringComparison.Ordinal);
        Assert.Contains($"data-confirm=\"{name} trennen? Das Gerät muss sich danach neu anmelden.\"", card, StringComparison.Ordinal);

        // a person who is no administrator, with a valid form of a page of their own: 403, and the device goes on
        foreach (var account in new[] { other, owner })
        {
            var person = app.ClientAs(TestActors.Member(account.PersonId));
            foreach (var address in new[] { fromCard, Overview + "?handler=CheckOne&id=mail" })
            {
                using var refused = await person.PostFormAsync("/Account/Devices/Link", Nothing, address);
                Assert.True(refused.StatusCode == HttpStatusCode.Forbidden, $"POST {address}: {(int)refused.StatusCode}");
            }

            using var closed = await person.GetAsync(new Uri(Devices, UriKind.Relative));
            Assert.Equal(HttpStatusCode.Forbidden, closed.StatusCode);
        }

        await app.Bearer(token).JsonAsync(ClientKit.Api + "me");

        using (var ended = await client.PostFormAsync(Overview, Nothing, fromCard))
        {
            Assert.Equal((HttpStatusCode.Redirect, Overview), (ended.StatusCode, ended.Headers.Location?.ToString()));
        }

        using var after = await app.Bearer(token).GetAsync(new Uri(ClientKit.Api + "me", UriKind.Relative));
        await after.ProblemAsync(HttpStatusCode.Unauthorized, ApiCodes.Unauthorized);
        await app.Bearer(kept).JsonAsync(ClientKit.Api + "me");
        Assert.Contains($"{name} ist getrennt.", await client.AssertPageAsync(Overview), StringComparison.Ordinal);
        Assert.Equal(1, await app.InScopeAsync(sp => sp.GetRequiredService<KernelDbContext>().Set<AuditLog>().AsNoTracking()
            .CountAsync(a => a.Action == "connections.device.revoked" && a.RecordId == device.Id)));

        // a second click (another window) ends nothing and is no error; from the list one stays on the list
        using var again = await client.PostFormAsync(Overview, Nothing, $"{Devices}?handler=Disconnect&id={device.Id}");
        Assert.Equal((HttpStatusCode.Redirect, Devices), (again.StatusCode, again.Headers.Location?.ToString()));
    }

    [DatabaseFact]
    public async Task The_page_of_the_devices_lists_every_one_and_the_card_the_three_used_last()
    {
        var client = await FreshAsync();
        var anna = await app.CreateAccountAsync(Tag("anna") + "@example.com");
        var ben = await app.CreateAccountAsync(Tag("ben") + "@example.com");
        var tag = Tag("PC");
        foreach (var (account, n) in new[] { (anna, 1), (ben, 2), (anna, 3), (ben, 4) })
        {
            // used one after the other, a minute apart; the last one never
            var token = await app.DeviceTokenAsync(account, $"{tag}-{n}");
            app.Clock.Advance(TimeSpan.FromMinutes(10));
            if (n < 4)
            {
                await app.Bearer(token).JsonAsync(ClientKit.Api + "me");
            }
        }

        var page = await client.AssertPageAsync(Overview);
        var card = Card(page, "devices");
        var total = await app.AdminAsync(async sp => (await sp.GetRequiredService<IDevices>().ListAllAsync()).Count);
        Assert.Contains($">{total.ToString(CultureInfo.InvariantCulture)} verbunden<", card, StringComparison.Ordinal);
        Assert.Equal(3, card.Split("class=\"mat-item ").Length - 1);
        Assert.DoesNotContain($"{tag}-1", card, StringComparison.Ordinal);
        Assert.Contains($"MatBiz · {tag}-2", card, StringComparison.Ordinal);
        Assert.Contains("Windows · zuletzt ", card, StringComparison.Ordinal);
        Assert.Contains("Windows · noch nie benutzt", card, StringComparison.Ordinal);
        Assert.Contains(ben.Email, card, StringComparison.Ordinal);

        // the list: everybody's, found by the device and by the person, sorted
        var list = await client.AssertPageAsync(Devices + "?q=" + tag, "Geräte");
        Assert.All(Enumerable.Range(1, 4), n => Assert.Contains($"{tag}-{n}<", list, StringComparison.Ordinal));
        Assert.Contains("data-confirm=", list, StringComparison.Ordinal);
        var annas = await client.AssertPageAsync(Devices + "?q=" + Uri.EscapeDataString(anna.Email));
        Assert.Contains($"{tag}-1<", annas, StringComparison.Ordinal);
        Assert.DoesNotContain($"{tag}-2<", annas, StringComparison.Ordinal);
        var names = await ListAsync(new ListRequest { Search = tag, Sort = "name", Descending = false });
        Assert.Equal([1, 2, 3, 4], names.Items.Select(d => d.DeviceName[^1] - '0'));
        var used = await ListAsync(new ListRequest { Search = tag, PageSize = 2, Page = 2 });
        Assert.Equal((4, 2), (used.Matching, used.Items.Count));
        Assert.Contains("Neues Gerät: Wähle im Client", Card(page, "devices"), StringComparison.Ordinal);
        Assert.Contains(Text.In("de", "lists.Empty.Title"), await client.AssertPageAsync(Devices + "?q=gibt-es-nicht"), StringComparison.Ordinal);

        // the service stops a person whoever calls it
        var refused = await Assert.ThrowsAsync<Contracts.BizException>(() =>
            app.AsAsync(TestActors.Member(anna.PersonId), sp => sp.GetRequiredService<IDevices>().ListAsync(new ListRequest())));
        Assert.Equal("forbidden", refused.Code);
    }

    [DatabaseFact]
    public async Task Check_all_asks_every_card_once_and_the_counter_counts_them()
    {
        await using var sink = new SmtpSink();
        await sink.StartAsync();
        var client = await FreshAsync();
        await MailServerAsync("127.0.0.1", sink.Port);
        await app.NasTargetAsync(Tag("Schrank"));
        await app.DeviceTokenAsync(await app.CreateAccountAsync());
        var checks = app.Nas.Checks;

        using (var all = await client.PostFormAsync(Overview, Nothing, Overview + "?handler=Check"))
        {
            Assert.Equal((HttpStatusCode.Redirect, Overview), (all.StatusCode, all.Headers.Location?.ToString()));
        }

        Assert.Single(app.Identity.Requests);
        Assert.Single(sink.SignedIn);
        Assert.Equal(checks + 1, app.Nas.Checks);
        var page = await client.AssertPageAsync(Overview);
        Assert.Contains("4 von 5 verbunden", page, StringComparison.Ordinal);
        Assert.Contains("Alle Verbindungen sind geprüft.", page, StringComparison.Ordinal);
        Assert.All(new[] { "identity", "mail", "nas" }, id => Assert.Contains("Geprüft ", Card(page, id), StringComparison.Ordinal));

        // one of them fails: it does not count, the others do
        app.Identity.Answer = () => FakeIdentity.Json(FakeIdentity.RawMessage, HttpStatusCode.InternalServerError);
        using (var all = await client.PostFormAsync(Overview, Nothing, Overview + "?handler=Check"))
        {
            Assert.Equal(HttpStatusCode.Redirect, all.StatusCode);
        }

        app.Identity.Answer = FakeIdentity.Discovery;
        page = await client.AssertPageAsync(Overview);
        Assert.Contains("3 von 5 verbunden", page, StringComparison.Ordinal);
        Assert.Contains("Problem bei MatIdentity.", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Alle Verbindungen sind geprüft.", page, StringComparison.Ordinal);

        // an address without a card
        using var unknown = await client.PostFormAsync(Overview, Nothing, Overview + "?handler=CheckOne&id=nobody");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [DatabaseFact]
    public async Task A_mail_that_failed_within_a_day_stands_on_the_card_of_its_company_only()
    {
        await FreshAsync();
        await MailServerAsync("mail.example.com", 587);
        var company = await app.CreateCompanyAsync(Tag("Fehlschlag GmbH"));
        var other = await app.CreateCompanyAsync(Tag("Andere GmbH"));
        await app.AsAsync(TestActors.System(company.Id), async sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>();
            db.Set<MailDelivery>().Add(new MailDelivery
            {
                To = "kunde@example.com",
                Subject = "Rechnung",
                State = MailDeliveryState.Failed,
                Error = "550 " + FakeIdentity.RawMessage,
                LastAttemptAt = app.Clock.GetUtcNow().UtcDateTime,
            });
            await db.SaveChangesAsync();
        });

        // when, not why: the words are in the log of the mails
        var card = Card(await app.ClientAs(TestActors.Admin(company.Id)).AssertPageAsync(Overview), "mail");
        Assert.Contains("Letzte Mail fehlgeschlagen ", card, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeIdentity.RawMessage, card, StringComparison.Ordinal);
        Assert.DoesNotContain("fehlgeschlagen", Card(await app.ClientAs(TestActors.Admin(other.Id)).AssertPageAsync(Overview), "mail"), StringComparison.Ordinal);

        app.Clock.Advance(TimeSpan.FromHours(25));
        Assert.DoesNotContain("Letzte Mail", Card(await app.ClientAs(TestActors.Admin(company.Id)).AssertPageAsync(Overview), "mail"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_cards_use_the_fixed_words_and_speak_english_too()
    {
        var client = await FreshAsync();
        await MailServerAsync("mail.example.com", 587);
        await app.PlanAsync(await app.NasTargetAsync(Tag("Schrank")), new BackupPlanInput { Name = Tag("Nachts") });
        await app.DeviceTokenAsync(await app.CreateAccountAsync());

        var page = await client.AssertPageAsync(Overview);
        var cards = string.Join('\n', Cards.Select(id => Card(page, id)));
        Assert.All(new[] { ">MatIdentity<", ">Mail<", ">NAS<", ">Geräte<", ">Prüfen<", ">Trennen<" }, word => Assert.Contains(word, cards, StringComparison.Ordinal));
        Assert.All(new[] { "Entfernen", "Netzwerkfreigabe", "Abmelden", "ThixCloud" }, word => Assert.DoesNotContain(word, cards, StringComparison.OrdinalIgnoreCase));

        var english = app.ClientAs(TestActors.Administrator() with { Language = "en" });
        english.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        page = await english.AssertPageAsync(Overview);
        cards = string.Join('\n', Cards.Select(id => Card(page, id)));
        Assert.All(new[] { ">Devices<", ">Check<", ">Disconnect<", "Set by the environment", "Backup daily at 02:30" }, word => Assert.Contains(word, cards, StringComparison.Ordinal));
        Assert.All(new[] { "verbunden", "Prüfen", "Sicherung", "ä", "ü" }, word => Assert.DoesNotContain(word, cards, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] Cards = ["identity", "mail", "nas", "devices"];

    /// <summary>Nothing checked, no backups, the other sides as in the beginning, and a little later: a new device is the one used last.</summary>
    private async Task<HttpClient> FreshAsync()
    {
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        app.Identity.Answer = FakeIdentity.Discovery;
        app.Identity.Requests.Clear();
        (app.Nas.Answers, app.Nas.Files) = (true, []);
        await RemoveBackupsAsync();
        await app.AsAsync(TestActors.Administrator(), async sp =>
        {
            foreach (var id in new[] { IdentityCard.ConnectionId, MailCard.ConnectionId, NasCard.ConnectionId })
            {
                await sp.GetRequiredService<ConnectionChecks>().ClearAsync(id);
            }
        });
        return app.ClientAs(TestActors.Administrator());
    }

    private static string Tag(string name) => name + "-" + Guid.NewGuid().ToString("N")[..6];

    /// <summary>The markup of one card.</summary>
    private static string Card(string html, string id)
    {
        var card = html[html.IndexOf($"data-connection=\"{id}\"", StringComparison.Ordinal)..];
        return card[..card.IndexOf("</section>", StringComparison.Ordinal)];
    }

    private static void Says(string html, string id, string state, params string[] parts)
    {
        var card = Card(html, id);
        Assert.StartsWith($"data-connection=\"{id}\" data-state=\"{state}\"", card, StringComparison.Ordinal);
        Assert.All(parts, part => Assert.Contains(part, card, StringComparison.Ordinal));
    }

    /// <summary>"Prüfen" on a card.</summary>
    private static async Task CheckAsync(HttpClient client, string id)
    {
        using var response = await client.PostFormAsync(Overview, Nothing, $"{Overview}?handler=CheckOne&id={id}");
        Assert.Equal((HttpStatusCode.Redirect, Overview), (response.StatusCode, response.Headers.Location?.ToString()));
    }

    private Task MailServerAsync(string host, int port, string password = SmtpSink.Secret) => app.AdminAsync(sp => sp.GetRequiredService<MailSettingsService>().SaveServerAsync(
        new MailServerInput(MailRoute.Smtp, host, port, MailSecurity.None, SmtpSink.User, password, false, "rechnung@example.com")));

    /// <summary>What signing in through MatIdentity once leaves at the account.</summary>
    private Task LinkAsync(TestAccount account) => app.InScopeAsync(sp => sp.GetRequiredService<HostDbContext>().Account
        .Where(a => a.Id == account.PersonId).ExecuteUpdateAsync(s => s.SetProperty(a => a.IdentitySubject, "sub-" + Guid.NewGuid().ToString("N"))));

    /// <summary>No plan and no target.</summary>
    private Task RemoveBackupsAsync() => app.AdminAsync(async sp =>
    {
        var plans = sp.GetRequiredService<IBackupPlans>();
        var targets = sp.GetRequiredService<IBackupTargets>();
        foreach (var plan in await plans.ListAsync())
        {
            await plans.DeleteAsync(plan.Id);
        }

        foreach (var target in await targets.ListAsync())
        {
            await targets.DeleteAsync(target.Id);
        }

        return true;
    });

    private Task<IReadOnlyList<DeviceDto>> MineAsync(TestAccount account) =>
        app.AsAsync(TestActors.Member(account.PersonId), sp => sp.GetRequiredService<IDevices>().ListMineAsync());

    private Task<PageResult<DeviceDto>> ListAsync(ListRequest request) => app.AdminAsync(sp => sp.GetRequiredService<IDevices>().ListAsync(request));

    private sealed class OneClient(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
