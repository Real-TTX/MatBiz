using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Site;

/// <summary>Construction sites, their orders and sheets (E-07).</summary>
[Collection(SiteCollection.Name)]
public sealed class SiteTests(SiteFactory app)
{
    [DatabaseFact]
    public async Task Measured_quantities_add_up_and_only_final_sheets_count()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null, Line("Innenputz", 100m, 20m), Line("Tueren", 4m, 150m));
        await app.MeasureAsync(admin, site, order, Today.AddDays(-5), "3 \u00d7 4,20 \u00d7 2,50 - 2 \u00d7 0,90", "1");
        await app.MeasureAsync(admin, site, order, Today.AddDays(-3), "10");
        var draft = await app.SheetAsync(admin, site);
        draft = await app.SheetsAsync(admin, s => s.AddLineAsync(draft.Id, new MeasurementLineInput { OrderLineId = order.Lines[0].Id, Formula = "50" }));
        Assert.Equal((50m, "Innenputz", "Stk"), (draft.Lines[0].Quantity, draft.Lines[0].Description, draft.Lines[0].Unit));

        var lines = (await app.SitesAsync(admin, s => s.ProgressAsync(site.Id))).Orders[0].Lines;
        Assert.Equal([(39.7m, 39.7m), (1m, 25m)], lines.Select(l => (l.Done!.Value, l.DonePercent!.Value)));

        // 39.7 of 100 at 20.00 and 1 of 4 at 150.00: 944.00 of 2600.00
        Assert.Equal(36.3m, (await app.NowAsync(admin, site)).ProgressPercent);

        await app.SheetsAsync(admin, s => s.FinalizeAsync(draft.Id));
        Assert.Equal(89.7m, (await app.SitesAsync(admin, s => s.ProgressAsync(site.Id))).Orders[0].Lines[0].Done);

        // a sheet that counts is corrected with another one, and never below zero
        Assert.Equal("sheet_final", await CodeAsync(() => app.SheetsAsync(admin, s => s.RemoveLineAsync(draft.Id, draft.Lines[0].Id))));
        Assert.Equal("sheet_final", await CodeAsync(() => app.SheetsAsync(admin, async s => { await s.DeleteAsync(draft.Id); return 0; })));
        await app.MeasureAsync(admin, site, order, Today, "-9,7");
        Assert.Equal(80m, (await app.SitesAsync(admin, s => s.ProgressAsync(site.Id))).Orders[0].Lines[0].Done);
        Assert.Equal("below_zero", await CodeAsync(() => app.MeasureAsync(admin, site, order, Today, "-80,1")));
    }

    [DatabaseFact]
    public async Task A_line_is_measured_or_has_a_state_in_percent_but_not_both()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null, Line("Innenputz", 100m, 20m), Line("Tueren", 4m, 150m));
        await app.MeasureAsync(admin, site, order, Today, "10");
        Assert.Equal("line_measured", await CodeAsync(() => PercentAsync(0, 50m)));
        await PercentAsync(1, 50m);
        Assert.Equal((2m, 50m), await StateAsync());
        Assert.Equal("line_has_percent", await CodeAsync(() => app.MeasureAsync(admin, site, order, Today, "", "1")));
        Assert.Equal("percent", await CodeAsync(() => PercentAsync(1, 100.5m)));
        Assert.Equal("day", await CodeAsync(() => PercentAsync(1, 60m, Today.AddDays(1))));
        await PercentAsync(1, null);
        Assert.Null((await app.SitesAsync(admin, s => s.ProgressAsync(site.Id))).Orders[0].Lines[1].Done);
        await app.MeasureAsync(admin, site, order, Today, "", "1");

        Task<int> PercentAsync(int line, decimal? percent, DateOnly? day = null) => app.SheetsAsync(admin, async s =>
        {
            await s.SetLineProgressAsync(site.Id, order.Lines[line].Id, percent, day);
            return 0;
        });

        async Task<(decimal?, decimal?)> StateAsync() => (await app.SitesAsync(admin, s => s.ProgressAsync(site.Id))).Orders[0].Lines[1] is var l ? (l.Done, l.Percent) : default;
    }

    [DatabaseFact]
    public async Task A_formula_that_is_none_is_refused_at_its_field()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        var sheet = await app.SheetAsync(admin, site);
        foreach (var formula in new[] { "", "3 x x 4", "1/0", "2-2", "1.234", "rm -rf" })
        {
            var ex = await Assert.ThrowsAsync<BizException>(() =>
                app.SheetsAsync(admin, s => s.AddLineAsync(sheet.Id, new MeasurementLineInput { OrderLineId = order.Lines[0].Id, Formula = formula })));
            Assert.Equal(("formula", "Formula"), (ex.Code, ex.Field));
        }

        Assert.Equal("no_lines", await CodeAsync(() => app.SheetsAsync(admin, s => s.FinalizeAsync(sheet.Id))));
        Assert.Equal("day", await CodeAsync(() => app.SheetAsync(admin, site, Today.AddDays(1))));
    }

    [DatabaseFact]
    public async Task An_order_belongs_to_one_site_and_orders_of_a_site_can_be_billed_together()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, null);
        Assert.Equal("order_taken", await CodeAsync(() => app.SiteOfAsync(admin, order)));
        Assert.Equal("order_not_found", await CodeAsync(() => app.SitesAsync(admin, s => s.AddOrderAsync(site.Id, Guid.NewGuid()))));

        // of the same customer it comes in as a change order, of another one it does not
        var other = await app.OrderAsync(admin, null, Line("Fliesen", 5m, 30m));
        Assert.Equal("order_differs", await CodeAsync(() => app.SitesAsync(admin, s => s.AddOrderAsync(site.Id, other.Id))));
        var more = await MoreAsync(null);
        Assert.Equal([more.Id], (await app.SitesAsync(admin, s => s.OrderChoicesAsync(site.Id))).Select(o => o.Id));
        var both = await app.SitesAsync(admin, s => s.AddOrderAsync(site.Id, more.Id));
        Assert.Equal([(order.Id, false), (more.Id, true)], both.Orders.Select(o => (o.OrderId, o.IsChangeOrder)));
        Assert.Equal(2150m, both.OrderNet);
        Assert.Equal("order_differs", await CodeAsync(async () => await app.SitesAsync(admin, async s => await s.AddOrderAsync(site.Id, (await MoreAsync(5m)).Id))));

        // measured, it stays
        await app.MeasureAsync(admin, site, order, Today, "1");
        Assert.Equal("order_in_use", await CodeAsync(() => app.SitesAsync(admin, s => s.RemoveOrderAsync(site.Id, order.Id))));
        Assert.Single((await app.SitesAsync(admin, s => s.RemoveOrderAsync(site.Id, more.Id))).Orders);
        Assert.Equal("site_in_use", await CodeAsync(() => app.SitesAsync(admin, async s => { await s.DeleteAsync(site.Id); return 0; })));

        async Task<Contracts.Documents.DocumentDto> MoreAsync(decimal? discount)
        {
            var input = await app.InputAsync(admin, Contracts.Sales.SalesDocuments.Order, order.ContactId!.Value, Line("Fliesen", 5m, 30m));
            var made = await app.DocsAsync(admin, d => d.CreateAsync(Contracts.Sales.SalesDocuments.Order, input with { DiscountPercent = discount ?? 0m }));
            return await app.ActAsync(admin, made, Contracts.Sales.OrderActions.Confirm);
        }
    }

    [DatabaseFact]
    public async Task Two_people_add_one_order_to_two_sites_and_one_gets_it()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var order = await app.OrderAsync(admin, null, Line("Putz", 1m, 10m));
        var input = await app.SitesAsync(admin, s => s.FromOrderAsync(order.Id));
        var codes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CodeAsync(() => app.SitesAsync(admin, s => s.SaveAsync(input)))));
        Assert.Single(codes, c => c is null);
        Assert.Equal(3, codes.Count(c => c == "order_taken"));
        Assert.Single((await app.SitesAsync(admin, s => s.ListAsync(ListRequest.Default))).Items);
    }

    [DatabaseFact]
    public async Task The_acceptance_has_a_day_and_the_list_says_what_comes_next()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var bare = await app.SitesAsync(admin, s => s.SaveAsync(new SiteInput { Name = "Garage" }));
        Assert.Equal((SiteStatus.Planned, SiteStep.AddOrder, "BV-2026-001"), (bare.Status, bare.NextStep, bare.Number));
        var (site, order) = await app.SiteAsync(admin, null);
        Assert.Equal(SiteStep.Measure, site.NextStep);
        await app.MeasureAsync(admin, site, order, Today, "10");
        Assert.Equal(SiteStep.BillProgress, (await app.NowAsync(admin, site)).NextStep);

        // who may not see invoices hears of none
        var viewer = TestActors.Person(company, SiteModule.Read);
        var seen = await app.NowAsync(viewer, site);
        Assert.Equal((SiteStep.Measure, null, null), (seen.NextStep, seen.OrderNet, seen.BilledNet));

        Assert.Equal("date_required", await CodeAsync(() => app.SitesAsync(admin, s => s.SetStatusAsync(site.Id, SiteStatus.Accepted))));
        Assert.Equal("day", await CodeAsync(() => app.AcceptAsync(admin, site, Today.AddDays(1))));
        Assert.Equal("day", await CodeAsync(() => app.AcceptAsync(admin, site, new DateOnly(2026, 5, 31))));
        var accepted = await app.AcceptAsync(admin, site, Today);
        Assert.Equal((SiteStatus.Accepted, SiteStep.BillFinal, (DateOnly?)Today), (accepted.Status, accepted.NextStep, accepted.AcceptanceDate));
        var found = await app.SitesAsync(admin, s => s.ListAsync(new ListRequest { Filters = new Dictionary<string, string> { [SiteList.StatusFilter] = nameof(SiteStatus.Accepted) } }));
        Assert.Equal([site.Id], found.Items.Select(i => i.Id));
        Assert.Null((await app.SitesAsync(admin, s => s.SetStatusAsync(site.Id, SiteStatus.Running))).AcceptanceDate);
    }

    [DatabaseFact]
    public async Task The_price_of_extra_work_can_come_after_the_sheet_is_finished()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        var (site, _) = await app.SiteAsync(admin, null);
        var measurer = TestActors.Person(company, SiteModule.Read, SiteModule.Measure);

        // who may not see prices sets none and sees none
        var sheet = await app.ExtraAsync(measurer, site, Today, "Schutt entsorgt", "2,5", 48m);
        Assert.Null(Assert.Single((await app.SheetsAsync(admin, s => s.FindAsync(sheet.Id)))!.Lines).UnitPrice);
        var line = sheet.Lines[0].Id;
        Assert.Equal("forbidden", await CodeAsync(() => app.SheetsAsync(measurer, s => s.SetPriceAsync(sheet.Id, line, 48m))));
        Assert.Equal(48m, (await app.SheetsAsync(admin, s => s.SetPriceAsync(sheet.Id, line, 48m))).Lines[0].UnitPrice);
        Assert.Null((await app.SheetsAsync(measurer, s => s.FindAsync(sheet.Id)))!.Lines[0].UnitPrice);
        Assert.All((await app.SitesAsync(measurer, s => s.ProgressAsync(site.Id))).Extras, e => Assert.Null(e.UnitPrice));
    }
}
