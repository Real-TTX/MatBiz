using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Mail;

/// <summary>The test classes of the pages: an app of their own, because they enter a server for the whole installation.</summary>
[CollectionDefinition(Name)]
public sealed class MailPagesCollection : ICollectionFixture<MailFactory>
{
    public const string Name = "mail-pages";
}

/// <summary>The pages <c>/Settings/Mail</c>, <c>/Settings/Mail/Templates</c> (with <c>Edit</c>) and <c>/Settings/Mail/Log</c>.</summary>
[Collection(MailPagesCollection.Name)]
public sealed class MailPageTests(MailFactory app)
{
    [Fact]
    public void The_api_maps_every_endpoint_of_the_package()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddScoped<IMail>(_ => throw new InvalidOperationException());
        using var web = builder.Build();
        MailApi.Map(web.MapGroup("/api/apps/v1"));

        var routes = ((IEndpointRouteBuilder)web).DataSources
            .SelectMany(d => d.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Select(m => $"{m} {e.RoutePattern.RawText}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(["GET /api/apps/v1/mail", "GET /api/apps/v1/mail/deliveries", "POST /api/apps/v1/mail/deliveries/{id:guid}/retry"], routes);
    }

    [Fact]
    public void Keys_built_at_run_time_exist()
    {
        TextCatalog.AddSource(typeof(Web.Hosting.MatBizWeb).Assembly);
        var keys = Enum.GetNames<MailDeliveryState>().Select(s => "mail.State." + s)
            .Concat(Enum.GetNames<MailWay>().Select(w => "mail.WayName." + w))
            .Concat(Enum.GetNames<MailRoute>().Select(r => "mail.Route." + r))
            .Concat(Enum.GetNames<MailSecurity>().Select(s => "mail.Security." + s))
            .Concat(BizLanguages.Codes.Select(l => "mail.Language." + l));
        foreach (var key in keys)
        {
            foreach (var language in BizLanguages.Codes)
            {
                Assert.False(string.IsNullOrEmpty(TextCatalog.Find(key, language)), $"{key} ({language})");
            }
        }
    }

    [DatabaseFact]
    public async Task The_pages_answer_by_right()
    {
        var company = await app.CompanyAsync("Rechte");
        var nobody = app.ClientAs(TestActors.Person(company.Id));
        foreach (var url in new[] { "/Settings/Mail", "/Settings/Mail/Templates", $"/Settings/Mail/Templates/Edit?key={MailService.TestTemplate}&language=de", "/Settings/Mail/Log" })
        {
            using var response = await nobody.GetAsync(url);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{url}: {(int)response.StatusCode}");
        }

        // the right of the one page is not the right of the other
        var manager = app.ClientAs(TestActors.Person(company.Id, KernelRights.MailManage));
        var page = await manager.AssertPageAsync("/Settings/Mail", "E-Mail");
        Assert.Contains("Absender dieser Firma", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Server der Installation", page, StringComparison.Ordinal);
        await manager.AssertPageAsync("/Settings/Mail/Templates", "Vorlagen");
        using (var log = await manager.GetAsync("/Settings/Mail/Log"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, log.StatusCode);
        }

        var reader = app.ClientAs(TestActors.Person(company.Id, KernelRights.MailRead));
        await reader.AssertPageAsync("/Settings/Mail/Log", "Mail-Protokoll");
        using (var mail = await reader.GetAsync("/Settings/Mail"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, mail.StatusCode);
        }

        // "/Settings" lists what the person may open
        var settings = await manager.AssertPageAsync("/Settings");
        Assert.Contains("/Settings/Mail\"", settings, StringComparison.Ordinal);
        Assert.DoesNotContain("/Settings/Mail/Log", settings, StringComparison.Ordinal);

        // an unknown template or language is not there
        using var unknown = await manager.GetAsync("/Settings/Mail/Templates/Edit?key=nope.nope&language=de");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        using var french = await manager.GetAsync($"/Settings/Mail/Templates/Edit?key={MailService.TestTemplate}&language=fr");
        Assert.Equal(HttpStatusCode.NotFound, french.StatusCode);
    }

    [DatabaseFact]
    public async Task A_server_is_entered_a_test_mail_sent_and_its_entry_opened_in_the_log()
    {
        var company = await app.CompanyAsync("Seite", email: "info@seite.test");
        await ClearServerAsync(company.Id);
        var admin = app.ClientAs(TestActors.Admin(company.Id));
        app.Transport.IsAvailable = false;
        try
        {
            var before = await admin.AssertPageAsync("/Settings/Mail", "E-Mail");
            Assert.Contains(Text.In("de", "mail.Way.None"), before, StringComparison.Ordinal);
            Assert.Contains("Server der Installation", before, StringComparison.Ordinal);

            // a wrong address says so at its field
            using (var wrong = await admin.PostFormAsync("/Settings/Mail", Server("127.0.0.1", ClosedPort(), "kein-at"), "/Settings/Mail?handler=Server"))
            {
                Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
                Assert.Contains(Text.In("de", SettingRules.NotEmail), WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()), StringComparison.Ordinal);
            }

            using (var saved = await admin.PostFormAsync("/Settings/Mail", Server("127.0.0.1", ClosedPort(), "rechnung@seite.test"), "/Settings/Mail?handler=Server"))
            {
                Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            }

            var after = await admin.AssertPageAsync("/Settings/Mail");
            Assert.Contains(Text.In("de", "mail.Way.Smtp", "rechnung@seite.test"), after, StringComparison.Ordinal);
            Assert.Contains("value=\"127.0.0.1\"", after, StringComparison.Ordinal);

            // the test mail fails in words: the server is not there
            using (var test = await admin.PostFormAsync("/Settings/Mail", new Dictionary<string, string> { ["TestTo"] = "pruefer@example.com" }, "/Settings/Mail?handler=Test"))
            {
                Assert.Equal(HttpStatusCode.OK, test.StatusCode);
                var html = WebUtility.HtmlDecode(await test.Content.ReadAsStringAsync());
                Assert.Contains("mail-test-error", html, StringComparison.Ordinal);
                Assert.Contains(Text.In("de", "mail.Error.Unreachable"), html, StringComparison.Ordinal);
            }
        }
        finally
        {
            app.Transport.IsAvailable = true;
        }

        // the log has it, opened it shows the reason and "send again"
        var row = Assert.Single(await app.DeliveriesAsync(company.Id));
        Assert.Equal((MailDeliveryState.Failed, MailService.TestTemplate), (row.State, row.TemplateKey));
        var list = await admin.AssertPageAsync("/Settings/Mail/Log", "Mail-Protokoll");
        Assert.Contains("pruefer@example.com", list, StringComparison.Ordinal);
        Assert.Contains("Fehlgeschlagen", list, StringComparison.Ordinal);
        var entry = await admin.AssertPageAsync($"/Settings/Mail/Log?id={row.AppId}");
        Assert.Contains(Text.In("de", "mail.Error.Unreachable"), entry, StringComparison.Ordinal);
        Assert.Contains("mail-retry", entry, StringComparison.Ordinal);

        // sent again: the way in memory is back and takes it
        using (var retry = await admin.PostFormAsync($"/Settings/Mail/Log?id={row.AppId}", new Dictionary<string, string> { ["Id"] = row.AppId.ToString() }, "/Settings/Mail/Log?handler=Retry"))
        {
            Assert.Equal(HttpStatusCode.Redirect, retry.StatusCode);
        }

        Assert.Equal(MailDeliveryState.Sent, Assert.Single(await app.DeliveriesAsync(company.Id)).State);
        var sent = await admin.AssertPageAsync($"/Settings/Mail/Log?id={row.AppId}");
        Assert.Contains("Gesendet", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("mail-retry", sent, StringComparison.Ordinal);

        // and a test mail that works goes straight out
        using (var test = await admin.PostFormAsync("/Settings/Mail", new Dictionary<string, string> { ["TestTo"] = "pruefer@example.com" }, "/Settings/Mail?handler=Test"))
        {
            Assert.Equal(HttpStatusCode.Redirect, test.StatusCode);
        }

        var message = app.Transport.Sent.Last();
        Assert.Equal("pruefer@example.com", Assert.Single(message.To.Mailboxes).Address);
        Assert.StartsWith("Testmail von Seite ", message.Subject, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_password_of_the_server_is_kept_encrypted_and_shown_nowhere()
    {
        const string password = "Sehr-Geheim-4711";
        var company = await app.CompanyAsync("Kennwort");
        var admin = app.ClientAs(TestActors.Admin(company.Id));
        var fields = Server("smtp.kennwort.test", 587, "rechnung@kennwort.test");
        fields["UserName"] = "rechnung";
        fields["Password"] = password;
        using (var saved = await admin.PostFormAsync("/Settings/Mail", fields, "/Settings/Mail?handler=Server"))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var row = await app.AsAsync(TestActors.System(null), sp =>
            sp.GetRequiredService<KernelDbContext>().Set<Setting>().AsNoTracking().SingleAsync(s => s.CompanyId == null && s.Key == MailSettings.Password));
        Assert.True(row.IsSecret);
        Assert.DoesNotContain(password, row.Value!, StringComparison.Ordinal);
        Assert.Equal(password, await app.AsAsync(TestActors.Admin(company.Id), sp => Task.FromResult(sp.GetRequiredService<IKernelSettings>().Get(MailSettings.Password))));

        var page = await admin.AssertPageAsync("/Settings/Mail");
        Assert.DoesNotContain(password, page, StringComparison.Ordinal);
        Assert.Contains(Text.In("de", "mail.Password.Set"), page, StringComparison.Ordinal);

        // the audit log names the keys, never the values
        var audit = await app.AsAsync(TestActors.System(null), async sp => JsonSerializer.Serialize(
            await sp.GetRequiredService<KernelDbContext>().Set<AuditLog>().AsNoTracking().Select(a => new { a.Action, a.Summary, a.Changes }).ToListAsync()));
        Assert.Contains(MailSettings.Password, audit, StringComparison.Ordinal);
        Assert.DoesNotContain(password, audit, StringComparison.Ordinal);
        var auditPage = await admin.AssertPageAsync("/Settings/Audit");
        Assert.DoesNotContain(password, auditPage, StringComparison.Ordinal);

        // nor the general settings nor their API
        var general = await admin.AssertPageAsync("/Settings/General?level=global");
        Assert.DoesNotContain(password, general, StringComparison.Ordinal);
        Assert.DoesNotContain("s_mail.", general, StringComparison.Ordinal);

        // an empty password keeps it, "remove" removes it
        fields["Password"] = string.Empty;
        using (var kept = await admin.PostFormAsync("/Settings/Mail", fields, "/Settings/Mail?handler=Server"))
        {
            Assert.Equal(HttpStatusCode.Redirect, kept.StatusCode);
        }

        Assert.Equal(password, await app.AsAsync(TestActors.Admin(company.Id), sp => Task.FromResult(sp.GetRequiredService<IKernelSettings>().Get(MailSettings.Password))));
        fields["ClearPassword"] = "true";
        using (var removed = await admin.PostFormAsync("/Settings/Mail", fields, "/Settings/Mail?handler=Server"))
        {
            Assert.Equal(HttpStatusCode.Redirect, removed.StatusCode);
        }

        Assert.Null(await app.AsAsync(TestActors.Admin(company.Id), sp => Task.FromResult(sp.GetRequiredService<IKernelSettings>().Get(MailSettings.Password))));
        await ClearServerAsync(company.Id);

        // the server is for administrators only
        var manager = app.ClientAs(TestActors.Person(company.Id, KernelRights.MailManage));
        using var refused = await manager.PostFormAsync("/Settings/Mail", fields, "/Settings/Mail?handler=Server");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    [DatabaseFact]
    public async Task A_template_is_changed_previewed_and_reset()
    {
        var company = await app.CompanyAsync("Vorlagenseite");
        var client = app.ClientAs(TestActors.Person(company.Id, KernelRights.MailManage));
        var url = $"/Settings/Mail/Templates/Edit?key={MailService.TestTemplate}&language=de";
        var page = await client.AssertPageAsync(url, "Testmail");
        Assert.Contains("{Company}", page, StringComparison.Ordinal);
        Assert.Contains("Testmail von Klangwerk HiFi GmbH", page, StringComparison.Ordinal);

        // the preview shows what is in the form, with the sample values, and warns of an unknown placeholder
        var fields = new Dictionary<string, string>
        {
            ["Key"] = MailService.TestTemplate,
            ["Language"] = "de",
            ["Revision"] = "0",
            ["Subject"] = "Probe {COMPANY}",
            ["Body"] = "Hallo {Kunde}",
        };
        using (var preview = await client.PostFormAsync(url, fields, url + "&handler=Preview"))
        {
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
            var html = WebUtility.HtmlDecode(await preview.Content.ReadAsStringAsync());
            Assert.Contains("Probe Klangwerk HiFi GmbH", html, StringComparison.Ordinal);
            Assert.Contains("mail-template-unknown", html, StringComparison.Ordinal);
            Assert.Contains("{Kunde}", html, StringComparison.Ordinal);

            // the form keeps its own address: saving after a preview saves (the address of the preview names its handler)
            Assert.Contains($"action=\"/Settings/Mail/Templates/Edit?key={MailService.TestTemplate}&language=de\"", html, StringComparison.Ordinal);
        }

        Assert.False((await app.AsAsync(TestActors.Person(company.Id, KernelRights.MailManage), sp => sp.GetRequiredService<IMailTemplates>().GetAsync(MailService.TestTemplate, "de")))!.Customized);

        fields["Body"] = "Hallo {Company}";
        using (var saved = await client.PostFormAsync(url, fields))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var list = await client.AssertPageAsync("/Settings/Mail/Templates");
        Assert.Contains("Angepasst (Deutsch)", list, StringComparison.Ordinal);
        var edited = await client.AssertPageAsync(url);
        Assert.Contains(Text.In("de", "mail.Edit.Customized"), edited, StringComparison.Ordinal);
        Assert.Contains("Probe Klangwerk HiFi GmbH", edited, StringComparison.Ordinal);

        // the English tab still has the default
        var english = await client.AssertPageAsync($"/Settings/Mail/Templates/Edit?key={MailService.TestTemplate}&language=en");
        Assert.Contains("Test mail from {Company}", english, StringComparison.Ordinal);

        fields["Revision"] = "1";
        using (var reset = await client.PostFormAsync(url, fields, url + "&handler=Reset"))
        {
            Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        }

        Assert.Contains(Text.In("de", "mail.Edit.IsDefault"), await client.AssertPageAsync(url), StringComparison.Ordinal);
        Assert.Contains(Text.In("de", "mail.Templates.Default"), await client.AssertPageAsync("/Settings/Mail/Templates"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task With_matsmtp_the_server_fields_are_fixed()
    {
        await using var platform = MailFactory.WithPlatform();
        var company = await platform.CompanyAsync("Plattform");
        var admin = platform.ClientAs(TestActors.Admin(company.Id));

        var page = await admin.AssertPageAsync("/Settings/Mail", "E-Mail");
        Assert.Contains(Text.In("de", "mail.Way.MatSmtp", "matsmtp:2025", "app@matsmtp.test"), page, StringComparison.Ordinal);
        Assert.Contains(Text.In("de", "mail.Error.Fixed"), page, StringComparison.Ordinal);
        Assert.Matches("<input[^>]*name=\"Host\"[^>]*disabled", page);
        Assert.DoesNotContain(Text.In("de", "mail.Server.Save"), page, StringComparison.Ordinal);
        Assert.DoesNotContain("relay-secret", page, StringComparison.Ordinal);

        // a change is refused, also when posted by hand
        using (var refused = await admin.PostFormAsync("/Settings/Mail", Server("smtp.example.com", 587, "x@example.com"), "/Settings/Mail?handler=Server"))
        {
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            Assert.Contains(Text.In("de", "mail.Error.Fixed"), WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        var status = await platform.AsAsync(TestActors.Person(company.Id), sp => sp.GetRequiredService<IMail>().StatusAsync());
        Assert.Equal(new MailStatusDto(true, MailWay.MatSmtp, "app@matsmtp.test", true), status);
    }

    /// <summary>No own server: the other tests of the collection start without one.</summary>
    private Task ClearServerAsync(long companyId) => app.AsAsync(TestActors.Admin(companyId), sp =>
        sp.GetRequiredService<MailSettingsService>().SaveServerAsync(new MailServerInput(MailRoute.Auto, null, null, MailSecurity.Auto, null, null, true, null)));

    private static Dictionary<string, string> Server(string host, int port, string from) => new()
    {
        ["Route"] = nameof(MailRoute.Smtp),
        ["Host"] = host,
        ["Port"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["Security"] = nameof(MailSecurity.None),
        ["UserName"] = string.Empty,
        ["Password"] = string.Empty,
        ["FromAddress"] = from,
    };

    /// <summary>A port of this machine where nobody listens.</summary>
    private static int ClosedPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
