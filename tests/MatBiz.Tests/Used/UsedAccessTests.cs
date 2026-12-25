using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Used;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Transfer;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using MatBiz.Used.Business;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Used.UsedKit;

namespace MatBiz.Tests.Used;

/// <summary>What a piece cost, and to whom it shows (E-01).</summary>
[Collection(PaymentsCollection.Name)]
public sealed class UsedAccessTests(PaymentsFactory app)
{
    private static readonly string[] Staff = [UsedRights.Read, UsedRights.Write, "items.read", "items.write", "invoicing.read", "invoicing.write", "invoicing.issue", "contacts.read", "sales.read"];

    [DatabaseFact]
    public async Task The_purchase_price_is_hidden_without_the_right()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.BoughtAsync(admin, cost: 217.43m);
        var invoice = await app.SellAsync(admin, item);
        await app.DispatchAsync();
        var voucher = (await app.PieceAsync(admin, item)).VoucherId!.Value;
        var staff = TestActors.Person(company, [.. Staff, Contracts.Rights.KernelRights.TransferExport]);
        using var client = app.ClientAs(staff);
        using var boss = app.ClientAs(admin);

        // the pages and the API say it to the administrator and to nobody else
        string[] open = ["/used", "/used/Item?id=" + item, "/used/ItemEdit?id=" + item, "/items/Details?id=" + item, "/Open/invoicing.invoice/" + invoice.Id, UsedApi + "items/" + item, UsedApi + "items", "/search?q=SN-1", "/transfer/export?type=used.items"];
        foreach (var path in open)
        {
            using var answer = await client.GetAsync(new Uri(path, UriKind.Relative));
            Assert.True(answer.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect, path + " " + answer.StatusCode);
            AssertSilent(await answer.Content.ReadAsStringAsync(), path);
        }

        foreach (var path in new[] { "/used", "/used/Item?id=" + item, UsedApi + "items/" + item, "/used/Margins?from=2026-06-01", "/transfer/export?type=used.items" })
        {
            Assert.Contains("217", await boss.GetStringAsync(new Uri(path, UriKind.Relative)), StringComparison.Ordinal);
        }

        string[] closed =
        [
            "/used/Margins", "/used/Vouchers", "/used/Vouchers/Details?id=" + voucher, "/used/Vouchers/New?item=" + item, "/used/Vouchers/Edit", "/used/Gap?id=" + Guid.NewGuid(), "/transfer/export?type=used.margins",
            UsedApi + "margins", UsedApi + "margins/totals", UsedApi + "vouchers", UsedApi + "vouchers/" + voucher,
        ];
        foreach (var path in closed)
        {
            using var answer = await client.GetAsync(new Uri(path, UriKind.Relative));
            Assert.True(answer.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, path + " " + answer.StatusCode);
            AssertSilent(await answer.Content.ReadAsStringAsync(), path);
        }

        // it is not typed blindly either, and what is known stays when something else changes
        Assert.Equal("forbidden", await CodeAsync(() => app.PiecesAsync(staff, p => p.SaveAsync(item, new UsedItemInput { IsUnique = true, PurchasePrice = 1m }))));
        var piece = await app.PiecesAsync(staff, p => p.SaveAsync(item, new UsedItemInput { Condition = "b-ware", IsUnique = true, MarginScheme = true }));
        Assert.Equal((false, null, null, null, null), (piece.SeesPurchase, piece.PurchasePrice, piece.VoucherId, piece.PurchaseLocked, piece.ProposedPurchasePrice));
        Assert.Equal(217.43m, (await app.PieceAsync(admin, item)).PurchasePrice);

        // the order of a list tells nothing: the sort by price does not exist for staff
        var definition = await app.PiecesAsync(staff, p => p.ListDefinitionAsync());
        Assert.DoesNotContain(definition.Sorts, s => s.Name == "price");
        Assert.DoesNotContain(definition.Columns, c => c.Key == "price");
        Assert.DoesNotContain(definition.Filters.SelectMany(f => f.Options), o => o.Value == UsedItemList.ShowNoPrice);

        // the voucher is no record for staff: no hit, no link, no change
        await app.AsAsync(staff, async sp =>
        {
            Assert.Null(await sp.GetRequiredService<IRecordLinks>().FindAsync(new RecordRef(UsedDocuments.Voucher, voucher), CancellationToken.None));
            Assert.Null(await sp.GetRequiredService<ITransfers>().SourceAsync(MarginList.Id));
        });

        // the audit log has a right of its own: it names the pieces and vouchers, never what was paid
        var auditor = TestActors.Person(company, [.. Staff, Contracts.Rights.KernelRights.AuditRead]);
        var trail = await app.AsAsync(auditor, sp => sp.GetRequiredService<Kernel.Audit.AuditTrail>().SearchAsync(new Contracts.Audit.AuditQuery(Page: new PageQuery(1, 200))));
        Assert.Contains(trail.Items, e => (e.Root ?? e.Record)?.Id == voucher);
        Assert.Contains(trail.Items, e => e.Record?.Id == item);
        AssertSilent(JsonSerializer.Serialize(trail, PageKit.Json).Replace("AK-2026-0001", string.Empty, StringComparison.Ordinal), "audit");

        static void AssertSilent(string text, string path)
        {
            Assert.False(text.Contains("217,43", StringComparison.Ordinal) || text.Contains("217.43", StringComparison.Ordinal), path);
            Assert.False(text.Contains("231,57", StringComparison.Ordinal) || text.Contains("231.57", StringComparison.Ordinal), path);
            Assert.False(text.Contains("AK-2026-0001", StringComparison.Ordinal), path);
        }
    }

    [DatabaseFact]
    public async Task Staff_sells_a_piece_without_seeing_its_price()
    {
        var company = await app.UsedCompanyAsync();
        var item = await app.BoughtAsync(TestActors.Admin(company));
        var staff = TestActors.Person(company, Staff);
        var contact = await app.CustomerAsync(TestActors.Admin(company));
        var input = await app.InputAsync(staff, InvoicingDocuments.Invoice, contact);
        var draft = await app.AsAsync(staff, async sp => await sp.GetRequiredService<Kernel.Documents.IDocuments>().CreateAsync(
            InvoicingDocuments.Invoice,
            input with { Lines = [await sp.GetRequiredService<Kernel.Documents.Editing.IDocumentEditor>().ResolveLineAsync(InvoicingDocuments.Invoice, input, item, 1m)] }));
        await app.IssueAsync(staff, draft);
        Assert.Equal(200m, Assert.Single(await app.EntriesAsync(TestActors.Admin(company))).Margin);
        Assert.Equal("forbidden", await CodeAsync(() => app.TotalsAsync(staff)));
        Assert.Equal("forbidden", await CodeAsync(() => app.VoucherDraftAsync(staff, item, 1m)));
    }

    [DatabaseFact]
    public async Task The_events_say_what_happened_and_no_price()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.BoughtAsync(admin, cost: 217.43m);
        var invoice = await app.SellAsync(admin, item);
        var told = await app.AsAsync(admin, sp => sp.GetRequiredService<Kernel.Data.KernelDbContext>().Database.SqlQueryRaw<string>(
            "SELECT \"Type\" || ' ' || \"Payload\"::text AS \"Value\" FROM used.\"OutboxMessage\" WHERE \"CompanyId\" = {0} UNION ALL SELECT \"Type\" || ' ' || \"Payload\"::text FROM kernel.\"OutboxMessage\" WHERE \"CompanyId\" = {0}",
            company).ToListAsync());
        Assert.Contains(told, t => t.StartsWith(UsedEvents.ItemSold + " ", StringComparison.Ordinal) && t.Contains(invoice.Id.ToString("D"), StringComparison.Ordinal));
        Assert.Contains(told, t => t.StartsWith(UsedEvents.VoucherIssued + " ", StringComparison.Ordinal));
        Assert.DoesNotContain(told, t => t.StartsWith("used.", StringComparison.Ordinal) && UsedKit.WithoutIds(t).Contains("217", StringComparison.Ordinal));
    }

    [Fact]
    public void Digits_in_an_id_are_no_price()
    {
        const string Id = "01a2ad68-2056-7b21-8217-0217a4c5d217";
        Assert.DoesNotContain("217", UsedKit.WithoutIds("{\"id\": \"" + Id + "\"}"), StringComparison.Ordinal);
        Assert.Contains("217", UsedKit.WithoutIds("{\"id\": \"" + Id + "\", \"price\": 217.43}"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_pages_lead_from_the_item_over_the_voucher_to_the_margin()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.ItemAsync(admin, "Thorens TD 160", 449m);
        using var client = app.ClientAs(admin);
        Assert.Contains("/used/ItemEdit?id=" + item, await client.AssertPageAsync("/used/Item?id=" + item, "Thorens TD 160"), StringComparison.Ordinal);
        using (var saved = await client.PostFormAsync("/used/ItemEdit?id=" + item, new Dictionary<string, string>
        {
            ["Id"] = item.ToString("D"), ["Revision"] = "0", ["Condition"] = "gebraucht", ["SerialNumber"] = "48217", ["IsUnique"] = "true", ["MarginScheme"] = "true",
        }))
        {
            Assert.Equal("/used/Item?id=" + item, saved.Headers.Location?.OriginalString);
        }

        // the voucher with seller and price, issued from its view
        var seller = await app.CustomerAsync(admin);
        Assert.Contains("used.newVoucher", await client.GetStringAsync(new Uri("/items/Details?id=" + item, UriKind.Relative)), StringComparison.Ordinal);
        using (var missing = await client.PostFormAsync("/used/Vouchers/New?item=" + item, new Dictionary<string, string> { ["item"] = item.ToString("D"), ["Date"] = "2026-06-10" }))
        {
            var html = await missing.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, missing.StatusCode);
            Assert.Contains("W\u00e4hle den Verk\u00e4ufer.", WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        }

        string edit;
        using (var made = await client.PostFormAsync("/used/Vouchers/New?item=" + item, new Dictionary<string, string>
        {
            ["item"] = item.ToString("D"), ["Date"] = "2026-06-10", ["Seller"] = seller.ToString("D"), ["Price"] = "249,00",
        }))
        {
            edit = made.Headers.Location!.OriginalString;
        }

        Assert.StartsWith("/used/Vouchers/Edit?id=", edit, StringComparison.Ordinal);
        var form = WebUtility.HtmlDecode(await client.AssertPageAsync(edit));
        Assert.Contains("frei von Rechten Dritter", form, StringComparison.Ordinal);
        var voucher = await app.GetAsync(admin, Guid.Parse(edit[^36..]));
        await app.ActAsync(admin, voucher, VoucherActions.Issue);
        Assert.Contains("frei von Rechten Dritter", await app.PaperAsync(admin, voucher.Id), StringComparison.Ordinal);
        await client.AssertPageAsync("/used/Vouchers/Details?id=" + voucher.Id);
        await client.AssertPageAsync("/used/Vouchers");

        var invoice = await app.SellAsync(admin, item);
        var margins = await client.AssertPageAsync("/used/Margins?period=quarter&from=2026-05-05");
        Assert.Contains("data-from=\"2026-04-01\"", margins, StringComparison.Ordinal);
        Assert.Contains("data-value=\"31.93\"", margins, StringComparison.Ordinal);
        Assert.Contains(invoice.Number!, margins, StringComparison.Ordinal);
        Assert.Contains("data-used-export", margins, StringComparison.Ordinal);
        Assert.Contains("used-margins-empty", await client.AssertPageAsync("/used/Margins?period=month&from=2026-05-05"), StringComparison.Ordinal);
        var csv = await client.GetStringAsync(new Uri(Web.Lists.ListExport.Href(MarginList.Id, MarginList.Request(June)), UriKind.Relative));
        Assert.Contains("200.00", csv.Replace("200,00", "200.00", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("data-piece-status=\"Sold\"", await client.AssertPageAsync("/used?status=Sold"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_demo_has_four_pieces_one_sold_and_a_second_run_changes_nothing()
    {
        await using var fresh = new BizFactory();
        var seeder = fresh.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var admin = TestActors.Admin(context.CompanyId);
        var first = await ListAsync();
        Assert.Equal(4, first.Count);
        Assert.Equal(["AK", "AK", "AK", null], first.Select(p => p.VoucherNumber?[..2]).OrderBy(n => n is null));
        Assert.Equal(context.GetAppId(UsedDemo.InvoiceKey), Assert.Single(first, p => p.Status == UsedItemStatus.Sold).SoldDocumentId);
        await seeder.RunAsync();
        Assert.Equal(first.Select(p => (p.Id, p.Revision)), (await ListAsync()).Select(p => (p.Id, p.Revision)));

        async Task<IReadOnlyList<UsedItemDto>> ListAsync() => (await fresh.AsAsync(admin, sp => sp.GetRequiredService<UsedItemService>().ListAsync(ListRequest.Default))).Items;
    }
}
