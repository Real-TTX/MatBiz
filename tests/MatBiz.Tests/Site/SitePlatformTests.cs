using System.Text.Json;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Site;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Todos;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Site;

/// <summary>What the rest of MatBiz shows of sites (E-07), what somebody without prices and invoices meets nowhere, and the demo.</summary>
[Collection(SiteCollection.Name)]
public sealed class SitePlatformTests(SiteFactory app)
{
    [DatabaseFact]
    public async Task Who_may_not_see_prices_and_invoices_meets_none_anywhere()
    {
        var (company, admin) = await app.SiteCompanyAsync();

        // amounts nobody mistakes for something else: 77.31 each, 3092.40 in the invoice, 61.37 for the extra work
        var (site, order) = await app.SiteAsync(admin, null, Line("Innenputz", 100m, 77.31m));
        var sheet = await app.MeasureAsync(admin, site, order, Today, "40");
        var extra = await app.ExtraAsync(admin, site, Today, "Schutt entsorgt", "3", 61.37m);
        var invoice = await app.IssueProgressAsync(admin, site);
        var foreman = TestActors.Person(company, SiteModule.Read, SiteModule.Write, SiteModule.Measure, SiteModule.Bill, "contacts.read");
        using var client = app.ClientAs(foreman);
        var api = SiteFactory.SiteApi;
        string[] pages =
        [
            "/", "/Todos", "/site", $"/site/Details?id={site.Id}", $"/site/Details?id={site.Id}&tab=orders", $"/site/Details?id={site.Id}&tab=measurements", $"/site/Details?id={site.Id}&tab=files",
            $"/site/Edit?id={site.Id}", $"/site/Measurements", $"/site/Measurements/Details?id={sheet.Id}", $"/site/Measurements/Details?id={extra.Id}", $"/site/Contact?id={site.ContactId}",
            $"/site/Progress?id={site.Id}&line={order.Lines[0].Id}", api + "sites", api + $"sites/{site.Id}", api + $"sites/{site.Id}/progress", api + "measurements", api + $"measurements/{extra.Id}",
            "/api/apps/v1/changes?since=0", "/api/apps/v1/search?q=Deich",
        ];
        foreach (var page in pages)
        {
            var html = await client.TextAsync(page);
            if (page.Contains("/changes", StringComparison.Ordinal))
            {
                // the core names every document it stored by its bare id (kernel.document), whoever asks; nothing of the module may do it too
                var changes = (await client.GetJsonAsync<JsonElement>(page)).GetProperty("changes").EnumerateArray().ToList();
                Assert.NotEmpty(changes);
                html = string.Join('\n', changes.Where(c => c.GetProperty("type").GetString() != "kernel.document").Select(c => c.GetRawText()));
            }

            foreach (var secret in new[] { "77,31", "77.31", "61,37", "61.37", "3.092,40", "3092.4", invoice.Number!, invoice.Id.ToString() })
            {
                Assert.False(html.Contains(secret, StringComparison.OrdinalIgnoreCase), $"{page} says {secret}");
            }
        }

        // the invoices themselves are not for them, on no way
        Assert.Empty((await app.AsAsync(foreman, sp => sp.GetRequiredService<ISearch>().SearchAsync(invoice.Number!))).Groups);
        Assert.Equal("forbidden", await CodeAsync(() => app.InvoicesAsync(foreman, site)));
        Assert.Equal("forbidden", await CodeAsync(() => app.PreviewAsync(foreman, site)));
        Assert.Equal("forbidden", await CodeAsync(() => app.SitesAsync(foreman, s => s.AddOrderAsync(site.Id, order.Id))));

        // the history says that a price was set, not which
        var history = await app.AsAsync(foreman, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(new RecordRef(SiteNames.MeasurementRecord, extra.Id), new PageQuery(1, 50)));
        Assert.DoesNotContain(history.Items.SelectMany(e => e.Changes), c => c.Field == "UnitPrice" || (c.Old + c.New).Contains("61", StringComparison.Ordinal));
        Assert.Contains(
            (await app.AsAsync(admin, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(new RecordRef(SiteNames.MeasurementRecord, extra.Id), new PageQuery(1, 50)))).Items.SelectMany(e => e.Changes),
            c => c.Field == "UnitPrice");
    }

    [DatabaseFact]
    public async Task What_waits_is_said_once_and_only_to_whom_it_concerns()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, i => i with { RetentionPercent = 5m, RetentionDueDate = new DateOnly(2026, 7, 20) });
        var measurer = TestActors.Person(company, SiteModule.Read, SiteModule.Measure);
        await RefreshAsync();
        Assert.Equal(["measurement.missing"], await KindsAsync(admin));
        Assert.Equal(["measurement.missing"], await KindsAsync(measurer));

        // measured on 2 June, nobody billed it by the middle of July
        await app.MeasureAsync(admin, site, order, new DateOnly(2026, 6, 2), "40");
        await RefreshAsync();
        Assert.Empty(await KindsAsync(admin));
        app.GoTo(new DateOnly(2026, 7, 3));
        await RefreshAsync();
        Assert.Equal(["invoice.due"], await KindsAsync(admin));
        Assert.Empty(await KindsAsync(measurer));

        // billed; what was kept back is due soon, and still when the site is closed
        await app.IssueProgressAsync(admin, site);
        await RefreshAsync();
        Assert.Equal(["retention.due"], await KindsAsync(admin));
        Assert.Empty(await KindsAsync(measurer));
        app.GoTo(Today);

        Task RefreshAsync() => app.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);
        async Task<List<string>> KindsAsync(BizActor actor) =>
            [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items.Where(t => t.Module == ModuleIds.Site).Select(t => t.Kind ?? string.Empty)];
    }

    [DatabaseFact]
    public async Task Events_name_the_right_that_guards_them()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var rights = await app.AsAsync(admin, sp =>
        {
            var catalog = sp.GetRequiredService<IEventCatalog>();
            return Task.FromResult(new[] { SiteEvents.InvoiceDrafted, SiteEvents.Created, SiteEvents.Accepted, SiteEvents.MeasurementFinalized }.Select(catalog.RightOf).ToList());
        });
        Assert.Equal([SiteModule.ReadInvoices, SiteModule.Read, SiteModule.Read, SiteModule.Read], rights);
    }

    [DatabaseFact]
    public async Task The_search_the_tile_and_the_contact_find_a_site()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var (site, _) = await app.SiteAsync(admin, null);
        foreach (var text in new[] { site.Number, "Deich" })
        {
            Assert.Contains(await FindAsync(admin, text), i => i.Record == new RecordRef(SiteNames.SiteRecord, site.Id));
        }

        Assert.Empty(await FindAsync(TestActors.Person(company, "contacts.read"), site.Number));
        var tile = (await app.AsAsync(admin, sp => sp.GetRequiredService<IHome>().LoadAsync())).Tiles.Single(t => t.Id == "site.running");
        Assert.Equal(1m, tile.Kpi!.RawValue);
        var tabs = await app.AsAsync(admin, sp => sp.GetRequiredService<IRecordContributions>().TabsAsync(new RecordRef("contacts.contact", site.ContactId!.Value)));
        Assert.Equal(1, tabs.Single(t => t.Key == SiteModule.ContactTab).Count);

        async Task<List<RecordSummaryDto>> FindAsync(BizActor actor, string text) =>
            [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ISearch>().SearchAsync(text))).Groups.SelectMany(g => g.Items)];
    }

    [DatabaseFact]
    public async Task The_demo_has_a_site_and_a_second_run_changes_nothing()
    {
        await using var demo = new BizFactory();
        var seeder = demo.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var admin = TestActors.Admin(context.CompanyId);
        var first = Assert.Single(await ListAsync());
        Assert.Equal((SiteStatus.Running, SiteStep.BillProgress, true, 5m), (first.Status, first.NextStep, first.BilledNet > 0m, first.RetentionPercent));

        // what the demo of the invoices billed of the order counts, and the next one has something to bill
        var preview = await demo.AsAsync(admin, sp => sp.GetRequiredService<SiteBillingService>().PreviewAsync(first.Id, new SiteBillingInput()));
        Assert.Equal((true, 1), (preview.Net > 0m, preview.Earlier.Count));
        await seeder.RunAsync();
        Assert.Equal((first.Id, first.Revision), (await ListAsync()).Select(s => (s.Id, s.Revision)).Single());

        async Task<IReadOnlyList<SiteDto>> ListAsync() => (await demo.AsAsync(admin, sp => sp.GetRequiredService<SiteService>().ListAsync(ListRequest.Default))).Items;
    }
}
