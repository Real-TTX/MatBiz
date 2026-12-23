using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Invoicing;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using MatBiz.Web.Pages.Share;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Documents.Dispatch;

/// <summary>
/// The links to documents (V-11). The first five are MatBill's <c>ShareTests</c>, told of documents; the reader of a link is a browser without an account
/// (<see cref="BizFactory.NewClient"/>).
/// </summary>
[Collection(DispatchCollection.Name)]
public sealed partial class ShareTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task Anybody_with_the_link_sees_the_document_and_gets_its_pdf()
    {
        var (company, admin, invoice) = await InvoiceAsync(d => d with { EInvoiceFormat = EInvoiceFormat.XRechnung, BuyerReference = "04011000-12345-03" });
        var link = PathOf(await app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput(Message: "Mit Dank\nund Gruss", RecipientName: "Frau Elb"))));
        Assert.Equal('4', link[17]); // a random uuid (version 4), not one that tells its time
        using var reader = app.NewClient();
        using var response = await reader.GetAsync(new Uri(link, UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Contains("noindex", response.Headers.GetValues("X-Robots-Tag").Single(), StringComparison.Ordinal);
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.All(["Rechnung " + invoice.Number, "238,00", "Mit Dank<br />", "und Gruss<br />", app.Day().AddDays(14).ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture), "data-shared-pdf", "data-shared-xml", "data-shared-page=\"1\""], t => Assert.Contains(t, page, StringComparison.Ordinal));

        // only this document: nothing internal, no name of staff or reader, no menu, nothing of the installable app
        Assert.All(["Test Admin", "Frau Elb", "mat-nav", "manifest.webmanifest", "pwa.js", "/invoicing/"], t => Assert.DoesNotContain(t, page, StringComparison.Ordinal));

        Assert.Equal((await app.StoredAsync(admin, invoice.Id)).Content, await reader.GetByteArrayAsync(new Uri(link + "?handler=Pdf", UriKind.Relative)));
        Assert.Equal((await app.StoredAsync(admin, invoice.Id, xml: true)).Content, await reader.GetByteArrayAsync(new Uri(link + "?handler=Xml", UriKind.Relative)));
        using (var picture = await reader.GetAsync(new Uri(link + "?handler=Page&page=1", UriKind.Relative)))
        {
            Assert.Equal(("image/png", "no-store"), (picture.Content.Headers.ContentType?.MediaType, picture.Headers.CacheControl?.ToString()));
        }

        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(reader, link + "?handler=Page&page=99"));
        var share = Assert.Single(await app.SharesAsync(admin, s => s.ListAsync(invoice.Id)));
        Assert.Equal((1, ShareState.Active, app.Clock.GetUtcNow().UtcDateTime.AddDays(30)), (share.ViewCount, share.State, share.Expires));
        Assert.True(company > 0);
    }

    [DatabaseFact]
    public async Task A_draft_cannot_be_shared()
    {
        await app.SetPublicUrlAsync();
        var admin = TestActors.Admin(await app.CompanyAsync());
        var draft = await app.DraftAsync(admin);
        Assert.Equal("document_not_issued", await CodeAsync(() => app.SharesAsync(admin, s => s.CreateAsync(draft.Id, new ShareInput()))));
        Assert.Empty(await app.SharesAsync(admin, s => s.ListAsync(draft.Id)));
    }

    [DatabaseFact]
    public async Task A_password_is_asked_for_checked_and_remembered_and_guards_the_pdf()
    {
        var (_, admin, invoice) = await InvoiceAsync();
        var link = PathOf(await app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput(Password: "elbe-2026"))));
        using var reader = app.NewClient();
        var closed = WebUtility.HtmlDecode(await reader.GetStringAsync(new Uri(link, UriKind.Relative)));
        Assert.Contains("data-shared=\"password\"", closed, StringComparison.Ordinal);
        Assert.All([invoice.Number!, "238,00"], t => Assert.DoesNotContain(t, closed, StringComparison.Ordinal));
        await AssertClosedAsync(reader, link);

        using (var wrong = await reader.PostFormAsync(link, new Dictionary<string, string> { ["Password"] = "alster-2026" }))
        {
            Assert.Contains("data-shared-wrong", await wrong.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.False(wrong.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.StartsWith("matbiz-share", StringComparison.Ordinal)));
        }

        using (var right = await reader.PostFormAsync(link, new Dictionary<string, string> { ["Password"] = "elbe-2026" }))
        {
            Assert.Equal((HttpStatusCode.Redirect, link), (right.StatusCode, right.Headers.Location?.OriginalString));
            var cookie = right.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("matbiz-share", StringComparison.Ordinal));
            Assert.Contains("path=" + link, cookie, StringComparison.Ordinal);
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("max-age=14400", cookie, StringComparison.OrdinalIgnoreCase);
        }

        // remembered for four hours, for this browser
        Assert.Contains(invoice.Number!, await reader.GetStringAsync(new Uri(link, UriKind.Relative)), StringComparison.Ordinal);
        Assert.Equal((await app.StoredAsync(admin, invoice.Id)).Content, await reader.GetByteArrayAsync(new Uri(link + "?handler=Pdf", UriKind.Relative)));
        using var other = app.NewClient();
        await AssertClosedAsync(other, link);
        app.Clock.Advance(TimeSpan.FromHours(4) + TimeSpan.FromMinutes(1));
        await AssertClosedAsync(reader, link);
    }

    [DatabaseFact]
    public async Task Too_many_wrong_passwords_shut_the_link_for_a_while()
    {
        var (_, admin, invoice) = await InvoiceAsync();
        var share = await app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput(Password: "elbe-2026")));
        var token = Guid.Parse(PathOf(share)[3..]);
        var gates = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => TryAsync(token, "falsch")));
        Assert.All(gates, g => Assert.False(g.Passed));
        var shut = await TryAsync(token, "elbe-2026");
        Assert.Equal((false, 15), (shut.Passed, shut.LockedMinutes));
        using var reader = app.NewClient();
        Assert.Contains("data-shared-locked", await reader.GetStringAsync(new Uri(PathOf(share), UriKind.Relative)), StringComparison.Ordinal);

        // another link of the same document stays open, and this one opens again after a quarter of an hour
        var second = await app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput(Password: "elbe-2026")));
        Assert.True((await TryAsync(Guid.Parse(PathOf(second)[3..]), "elbe-2026")).Passed);
        app.Clock.Advance(TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(1));
        Assert.True((await TryAsync(token, "elbe-2026")).Passed);
    }

    [DatabaseFact]
    public async Task A_link_that_ended_says_so_and_an_unknown_one_is_not_found()
    {
        var (_, admin, invoice) = await InvoiceAsync();
        var revoked = await app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput()));
        var expired = await app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput(Days: 1)));
        var cancelled = await app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput(Days: 365)));
        foreach (var days in new[] { 0, 366 })
        {
            Assert.Equal("invalid", await CodeAsync(() => app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput(Days: days)))));
        }

        var ended = await app.SharesAsync(admin, s => s.RevokeAsync(revoked.Id));
        Assert.Equal((ShareState.Revoked, null), (ended.State, ended.Url));
        app.Clock.Advance(TimeSpan.FromDays(1));
        using var reader = app.NewClient();
        await AssertEndedAsync(reader, PathOf(revoked), "Revoked", "Dieser Link wurde zur\u00fcckgezogen.", invoice);
        await AssertEndedAsync(reader, PathOf(expired), "Expired", "Dieser Link ist abgelaufen.", invoice);
        await app.CancelAsync(admin, invoice.Id);
        await AssertEndedAsync(reader, PathOf(cancelled), "Cancelled", "Dieser Beleg gilt nicht mehr.", invoice);

        Assert.Equal(await UnknownAsync(reader), await UnknownAsync(reader, "/s/kein-link"));
        Assert.Equal("document_cancelled", await CodeAsync(() => app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput()))));
    }

    [DatabaseFact]
    public async Task A_share_of_another_company_or_of_a_switched_off_module_is_not_found()
    {
        var (company, admin, invoice) = await InvoiceAsync();
        var share = await app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput()));
        var stranger = TestActors.Admin(await app.CompanyAsync());
        Assert.Equal("not_found", await CodeAsync(() => app.SharesAsync(stranger, s => s.ListAsync(invoice.Id))));
        Assert.Equal("not_found", await CodeAsync(() => app.SharesAsync(stranger, s => s.RevokeAsync(share.Id))));
        Assert.Equal("not_found", await CodeAsync(() => app.SharesAsync(stranger, s => s.CreateAsync(invoice.Id, new ShareInput()))));
        Assert.Empty((await app.SharesAsync(stranger, s => s.ListAllAsync(new ListRequest()))).Items);

        using var reader = app.NewClient();
        var unknown = await UnknownAsync(reader);
        await app.WhileOffAsync(company, ModuleIds.Invoicing, async () =>
        {
            Assert.Equal(unknown, await UnknownAsync(reader, PathOf(share)));
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(reader, PathOf(share) + "?handler=Logo"));
        });
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(reader, PathOf(share)));

        // whoever is signed in elsewhere sees with the link exactly this document too
        using var signedIn = app.ClientAs(stranger);
        Assert.Contains(invoice.Number!, await signedIn.GetStringAsync(new Uri(PathOf(share), UriKind.Relative)), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_ticket_belongs_to_one_link_and_its_password()
    {
        var (company, admin, invoice) = await InvoiceAsync();
        var first = await app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput(Password: "elbe-2026")));
        var second = await app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput(Password: "elbe-2026")));
        var (one, two) = (Guid.Parse(PathOf(first)[3..]), Guid.Parse(PathOf(second)[3..]));
        var ticket = (await TryAsync(one, "elbe-2026")).Ticket;
        Assert.NotNull((await ResolveAsync(one, ticket)).Document);
        Assert.True((await ResolveAsync(two, ticket)).NeedsPassword);
        Assert.True((await ResolveAsync(one, ticket + "x")).NeedsPassword);

        // another password at the link: the old ticket opens nothing any more
        await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Database.ExecuteSqlAsync(
            $"""UPDATE kernel."DocumentShare" SET "PasswordHash" = (SELECT "PasswordHash" FROM kernel."DocumentShare" WHERE "Token" = {two}) WHERE "Token" = {one} AND "CompanyId" = {company}"""));
        Assert.True((await ResolveAsync(one, ticket)).NeedsPassword);
    }

    [DatabaseFact]
    public async Task The_token_and_the_password_stand_in_no_log_no_history_no_event_and_no_change()
    {
        var (company, admin, invoice) = await InvoiceAsync();
        var share = await app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput(Password: "elbe-2026", RecipientName: "Frau Elb")));
        var token = PathOf(share)[3..];
        using var reader = app.NewClient();
        using (var opened = await reader.PostFormAsync(PathOf(share), new Dictionary<string, string> { ["Password"] = "elbe-2026" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
        }

        await StatusAsync(reader, PathOf(share));
        await StatusAsync(reader, PathOf(share) + "?handler=Pdf");
        await app.SharesAsync(admin, s => s.RevokeAsync(share.Id));
        await app.DispatchAsync();

        var hash = Assert.Single(await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Database.SqlQuery<string>(
            $"""SELECT "PasswordHash" AS "Value" FROM kernel."DocumentShare" WHERE "Token" = {Guid.Parse(token)}""").ToListAsync()));
        var text = string.Join('\n', await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Database.SqlQuery<string>(
            $"""
            SELECT row_to_json(a)::text AS "Value" FROM kernel."AuditLog" a WHERE a."CompanyId" = {company}
            UNION ALL SELECT row_to_json(o)::text FROM kernel."OutboxMessage" o WHERE o."CompanyId" = {company}
            UNION ALL SELECT row_to_json(c)::text FROM kernel."ChangeLog" c WHERE c."CompanyId" = {company}
            """).ToListAsync()));
        Assert.Contains("Frau Elb", text, StringComparison.Ordinal); // the history does tell of the share
        Assert.Contains(DocumentEvents.Shared, text, StringComparison.Ordinal);
        Assert.DoesNotContain(token, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(hash, text, StringComparison.Ordinal);
        Assert.DoesNotContain(app.Log.Lines, l => l.Contains(token, StringComparison.OrdinalIgnoreCase) || l.Contains("elbe-2026", StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task Without_a_public_address_there_is_no_link_and_the_page_says_what_to_set()
    {
        var (_, admin, invoice) = await InvoiceAsync();
        await app.SetPublicUrlAsync(null);
        try
        {
            Assert.Equal("public_url_missing", await CodeAsync(() => app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput()))));
            Assert.Equal("public_url_missing", await CodeAsync(() => app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(To: "a@example.com", IncludeLink: true)))));
            Assert.False((await app.SendingAsync(admin, d => d.ProposeAsync(invoice.Id))).CanLink);
            using var client = app.ClientAs(admin);
            var page = await client.AssertPageAsync("/doc/Share?id=" + invoice.Id);
            Assert.Contains("data-share-nourl", page, StringComparison.Ordinal);
            Assert.DoesNotContain("id=\"doc-share\"", page, StringComparison.Ordinal);
            Assert.DoesNotContain("name=\"IncludeLink\"", await client.AssertPageAsync("/doc/Send?id=" + invoice.Id), StringComparison.Ordinal);
        }
        finally
        {
            await app.SetPublicUrlAsync();
        }

        using var again = app.ClientAs(admin);
        Assert.Contains("name=\"IncludeLink\"", await again.AssertPageAsync("/doc/Send?id=" + invoice.Id), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_mail_with_the_link_opens_the_document()
    {
        var (company, admin, invoice) = await InvoiceAsync();
        await app.SetKernelAsync(company, (DocumentDispatchService.IncludeLinkSetting, "true"), (DocumentDispatchService.CopyToSetting, "archiv@example.com"), (DocumentShareService.DaysSetting, "7"));
        var proposal = await app.SendingAsync(admin, d => d.ProposeAsync(invoice.Id));
        Assert.Equal((true, "archiv@example.com"), (proposal.IncludeLink, proposal.Cc));
        var to = DispatchKit.Address();
        var sent = await app.SendingAsync(admin, d => d.SendAsync(invoice.Id, new DispatchInput(To: to, AttachFiles: false)));
        await app.SendMailAsync();
        var mail = Assert.Single(app.MailsTo(to));
        Assert.Empty(mail.Attachments);
        var url = LinkRegex().Match(mail.TextBody!).Value;
        var share = Assert.Single(await app.SharesAsync(admin, s => s.ListAsync(invoice.Id)));
        Assert.Equal((share.Url, share.Id, to), (url, sent.ShareId, share.RecipientName));
        Assert.Equal(app.Clock.GetUtcNow().UtcDateTime.AddDays(7), share.Expires, TimeSpan.FromMinutes(1));
        Assert.DoesNotContain(url[^36..], mail.Subject, StringComparison.Ordinal);

        // the switches of the page: the files off, the link on
        using (var client = app.ClientAs(admin))
        {
            var other = DispatchKit.Address();
            Assert.Contains("name=\"AttachFiles\"", await client.AssertPageAsync("/doc/Send?id=" + invoice.Id), StringComparison.Ordinal);
            using var done = await client.PostFormAsync("/doc/Send?id=" + invoice.Id, new Dictionary<string, string>
            {
                ["Id"] = invoice.Id.ToString(), ["Attempt"] = "3", ["To"] = other, ["Subject"] = "Ihr Link", ["Body"] = "Hallo", ["IncludeLink"] = "true",
            });
            Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
            await app.SendMailAsync();
            var linked = Assert.Single(app.MailsTo(other));
            Assert.Empty(linked.Attachments);
            Assert.Matches(LinkRegex(), linked.TextBody!);
        }

        using var reader = app.NewClient();
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(reader, url[DispatchKit.PublicUrl.Length..]));
    }

    [DatabaseFact]
    public async Task The_company_sees_and_ends_every_link_but_never_reads_one()
    {
        var (company, admin, invoice) = await InvoiceAsync();
        using var client = app.ClientAs(admin);
        using (var made = await client.PostFormAsync("/doc/Share?id=" + invoice.Id, new Dictionary<string, string> { ["Id"] = invoice.Id.ToString(), ["RecipientName"] = "Frau Elb", ["Days"] = "10", ["Password"] = "kurz" }))
        {
            Assert.Equal(HttpStatusCode.OK, made.StatusCode); // too short: the form again, with the sentence at its field
        }

        using (var made = await client.PostFormAsync("/doc/Share?id=" + invoice.Id, new Dictionary<string, string> { ["Id"] = invoice.Id.ToString(), ["RecipientName"] = "Frau Elb", ["Days"] = "10" }))
        {
            Assert.Equal((HttpStatusCode.Redirect, "/doc/Dispatch?id=" + invoice.Id), (made.StatusCode, made.Headers.Location?.OriginalString));
        }

        var share = Assert.Single(await app.SharesAsync(admin, s => s.ListAsync(invoice.Id)));
        var token = share.Url![^36..];
        Assert.Contains(token, await client.AssertPageAsync("/doc/Dispatch?id=" + invoice.Id), StringComparison.Ordinal);
        using var reads = app.ClientAs(TestActors.Person(company, InvoicingModule.Read));
        Assert.DoesNotContain(token, await reads.AssertPageAsync("/doc/Dispatch?id=" + invoice.Id), StringComparison.Ordinal);

        // the list of the company: a right of its own, no link in it
        using var manager = app.ClientAs(TestActors.Person(company, KernelRights.CompanyManage, InvoicingModule.Read));
        var list = await manager.AssertPageAsync("/company/shares");
        Assert.Contains("Frau Elb", list, StringComparison.Ordinal);
        Assert.DoesNotContain(token, list, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(reads, "/company/shares"));
        using (var refused = await reads.PostFormAsync("/doc/Dispatch?id=" + invoice.Id, new Dictionary<string, string> { ["share"] = share.Id.ToString() }, "/doc/Dispatch?id=" + invoice.Id + "&handler=Revoke"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using (var ended = await manager.PostFormAsync("/company/shares", new Dictionary<string, string> { ["share"] = share.Id.ToString() }, "/company/shares?handler=Revoke"))
        {
            Assert.Equal(HttpStatusCode.Redirect, ended.StatusCode);
        }

        Assert.Equal(ShareState.Revoked, Assert.Single(await app.SharesAsync(admin, s => s.ListAsync(invoice.Id))).State);
        var revoked = await app.SharesAsync(admin, s => s.ListAllAsync(new ListRequest { Filters = new Dictionary<string, string> { [DocumentShareService.StateFilter] = "revoked" } }));
        Assert.Equal((share.Id, "Rechnung", invoice.Number), revoked.Items.Select(i => (i.Id, i.TypeName, i.Number)).Single());
    }

    [Fact]
    public void The_pages_of_a_link_have_a_limit_of_requests() =>
        Assert.Equal(IndexModel.RateLimit, Assert.Single(typeof(IndexModel).GetCustomAttributes(typeof(EnableRateLimitingAttribute), false).Cast<EnableRateLimitingAttribute>()).PolicyName);

    [GeneratedRegex("https://biz\\.example\\.test/s/[0-9a-f-]{36}")]
    private static partial Regex LinkRegex();

    private static string PathOf(ShareDto share) => share.Url![DispatchKit.PublicUrl.Length..];

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string address)
    {
        using var response = await client.GetAsync(new Uri(address, UriKind.Relative));
        return response.StatusCode;
    }

    /// <summary>Without the password: the files lead back to the page, the pictures are not there.</summary>
    private static async Task AssertClosedAsync(HttpClient reader, string link)
    {
        Assert.Equal(HttpStatusCode.Redirect, await StatusAsync(reader, link + "?handler=Pdf"));
        Assert.Equal(HttpStatusCode.Redirect, await StatusAsync(reader, link + "?handler=Xml"));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(reader, link + "?handler=Page&page=1"));
        Assert.Contains("data-shared=\"password\"", await reader.GetStringAsync(new Uri(link, UriKind.Relative)), StringComparison.Ordinal);
    }

    private static async Task AssertEndedAsync(HttpClient reader, string link, string state, string sentence, DocumentDto document)
    {
        using var response = await reader.GetAsync(new Uri(link, UriKind.Relative));
        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("data-shared=\"" + state + "\"", page, StringComparison.Ordinal);
        Assert.Contains(sentence, page, StringComparison.Ordinal);
        Assert.All([document.Number!, "238,00", "Elbblick"], t => Assert.DoesNotContain(t, page, StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Redirect, await StatusAsync(reader, link + "?handler=Pdf"));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(reader, link + "?handler=Page&page=1"));
    }

    /// <summary>The page of a link nobody has: 404, always the same.</summary>
    private static async Task<string> UnknownAsync(HttpClient reader, string? link = null)
    {
        using var response = await reader.GetAsync(new Uri(link ?? "/s/" + Guid.NewGuid(), UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private Task<ShareGate> TryAsync(Guid token, string password) => app.SharesAsync(TestActors.Nobody, s => s.CheckPasswordAsync(token, password));

    private Task<SharedDocumentDto> ResolveAsync(Guid token, string? ticket) => app.SharesAsync(TestActors.Nobody, s => s.ResolveAsync(token, ticket));

    private async Task<(long Company, BizActor Admin, DocumentDto Invoice)> InvoiceAsync(Func<DocumentInput, DocumentInput>? change = null)
    {
        await app.SetPublicUrlAsync();
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        return (company, admin, await app.InvoiceForMailAsync(admin, DispatchKit.Address(), change));
    }
}
