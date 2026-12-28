using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Site;
using MatBiz.Tests.Client;
using MatBiz.Tests.Filing;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Site;

/// <summary>The API of the module (E-07): revisions, rights, other companies, the module switched off.</summary>
[Collection(SiteCollection.Name)]
public sealed class SiteApiTests(SiteFactory app)
{
    private const string Sites = SiteFactory.SiteApi + "sites";

    private const string Sheets = SiteFactory.SiteApi + "measurements";

    [DatabaseFact]
    public async Task An_old_revision_is_a_conflict_with_the_current_state()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, _) = await app.SiteAsync(admin, null);
        using var client = app.ClientAs(admin);
        foreach (var (url, body) in new[]
                 {
                     (Sites, new Dictionary<string, object> { ["name"] = "Eins" }),
                     (Sheets, new Dictionary<string, object> { ["title"] = "Eins", ["siteId"] = site.Id }),
                 })
        {
            var field = body.Keys.First();
            var id = Guid.CreateVersion7();
            long revision;
            using (var post = await client.PostJsonAsync(url, new Dictionary<string, object>(body) { ["id"] = id }))
            {
                Assert.Equal(HttpStatusCode.Created, post.StatusCode);
                revision = (await post.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("revision").GetInt64();
            }

            using (var again = await client.PostJsonAsync(url, new Dictionary<string, object>(body) { ["id"] = id, [field] = "Noch einmal" }))
            {
                Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            }

            using (var put = await client.SendJsonAsync(HttpMethod.Put, $"{url}/{id}", new Dictionary<string, object>(body) { [field] = "Zwei", ["revision"] = revision }))
            {
                Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            }

            using var stale = await client.SendJsonAsync(HttpMethod.Put, $"{url}/{id}", new Dictionary<string, object>(body) { [field] = "Alt", ["revision"] = revision });
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal("Zwei", (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("current").GetProperty(field).GetString());
        }

        using var status = await client.PostJsonAsync($"{Sites}/{site.Id}/status", new { status = "Accepted", date = "2026-06-15", revision = site.Revision - 1 });
        Assert.Equal(HttpStatusCode.Conflict, status.StatusCode);
    }

    [DatabaseFact]
    public async Task A_finished_sheet_does_not_change()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        var sheet = await app.SheetAsync(admin, site);
        using var client = app.ClientAs(admin);

        // sent twice, a line is there once
        var line = new { id = Guid.CreateVersion7(), orderLineId = order.Lines[0].Id, formula = "3 \u00d7 4,20 \u00d7 2,50" };
        foreach (var expected in new[] { HttpStatusCode.Created, HttpStatusCode.OK })
        {
            using var sent = await client.PostJsonAsync($"{Sheets}/{sheet.Id}/lines", line);
            Assert.Equal(expected, sent.StatusCode);
        }

        using (var final = await client.PostJsonAsync($"{Sheets}/{sheet.Id}/finalize", new { }))
        {
            Assert.Equal(HttpStatusCode.OK, final.StatusCode);
        }

        var before = await client.GetJsonAsync<MeasurementDto>($"{Sheets}/{sheet.Id}");
        Assert.Equal((MeasurementStatus.Final, 31.5m), (before.Status, Assert.Single(before.Lines).Quantity));
        foreach (var (method, url, body) in new (HttpMethod, string, object)[]
                 {
                     (HttpMethod.Put, "", new { siteId = site.Id, title = "Anders" }),
                     (HttpMethod.Delete, "", new { }),
                     (HttpMethod.Post, "/lines", new { orderLineId = order.Lines[0].Id, formula = "1" }),
                     (HttpMethod.Put, "/lines/" + line.id, new { orderLineId = order.Lines[0].Id, formula = "1" }),
                     (HttpMethod.Delete, "/lines/" + line.id, new { }),
                 })
        {
            using var refused = await client.SendJsonAsync(method, $"{Sheets}/{sheet.Id}{url}", body);
            await ClientKit.ProblemAsync(refused, HttpStatusCode.UnprocessableEntity, "sheet_final");
        }

        var after = await client.GetJsonAsync<MeasurementDto>($"{Sheets}/{sheet.Id}");
        Assert.Equal((before.Revision, before.Title, 1), (after.Revision, after.Title, after.Lines.Count));
    }

    [DatabaseFact]
    public async Task Without_the_right_nothing_changes()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        await app.MeasureAsync(admin, site, order, Today, "10");
        using var reader = app.ClientAs(TestActors.Person(company, SiteModule.Read));
        await RefusedAsync(reader, HttpMethod.Put, $"{Sites}/{site.Id}", new { name = "Fremd" });
        await RefusedAsync(reader, HttpMethod.Post, $"{Sites}/{site.Id}/status", new { status = "Closed" });
        await RefusedAsync(reader, HttpMethod.Post, $"{Sheets}", new { siteId = site.Id, title = "Fremd" });
        await RefusedAsync(reader, HttpMethod.Put, $"{Sites}/{site.Id}/progress/{order.Lines[0].Id}", new { percent = 10 });
        await RefusedAsync(reader, HttpMethod.Post, $"{Sites}/{site.Id}/invoices", new { });

        // the right to bill sites alone makes no invoice, and shows none
        foreach (var rights in new string[][] { [SiteModule.Bill], [SiteModule.Bill, SiteModule.ReadInvoices, SiteModule.WriteInvoices], [SiteModule.Bill, SiteModule.ReadOrders, SiteModule.ReadInvoices] })
        {
            using var biller = app.ClientAs(TestActors.Person(company, [SiteModule.Read, .. rights]));
            await RefusedAsync(biller, HttpMethod.Post, $"{Sites}/{site.Id}/invoices", new { });
            using var preview = await biller.GetAsync(new Uri($"{Sites}/{site.Id}/billing/preview", UriKind.Relative));
            Assert.Equal(HttpStatusCode.Forbidden, preview.StatusCode);
        }

        Assert.Equal(0, await app.InvoiceCountAsync(admin));

        static async Task RefusedAsync(HttpClient client, HttpMethod method, string url, object body)
        {
            using var response = await client.SendJsonAsync(method, url, body);
            Assert.Equal((url, HttpStatusCode.Forbidden), (url, response.StatusCode));
        }
    }

    [DatabaseFact]
    public async Task Another_company_finds_nothing()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        var sheet = await app.MeasureAsync(admin, site, order, Today, "10");
        var (_, stranger) = await app.SiteCompanyAsync();
        using var client = app.ClientAs(stranger);
        foreach (var url in new[]
                 {
                     $"{Sites}/{site.Id}", $"{Sites}/{site.Id}/progress", $"{Sites}/{site.Id}/invoices", $"{Sites}/{site.Id}/billing/preview", $"{Sheets}/{sheet.Id}",
                     $"/site/Details?id={site.Id}", $"/site/Edit?id={site.Id}", $"/site/Accept?id={site.Id}", $"/site/Order?id={site.Id}", $"/site/Invoice?id={site.Id}",
                     $"/site/Progress?id={site.Id}&line={order.Lines[0].Id}", $"/site/Measurements/Details?id={sheet.Id}", $"/site/Measurements/Edit?id={sheet.Id}", $"/site/Measurements/Line?id={sheet.Id}",
                 })
        {
            using var hidden = await client.GetAsync(new Uri(url, UriKind.Relative));
            Assert.Equal((url, HttpStatusCode.NotFound), (url, hidden.StatusCode));
        }

        using var foreignOrder = await client.PostJsonAsync(Sites, new { name = "Fremd", orderId = order.Id });
        await ClientKit.ProblemAsync(foreignOrder, HttpStatusCode.UnprocessableEntity, "order_not_found");
    }

    [DatabaseFact]
    public async Task With_the_module_off_the_api_says_so_and_the_pages_are_gone()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        using var client = app.ClientAs(admin);
        var pages = new[] { "/", $"/contacts/Details?id={site.ContactId}", $"/sales/Orders/Details?id={order.Id}" };
        foreach (var page in pages)
        {
            Assert.Contains("/site", await client.AssertPageAsync(page), StringComparison.Ordinal);
        }

        await app.SwitchAsync(company, false);
        foreach (var url in new[] { $"{Sites}/{site.Id}", Sites, Sheets })
        {
            using var off = await client.GetAsync(new Uri(url, UriKind.Relative));
            await ClientKit.ProblemAsync(off, HttpStatusCode.NotFound, "module_off");
        }

        foreach (var page in new[] { "/site", $"/site/Details?id={site.Id}", "/site/Measurements", $"/site/Contact?id={site.ContactId}" })
        {
            using var gone = await client.GetAsync(new Uri(page, UriKind.Relative));
            Assert.Equal((page, HttpStatusCode.NotFound), (page, gone.StatusCode));
        }

        foreach (var page in pages)
        {
            Assert.DoesNotContain("\"/site", await client.AssertPageAsync(page), StringComparison.Ordinal);
        }

        await app.SwitchAsync(company, true);
        Assert.Equal("Haus am Deich", (await client.GetJsonAsync<SiteDto>($"{Sites}/{site.Id}")).Name);
    }
}
