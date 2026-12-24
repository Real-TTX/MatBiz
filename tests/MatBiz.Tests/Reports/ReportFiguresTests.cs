using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Reports;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Reports;
using MatBiz.Reports;
using MatBiz.Reports.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Reports.ReportsFactory;

namespace MatBiz.Tests.Reports;

/// <summary>The figures against the real invoices, orders and payments: what is added up, on which day, and with what it is compared.</summary>
[Collection(ReportsCollection.Name)]
public sealed class ReportFiguresTests(ReportsFactory app)
{
    private static readonly PeriodInput Month = new() { Kind = PeriodKind.Month };

    [DatabaseFact]
    public async Task Revenue_payments_and_the_best_customers_of_a_year()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var big = await app.CustomerAsync(admin, "Gro\u00dfkunde Nord");
        var small = await app.CustomerAsync(admin, "Kleinkunde S\u00fcd");
        var first = await app.InvoiceOnAsync(admin, big, Today, 3000m);
        await app.InvoiceOnAsync(admin, big, Today, 1000m);
        var cancelled = await app.InvoiceOnAsync(admin, small, Today, 500m);
        await app.CancelAsync(admin, cancelled.Id);
        await app.InvoiceOnAsync(admin, small, Today, 1000m);
        await app.PayAsync(admin, first.Id, 3570m, Today);
        await app.DispatchAsync();

        var summary = await app.ReportAsync(admin, r => r.SummaryAsync(Year));
        Assert.Equal([ReportMeasures.Revenue, ReportMeasures.Orders, ReportMeasures.Payments, ReportMeasures.Invoices, ReportMeasures.Average], summary.Figures.Select(f => f.Measure));
        Assert.Equal([5000m, 0m, 3570m, 4m, 1666.67m], summary.Figures.Select(f => f.Value));
        Assert.Equal((1, 0, "EUR", "2026"), (summary.CancelledInvoices, summary.LeftOut, summary.Currency, summary.Period.Name));

        // nothing a year earlier: no change is made up
        Assert.All(summary.Figures, f => Assert.Equal((null, null), (f.PreviousChange, f.LastYearChange)));
        var top = await app.ReportAsync(admin, r => r.TopContactsAsync(Year));
        Assert.Equal([("Gro\u00dfkunde Nord", 4000m, 0.8m), ("Kleinkunde S\u00fcd", 1000m, 0.2m)], top.Select(t => (t.Name, t.Amount, t.Share!.Value)));
        Assert.Equal([5000m, 5000m], new[] { top.Sum(t => t.Amount), (await app.ReportAsync(admin, r => r.SeriesAsync(ReportMeasures.Revenue, Year))).Points.Sum(p => p.Value ?? 0m) });
    }

    [DatabaseFact]
    public async Task A_cancelled_invoice_counts_on_its_day_and_its_credit_note_takes_it_back_on_its_own()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var invoice = await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin, "Hotel"), new DateOnly(2026, 5, 10), 500m);
        await app.CancelAsync(admin, invoice.Id);
        await app.DispatchAsync();

        var may = await app.ReportAsync(admin, r => r.SummaryAsync(new PeriodInput { Day = new DateOnly(2026, 5, 31) }));
        var june = await app.ReportAsync(admin, r => r.SummaryAsync(Month));
        var year = await app.ReportAsync(admin, r => r.SummaryAsync(Year));
        Assert.Equal([(500m, 1m, 0), (-500m, 0m, 1), (0m, 1m, 1)], new[] { may, june, year }.Select(s => (Of(s, ReportMeasures.Revenue), Of(s, ReportMeasures.Invoices), s.CancelledInvoices)));

        // one invoice, and it was cancelled: there is no average to speak of, and nobody divides by zero
        Assert.Null(year.Figures.Single(f => f.Measure == ReportMeasures.Average).Value);
        Assert.Empty(await app.ReportAsync(admin, r => r.TopContactsAsync(Year)));
    }

    [DatabaseFact]
    public async Task An_invoice_with_two_items_feeds_the_item_ranking()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var box = await app.ItemAsync(admin, "Regalbox", 100m);
        var cable = await app.ItemAsync(admin, "Kabel", 10m);
        var contact = await app.CustomerAsync(admin, "Hotel");
        var invoice = await app.InvoiceOnAsync(
            admin, contact, Today, d => d with { DiscountPercent = 10m }, Line("Regalbox", 3m, 100m) with { ItemId = box.Id, ItemNumber = box.Number }, Line("Kabel", 7m, 9.99m) with { ItemId = cable.Id, ItemNumber = cable.Number }, Line("Fahrt", 1m, 30m));
        await app.DispatchAsync();

        var top = await app.ReportAsync(admin, r => r.TopItemsAsync(Year));
        Assert.Equal([("Regalbox", box.Number, 270m, 3m), ("Kabel", cable.Number, 62.94m, 7m)], top.Select(t => (t.Name, t.Number!, t.Amount, t.Quantity!.Value)));

        // the line without an item is in the revenue, not in the list; the shares are of the whole
        Assert.Equal(invoice.Totals.Net, await app.ValueAsync(admin, ReportMeasures.Revenue));
        Assert.Equal(PeriodRules.Share(270m, invoice.Totals.Net), top[0].Share);
        Assert.Single(await app.ReportAsync(admin, r => r.TopItemsAsync(Year, 1)));

        // a new name of the item counts from the newest invoice on
        await app.InvoiceOnAsync(admin, contact, Today, null, Line("Regalbox Mark II", 1m, 5m) with { ItemId = box.Id, ItemNumber = box.Number });
        await app.DispatchAsync();
        Assert.Equal(("Regalbox Mark II", 275m), (await app.ReportAsync(admin, r => r.TopItemsAsync(Year)))[0] is var row ? (row.Name, row.Amount) : default);
    }

    [DatabaseFact]
    public async Task A_credit_note_lowers_revenue_and_ranking()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var box = await app.ItemAsync(admin, "Regalbox", 100m);
        var contact = await app.CustomerAsync(admin, "Hotel");
        var invoice = await app.InvoiceOnAsync(admin, contact, Today, null, Line("Regalbox", 3m, 100m) with { ItemId = box.Id, ItemNumber = box.Number }, Line("Einbau", 1m, 200m));
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m, 0m));
        await app.DispatchAsync();

        Assert.Equal((400m, 1m), (await app.ValueAsync(admin, ReportMeasures.Revenue), await app.ValueAsync(admin, ReportMeasures.Invoices)));
        Assert.Equal((200m, 2m), (await app.ReportAsync(admin, r => r.TopItemsAsync(Year))).Single() is var item ? (item.Amount, item.Quantity!.Value) : default);
        Assert.Equal((400m, 1m), (await app.ReportAsync(admin, r => r.TopContactsAsync(Year))).Single() is var row ? (row.Amount, row.Share!.Value) : default);

        // a credit note is no cancelled invoice: the average is over the one invoice
        Assert.Equal(400m, await app.ValueAsync(admin, ReportMeasures.Average));
    }

    [DatabaseFact]
    public async Task An_order_counts_with_its_discount_and_a_cancelled_one_counts_zero()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var kept = await app.OrderAsync(admin, d => d with { DiscountAmount = 25m }, Line("Regalbox", 3m, 100m), Line("Kabel", 1m, 33.33m, rate: "reduced"));
        var gone = await app.OrderAsync(admin, null, Line("Regalbox", 1m, 80m));
        await app.DispatchAsync();
        Assert.Equal(kept.Totals.Net + 80m, await app.ValueAsync(admin, ReportMeasures.Orders));

        await app.ActAsync(admin, gone, OrderActions.Cancel, "Doch nicht");
        await app.DispatchAsync();
        Assert.Equal(kept.Totals.Net, await app.ValueAsync(admin, ReportMeasures.Orders));
        Assert.Equal([80m, -80m], (await app.FactsAsync(company)).Where(f => f.DocumentAppId == gone.Id).Select(f => f.Amount));

        // an order is no revenue
        Assert.Equal(0m, await app.ValueAsync(admin, ReportMeasures.Revenue));
    }

    [DatabaseFact]
    public async Task Another_currency_is_never_added_up_but_said()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, "Hotel");
        await app.InvoiceOnAsync(admin, contact, Today, 100m);
        var dollars = await app.InvoiceOnAsync(admin, contact, Today, d => d with { Currency = "USD" }, Line("Export", 1m, 7000m), Line("Fracht", 1m, 5m));
        await app.DispatchAsync();

        var summary = await app.ReportAsync(admin, r => r.SummaryAsync(Year));
        Assert.Equal((100m, 1m, 1), (Of(summary, ReportMeasures.Revenue), Of(summary, ReportMeasures.Invoices), summary.LeftOut));
        Assert.Equal(100m, (await app.ReportAsync(admin, r => r.TopContactsAsync(Year))).Single().Amount);
        Assert.Equal(100m, (await app.ReportAsync(admin, r => r.SeriesAsync(ReportMeasures.Revenue, Year))).Points.Sum(p => p.Value ?? 0m));
        var view = await app.ViewsAsync(admin, v => v.RunAsync(new ViewDefinition { GroupBy = ReportGroups.Contact, Period = "thisYear" }));
        Assert.Equal((100m, 1), (view.Total!.Value, view.LeftOut));

        // the sentence on the page leads to them
        using var client = app.ClientAs(admin);
        var page = await client.TextAsync("/reports?period=year");
        Assert.Contains("1 Beleg in anderer W\u00e4hrung ist nicht enthalten.", page, StringComparison.Ordinal);
        var left = await app.ReportAsync(admin, r => r.FactsAsync(new ListRequest { Filters = new Dictionary<string, string> { ["currency"] = FactList.Other, ["period"] = "2026-01-01..2026-12-31" } }));
        Assert.Equal([(dollars.Id, "USD", 7000m), (dollars.Id, "USD", 5m)], left.Items.OrderByDescending(f => f.Amount).Select(f => (f.DocumentId, f.Currency, f.Amount)));
    }

    [DatabaseFact]
    public async Task A_running_month_is_compared_up_to_the_same_day()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.AddAsync(
            company, Revenue(new(2025, 6, 10), 100m), Revenue(new(2025, 6, 20), 900m), Revenue(new(2026, 5, 15), 50m), Revenue(new(2026, 5, 16), 500m), Revenue(new(2026, 6, 10), 120m), Revenue(new(2025, 1, 2), 5m));

        var june = await app.ReportAsync(admin, r => r.SummaryAsync(Month));
        var revenue = june.Figures[0];
        Assert.Equal((120m, 50m, 100m), (revenue.Value, revenue.Previous, revenue.LastYear));
        Assert.Equal((1.4m, 0.2m), (revenue.PreviousChange, revenue.LastYearChange));
        Assert.Equal((true, new DateOnly(2026, 5, 15), new DateOnly(2025, 6, 15)), (june.Period.Runs, june.PreviousTo, june.LastYearTo));

        // a month that is over is compared whole
        var may = (await app.ReportAsync(admin, r => r.SummaryAsync(new PeriodInput { Day = new DateOnly(2026, 5, 1) }))).Figures[0];
        Assert.Equal((550m, 0m, 0m), (may.Value, may.Previous, may.LastYear));

        // the year so far against the year before so far; the chart shows the months of last year whole
        Assert.Equal((670m, 105m), (await app.ReportAsync(admin, r => r.SummaryAsync(Year))).Figures[0] is var year ? (year.Value, year.LastYear) : default);
        var series = await app.ReportAsync(admin, r => r.SeriesAsync(ReportMeasures.Revenue, Year));
        Assert.Equal((12, "2026", "2025", PeriodGrain.Month), (series.Points.Count, series.Name, series.LastYearName, series.Grain));
        Assert.Equal((120m, 1000m, true), (series.Points[5].Value, series.Points[5].LastYear, series.Points[5].Runs));
        Assert.Equal((null, 0m, false), (series.Points[6].Value, series.Points[6].LastYear, series.Points[6].Runs));

        // a view adds up what it compares, so its rows and its total agree
        var view = await app.ViewsAsync(admin, v => v.RunAsync(new ViewDefinition { Period = "thisYear" }));
        Assert.Equal((670m, 105m, 100m), (view.Total!.Value, view.Total.Compared, view.Rows[5].Compared));
    }

    [DatabaseFact]
    public async Task A_fiscal_year_can_start_in_July()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.SetReportsAsync(company, ReportsModule.FiscalYearStartMonth, "7");
        await app.AddAsync(company, Revenue(new(2025, 6, 30), 1m), Revenue(new(2025, 7, 1), 10m), Revenue(new(2026, 4, 1), 100m), Revenue(new(2026, 6, 15), 1000m), Revenue(new(2024, 7, 1), 5m));

        var year = await app.ReportAsync(admin, r => r.SummaryAsync(Year));
        Assert.Equal((new DateOnly(2025, 7, 1), new DateOnly(2026, 6, 30), "2025/26"), (year.Period.From, year.Period.To, year.Period.Name));
        Assert.Equal((1110m, 5m), (Of(year, ReportMeasures.Revenue), year.Figures[0].LastYear));
        var quarter = await app.ReportAsync(admin, r => r.SummaryAsync(new PeriodInput { Kind = PeriodKind.Quarter }));
        Assert.Equal((1100m, "4. Quartal 2025/26"), (Of(quarter, ReportMeasures.Revenue), quarter.Period.Name));
        var series = await app.ReportAsync(admin, r => r.SeriesAsync(ReportMeasures.Revenue, Year));
        Assert.Equal((10m, 1000m, 5m), (series.Points[0].Value, series.Points[11].Value, series.Points[0].LastYear));
        Assert.Equal(("2025/26", "2024/25"), (series.Name, series.LastYearName));
        var quarters = await app.ViewsAsync(admin, v => v.RunAsync(new ViewDefinition { GroupBy = ReportGroups.Quarter, Period = "thisYear", Compare = ReportCompares.None }));
        Assert.Equal([10m, 0m, 0m, 1100m], quarters.Rows.Select(r => r.Value));
    }

    [DatabaseFact]
    public async Task Week_53_and_the_29th_of_February()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.AddAsync(
            company, Revenue(new(2020, 12, 27), 1m), Revenue(new(2020, 12, 28), 10m), Revenue(new(2021, 1, 3), 100m), Revenue(new(2021, 1, 4), 1000m), Revenue(new(2019, 12, 30), 7m), Revenue(new(2020, 1, 5), 8m),
            Revenue(new(2024, 2, 29), 29m), Revenue(new(2024, 2, 28), 28m), Revenue(new(2023, 2, 28), 5m), Revenue(new(2025, 2, 28), 6m));

        // week 53 of 2020 goes to the 3rd of January; 52 weeks before lies week 1 of 2020
        var week = await app.ReportAsync(admin, r => r.SummaryAsync(new PeriodInput { Kind = PeriodKind.Week, Day = new DateOnly(2021, 1, 1) }));
        Assert.Equal((110m, 1m, 15m, "KW 53 2020"), (Of(week, ReportMeasures.Revenue), week.Figures[0].Previous, week.Figures[0].LastYear, week.Period.Name));
        Assert.Equal((new DateOnly(2020, 12, 28), new DateOnly(2021, 1, 3), new DateOnly(2019, 12, 30)), (week.Period.From, week.Period.To, week.LastYearFrom));

        // February with 29 days beside one with 28, both ways
        var leap = await app.ReportAsync(admin, r => r.SeriesAsync(ReportMeasures.Revenue, new PeriodInput { Day = new DateOnly(2024, 2, 10) }));
        Assert.Equal((29, 29m, null), (leap.Points.Count, leap.Points[28].Value, leap.Points[28].LastYear));
        Assert.Equal((28m, 5m), (leap.Points[27].Value, leap.Points[27].LastYear));
        var after = await app.ReportAsync(admin, r => r.SummaryAsync(new PeriodInput { Day = new DateOnly(2025, 2, 10) }));
        Assert.Equal((6m, 57m), (after.Figures[0].Value, after.Figures[0].LastYear));
    }

    [DatabaseFact]
    public async Task An_empty_company_has_zeros_and_a_friendly_page()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var summary = await app.ReportAsync(admin, r => r.SummaryAsync(Year));
        Assert.Equal([0m, 0m, 0m, 0m, null], summary.Figures.Select(f => f.Value));
        Assert.All(summary.Figures, f => Assert.Equal((null, null), (f.PreviousChange, f.LastYearChange)));
        Assert.Equal((0, 0), (summary.LeftOut, summary.CancelledInvoices));
        Assert.Empty(await app.ReportAsync(admin, r => r.TopContactsAsync(Year)));
        Assert.Empty(await app.ReportAsync(admin, r => r.TopItemsAsync(Year)));
        Assert.All((await app.ReportAsync(admin, r => r.SeriesAsync(ReportMeasures.Revenue, Year))).Points, p => Assert.True(p.Value is null or 0m));
        foreach (var group in ReportGroups.All)
        {
            var view = await app.ViewsAsync(admin, v => v.RunAsync(new ViewDefinition { GroupBy = group, Period = "thisYear" }));
            Assert.Equal((0, null, null), (view.Rows.Count, view.Total, view.Chart));
        }

        Assert.Equal(new RebuildDto(0, 0), await app.ReportAsync(admin, r => r.RebuildAsync()));
        using var client = app.ClientAs(admin);
        var page = await client.AssertPageAsync("/reports");
        Assert.Contains("id=\"reports-empty\"", page, StringComparison.Ordinal);
        Assert.Contains("href=\"/invoicing/Invoices/Edit\"", page, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_refund_and_a_reversal_take_the_money_back()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin, "Hotel");
        var invoice = await app.InvoiceOnAsync(admin, contact, Today.AddDays(-30), 100m);
        var wrong = await app.PayAsync(admin, invoice.Id, 19m, Today.AddDays(-20));
        await app.PayAsync(admin, invoice.Id, 50m, Today);
        await app.DispatchAsync();
        Assert.Equal(69m, await app.ValueAsync(admin, ReportMeasures.Payments));

        await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Payments.Business.PaymentService>().ReverseAsync(wrong.Id, new Contracts.Payments.ReverseInput("Doppelt")));
        await app.DispatchAsync();
        Assert.Equal(50m, await app.ValueAsync(admin, ReportMeasures.Payments));
        var facts = await app.ReportAsync(admin, r => r.FactsAsync(new ListRequest { Filters = new Dictionary<string, string> { ["kind"] = nameof(FactKind.Payment) } }));
        Assert.Equal([-19m, 19m, 50m], facts.Items.Select(f => f.Amount).Order());
        Assert.All(facts.Items, f => Assert.Equal((contact, "Hotel"), (f.ContactId, f.ContactName)));

        // 80 € on account, 30 € of it given back: 50 + 80 - 30
        await app.AsAsync(admin, async sp =>
        {
            var payments = sp.GetRequiredService<MatBiz.Payments.Business.PaymentService>();
            var onAccount = await payments.RecordAsync(new Contracts.Payments.PaymentInput { Date = Today, Amount = 80m, ContactId = contact });
            return await payments.RefundAsync(new Contracts.Payments.RefundInput { PaymentId = onAccount.Id, Amount = 30m });
        });
        await app.DispatchAsync();
        Assert.Equal(100m, await app.ValueAsync(admin, ReportMeasures.Payments));
        Assert.Equal(0, (await app.ReportAsync(admin, r => r.RebuildAsync())).Changed);
    }

    [DatabaseFact]
    public async Task What_cannot_be_asked_is_refused_with_a_code()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        Assert.Equal("period_invalid", await CodeAsync(() => app.ReportAsync(admin, r => r.SummaryAsync(Between(Today, Today.AddDays(-1))))));
        Assert.Equal("period_invalid", await CodeAsync(() => app.ReportAsync(admin, r => r.SummaryAsync(new PeriodInput { Kind = PeriodKind.Custom, From = Today }))));
        Assert.Equal("period_invalid", await CodeAsync(() => app.ReportAsync(admin, r => r.SummaryAsync(new PeriodInput { Day = DateOnly.MaxValue }))));
        Assert.Equal("period_invalid", await CodeAsync(() => app.ReportAsync(admin, r => r.SummaryAsync(new PeriodInput { Kind = PeriodKind.Year, Day = DateOnly.MinValue }))));
        Assert.Equal("measure_unknown", await CodeAsync(() => app.ReportAsync(admin, r => r.SeriesAsync("margin", Year))));
        Assert.Equal("measure_unknown", await CodeAsync(() => app.ReportAsync(admin, r => r.SeriesAsync(ReportMeasures.Average, Year))));
        Assert.Equal("too_many_points", await CodeAsync(() => app.ReportAsync(admin, r => r.SeriesAsync(ReportMeasures.Revenue, Between(new(2020, 1, 1), Today), PeriodGrain.Day))));
    }

    private static decimal Of(SummaryDto summary, string measure) => summary.Figures.Single(f => f.Measure == measure).Value!.Value;
}
