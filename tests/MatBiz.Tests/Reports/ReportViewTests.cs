using System.Text;
using MatBiz.Contracts;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Reports;
using MatBiz.Kernel.Hosting;
using MatBiz.Reports.Business;
using MatBiz.Reports.Data;
using MatBiz.Reports.Models;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Reports.ReportsFactory;

namespace MatBiz.Tests.Reports;

/// <summary>The stored views: what they show, what their file says, whose they are.</summary>
[Collection(ReportsCollection.Name)]
public sealed class ReportViewTests(ReportsFactory app)
{
    private static readonly string[] Managing = [.. Viewer, "reports.export", "reports.manage"];

    [DatabaseFact]
    public async Task A_view_groups_revenue_by_tax_case_and_its_csv_has_the_same_rows()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin, "Hotel");
        await app.InvoiceOnAsync(admin, contact, Today, d => d with { DiscountPercent = 10m, ExemptionReason = "Steuerfrei nach \u00a7 4 Nr. 8 UStG" }, Line("Box", 1m, 100m), Line("Buch", 1m, 50m, rate: "reduced"), Line("Geb\u00fchr", 1m, 10m) with { TaxCase = "exempt" });
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2025, 3, 1), 45m);
        await app.DispatchAsync();
        var view = await app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput
        {
            Name = " Umsatz/Steuer ", Definition = new ViewDefinition { GroupBy = ReportGroups.TaxCase, Period = "thisYear", Compare = ReportCompares.LastYear, Display = ReportDisplays.Ring },
        }));
        Assert.Equal(("Umsatz/Steuer", "Umsatz netto nach Steuerfall \u00b7 Dieses Gesch\u00e4ftsjahr", true, true, false), (view.Name, view.Summary, view.Mine, view.MayEdit, view.Shared));

        var result = await app.ViewsAsync(admin, v => v.RunAsync(view.Id));
        Assert.Equal([90m, 45m, 9m], result.Rows.Select(r => r.Value));
        Assert.Equal((144m, 45m), (result.Total!.Value, result.Total.Compared));
        Assert.Equal([45m, 0m, 0m], result.Rows.Select(r => r.Compared));
        Assert.Equal([1m, null, null], result.Rows.Select(r => r.Change));
        Assert.EndsWith("19\u00a0%", result.Rows[0].Name, StringComparison.Ordinal);
        Assert.Equal((ChartType.Ring, 3), (result.Chart!.Type, result.Chart.Labels.Count));

        var (name, content) = await app.ViewsAsync(admin, v => v.CsvAsync(view.Id));
        Assert.Equal("Umsatz-Steuer.csv", name);
        var lines = Encoding.UTF8.GetString(content).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Steuerfall;Umsatz netto;Vorjahr;\u00c4nderung in %", lines[0]);
        Assert.Equal(result.Rows.Select(r => r.Name + ";" + Number(r.Value) + ";" + Number(r.Compared)), lines.Skip(1).Select(l => l[..l.LastIndexOf(';')]));

        static string Number(decimal? value) => value!.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
    }

    [DatabaseFact]
    public async Task A_view_by_customer_with_filters_and_the_way_to_its_single_values()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var box = await app.ItemAsync(admin, "Regalbox", 100m);
        var (hotel, cafe) = (await app.CustomerAsync(admin, "Hotel"), await app.CustomerAsync(admin, "Cafe"));
        await app.InvoiceOnAsync(admin, hotel, Today, null, Line("Regalbox", 3m, 100m) with { ItemId = box.Id, ItemNumber = box.Number }, Line("Fahrt", 1m, 30m));
        await app.InvoiceOnAsync(admin, cafe, Today, null, Line("Regalbox", 1m, 100m) with { ItemId = box.Id, ItemNumber = box.Number });
        await app.DispatchAsync();

        var byContact = new ViewDefinition { GroupBy = ReportGroups.Contact, Period = "thisMonth", Compare = ReportCompares.None };
        var all = await app.ViewsAsync(admin, v => v.RunAsync(byContact));
        Assert.Equal([("Hotel", 330m, 0.767m), ("Cafe", 100m, 0.233m)], all.Rows.Select(r => (r.Name, r.Value!.Value, r.Share!.Value)));
        Assert.Equal(["name", "value", "share"], all.Columns.Select(c => c.Key));
        var boxes = await app.ViewsAsync(admin, v => v.RunAsync(byContact with { ItemId = box.Id }));
        Assert.Equal([300m, 100m], boxes.Rows.Select(r => r.Value));
        Assert.Equal(430m, (await app.ViewsAsync(admin, v => v.RunAsync(byContact with { TaxCase = "taxable" }))).Total!.Value);
        Assert.Empty((await app.ViewsAsync(admin, v => v.RunAsync(byContact with { TaxCase = "export" }))).Rows);
        var items = await app.ViewsAsync(admin, v => v.RunAsync(byContact with { GroupBy = ReportGroups.Item, ContactId = hotel }));
        Assert.Equal([(box.Number + " \u00b7 Regalbox", 300m), ("Ohne Artikel", 30m)], items.Rows.Select(r => (r.Name, r.Value!.Value)));

        // every value leads to exactly the single values it adds up
        foreach (var row in all.Rows.Concat(boxes.Rows).Concat(items.Rows).Append(all.Total!).Append(items.Total!))
        {
            var facts = await app.ReportAsync(admin, r => r.FactsAsync(new Contracts.Lists.ListRequest { Filters = row.Facts! }));
            Assert.Equal(row.Value, facts.Items.Sum(f => f.Amount));
        }

        // counting invoices: one each, however many lines
        var count = await app.ViewsAsync(admin, v => v.RunAsync(byContact with { Measure = ReportMeasures.Invoices }));
        Assert.Equal((true, 2m), (count.IsCount, count.Total!.Value));
        Assert.All(count.Rows, r => Assert.Equal(1m, r.Value));
    }

    [DatabaseFact]
    public async Task The_smallest_of_many_rows_stand_together_and_nothing_is_lost()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.AddAsync(company, [.. Enumerable.Range(1, 230).Select(i => Revenue(Today, i, Guid.CreateVersion7(), "Kunde " + i))]);
        var view = await app.ViewsAsync(admin, v => v.RunAsync(new ViewDefinition { GroupBy = ReportGroups.Contact, Period = "thisYear", Compare = ReportCompares.LastYear }));
        Assert.Equal((ReportViewService.MaxRows + 1, 230m, "\u00dcbrige", 465m), (view.Rows.Count, view.Rows[0].Value, view.Rows[^1].Name, view.Rows[^1].Value));
        Assert.Equal(230m * 231m / 2m, view.Total!.Value);
        Assert.Equal((ReportViewService.ChartRows + 1, view.Total.Value), (view.Chart!.Labels.Count, view.Chart.Series[0].Values.Sum()));
    }

    [DatabaseFact]
    public async Task A_ring_draws_no_value_below_zero_and_the_period_before_can_be_compared()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (a, b) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await app.AddAsync(company, Revenue(Today, 100m, a, "A"), Revenue(Today, -5m, b, "B"), Revenue(new(2026, 5, 15), 40m, a, "A"), Revenue(new(2026, 5, 16), 9m, a, "A"));
        var ring = new ViewDefinition { GroupBy = ReportGroups.Contact, Period = "thisMonth", Compare = ReportCompares.Previous, Display = ReportDisplays.Ring };
        var result = await app.ViewsAsync(admin, v => v.RunAsync(ring));
        Assert.Null(result.Chart);
        Assert.Equal((95m, 40m), (result.Total!.Value, result.Total.Compared));
        var bars = (await app.ViewsAsync(admin, v => v.RunAsync(ring with { Display = ReportDisplays.Bar }))).Chart!;
        Assert.Equal([false, true], bars.Series.Select(s => s.IsComparison));
        Assert.Null((await app.ViewsAsync(admin, v => v.RunAsync(ring with { Display = ReportDisplays.Table }))).Chart);
    }

    [DatabaseFact]
    public async Task A_private_view_is_invisible_to_others()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var other = TestActors.Person(company, Managing);
        var mine = await app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = "Meine" }));
        Assert.Empty(await app.ViewsAsync(other, v => v.ListAsync()));
        Assert.Null(await app.ViewsAsync(other, v => v.GetAsync(mine.Id)));
        Assert.Equal("not_found", await CodeAsync(() => app.ViewsAsync(other, v => v.RunAsync(mine.Id))));
        Assert.Equal("not_found", await CodeAsync(() => app.ViewsAsync(other, v => v.CsvAsync(mine.Id))));
        Assert.Equal("not_found", await CodeAsync(() => app.ViewsAsync(other, v => v.SaveAsync(new ViewInput { Name = "Gekapert" }, mine.Id))));
        Assert.Equal("not_found", await CodeAsync(() => app.ViewsAsync(other, async v =>
        {
            await v.DeleteAsync(mine.Id);
            return true;
        })));

        // two people may call their own views the same
        await app.ViewsAsync(other, v => v.SaveAsync(new ViewInput { Name = "Meine" }));
        Assert.Equal("name_taken", await CodeAsync(() => app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = " MEINE " }))));

        // shared, everyone sees it; whoever manages changes it, but only its owner takes it back
        var shared = await app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = "F\u00fcr alle", Shared = true, Revision = mine.Revision }, mine.Id));
        var reader = TestActors.Person(company, Viewer);
        Assert.Equal((false, false, true), (await app.ViewsAsync(reader, v => v.ListAsync())).Single(v => v.Id == mine.Id) is var seen ? (seen.Mine, seen.MayEdit, seen.Shared) : default);
        Assert.Equal("forbidden", await CodeAsync(() => app.ViewsAsync(reader, v => v.SaveAsync(new ViewInput { Name = "Anders", Shared = true }, mine.Id))));
        Assert.Equal("forbidden", await CodeAsync(() => app.ViewsAsync(reader, v => v.SaveAsync(new ViewInput { Name = "Neu", Shared = true }))));
        Assert.Equal("only_owner", await CodeAsync(() => app.ViewsAsync(other, v => v.SaveAsync(new ViewInput { Name = "Anders" }, mine.Id))));
        Assert.Equal("Anders", (await app.ViewsAsync(other, v => v.SaveAsync(new ViewInput { Name = "Anders", Shared = true, Revision = shared.Revision }, mine.Id))).Name);
        await Assert.ThrowsAsync<BizConflictException>(() => app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = "Zu sp\u00e4t", Revision = shared.Revision }, mine.Id)));
        await app.ViewsAsync(admin, async v =>
        {
            await v.DeleteAsync(mine.Id);
            return true;
        });
        Assert.Null(await app.ViewsAsync(admin, v => v.GetAsync(mine.Id)));
    }

    [DatabaseFact]
    public async Task A_shared_view_shows_nobody_more_than_its_figure_does()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.AddAsync(company, Revenue(Today, 100m, Guid.CreateVersion7(), "Geheim GmbH"));
        Task<ViewDto> SharedAsync(string name, ViewDefinition definition) => app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = name, Shared = true, Definition = definition }));
        var months = await SharedAsync("Monate", new ViewDefinition());
        var customers = await SharedAsync("Kunden", new ViewDefinition { GroupBy = ReportGroups.Contact });
        var orders = await SharedAsync("Auftr\u00e4ge", new ViewDefinition { Measure = ReportMeasures.Orders });

        // reads invoices, but neither contacts nor orders
        var clerk = TestActors.Person(company, "reports.read", "reports.export", "invoicing.read");
        Assert.Equal([months.Id], (await app.ViewsAsync(clerk, v => v.ListAsync())).Select(v => v.Id));
        Assert.Equal(100m, (await app.ViewsAsync(clerk, v => v.RunAsync(months.Id))).Total!.Value);
        foreach (var hidden in new[] { customers.Id, orders.Id })
        {
            Assert.Equal("not_found", await CodeAsync(() => app.ViewsAsync(clerk, v => v.RunAsync(hidden))));
            Assert.Equal("not_found", await CodeAsync(() => app.ViewsAsync(clerk, v => v.CsvAsync(hidden))));
        }

        Assert.Equal("forbidden", await CodeAsync(() => app.ViewsAsync(clerk, v => v.RunAsync(new ViewDefinition { GroupBy = ReportGroups.Contact }))));
        Assert.Equal("forbidden", await CodeAsync(() => app.ViewsAsync(clerk, v => v.RunAsync(new ViewDefinition { ContactId = Guid.NewGuid() }))));
        Assert.Equal("forbidden", await CodeAsync(() => app.ViewsAsync(clerk, v => v.RunAsync(new ViewDefinition { Measure = ReportMeasures.Orders }))));
    }

    [DatabaseFact]
    public async Task A_view_whose_figure_is_gone_says_so_and_can_be_changed()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var view = await app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = "Alt" }));
        var unreadable = await app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = "Kaputt" }));
        await StoreAsync(company, view.Id, """{"measure":"margin","groupBy":"month","period":"thisYear"}""");
        await StoreAsync(company, unreadable.Id, """{"measure":7,"groupBy":[]}""");

        var list = await app.ViewsAsync(admin, v => v.ListAsync());
        Assert.All(list, v => Assert.Equal("W\u00e4hle eine neue Kennzahl.", v.Summary));
        Assert.Equal(2, list.Count);
        Assert.Equal("measure_unknown", await CodeAsync(() => app.ViewsAsync(admin, v => v.RunAsync(view.Id))));

        using var client = app.ClientAs(admin);
        await client.AssertPageAsync("/reports");
        var page = await client.AssertPageAsync("/reports/Views/Run?id=" + view.Id);
        Assert.Contains("id=\"reports-view-error\"", page, StringComparison.Ordinal);
        Assert.Contains("id=\"reports-view-edit\"", page, StringComparison.Ordinal);
        var form = await client.AssertPageAsync("/reports/Views/Edit?id=" + unreadable.Id);
        Assert.Contains("W\u00e4hle eine Kennzahl, die bisherige gibt es nicht mehr.", System.Net.WebUtility.HtmlDecode(form), StringComparison.Ordinal);
        Assert.Equal("Umsatz netto nach Monat \u00b7 Letzte 12 Monate", (await app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = "Neu" }, unreadable.Id))).Summary);
    }

    [DatabaseFact]
    public async Task What_does_not_go_together_is_refused_with_a_code()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        Task<string?> RefusedAsync(ViewDefinition definition) => CodeAsync(() => app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = "X", Definition = definition })));
        Assert.Equal("measure_unknown", await RefusedAsync(new ViewDefinition { Measure = "margin" }));
        Assert.Equal("group_invalid", await RefusedAsync(new ViewDefinition { Measure = ReportMeasures.Payments, GroupBy = ReportGroups.Item }));
        Assert.Equal("group_invalid", await RefusedAsync(new ViewDefinition { Measure = ReportMeasures.Average }));
        Assert.Equal("group_invalid", await RefusedAsync(new ViewDefinition { GroupBy = "margin" }));
        Assert.Equal("filter_invalid", await RefusedAsync(new ViewDefinition { Measure = ReportMeasures.Payments, ItemId = Guid.NewGuid() }));
        Assert.Equal("compare_invalid", await RefusedAsync(new ViewDefinition { Compare = ReportCompares.Previous }));
        Assert.Equal("display_invalid", await RefusedAsync(new ViewDefinition { Display = ReportDisplays.Ring }));
        Assert.Equal("display_invalid", await RefusedAsync(new ViewDefinition { GroupBy = ReportGroups.Contact, Display = ReportDisplays.Line }));
        Assert.Equal("period_invalid", await RefusedAsync(new ViewDefinition { Period = "nextYear" }));
        Assert.Equal("period_invalid", await RefusedAsync(new ViewDefinition { Period = ReportPeriods.Fixed, From = Today }));
        Assert.Equal("too_many_points", await RefusedAsync(new ViewDefinition { Period = ReportPeriods.Fixed, From = new(1950, 1, 1), To = Today }));
        Assert.Equal("required", await CodeAsync(() => app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = "  " }))));
        Assert.Equal("too_long", await CodeAsync(() => app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = new string('x', 101) }))));
        Assert.Empty(await app.ViewsAsync(admin, v => v.ListAsync()));
    }

    private Task StoreAsync(long company, Guid id, string definition) => app.AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<ReportsDbContext>().Set<View>().Where(v => v.AppId == id).ExecuteUpdateAsync(s => s.SetProperty(v => v.Definition, definition)));
}
