using MatBiz.Contracts.Home;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Reports;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Reports;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Reports;
using MatBiz.Reports.Business;
using MatBiz.Tests.Support;
using MatBiz.Web.Areas.Reports;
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
        Assert.Equal([ReportMeasures.Revenue, ReportMeasures.Orders, ReportMeasures.Payments, ReportMeasures.Expense, ReportMeasures.Invoices, ReportMeasures.Average], summary.Figures.Select(f => f.Measure));
        Assert.Equal([5000m, 0m, 3570m, 0m, 4m, 1666.67m], summary.Figures.Select(f => f.Value));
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
        Assert.Equal([(500m, 1m, 1), (-500m, 0m, 0), (0m, 1m, 1)], new[] { may, june, year }.Select(s => (Of(s, ReportMeasures.Revenue), Of(s, ReportMeasures.Invoices), s.CancelledInvoices)));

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

        // a credit note over a part cancels nothing: the average is over the one invoice, as it was made out
        Assert.Equal(500m, await app.ValueAsync(admin, ReportMeasures.Average));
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
    public async Task What_is_dated_ahead_is_in_the_figure_and_not_in_its_change()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.AddAsync(
            company, Revenue(new(2025, 6, 10), 100m), Revenue(new(2025, 6, 30), 900m), Revenue(new(2026, 5, 10), 50m), Revenue(new(2026, 6, 10), 100m), Revenue(new(2026, 6, 30), 900m), Revenue(new(2026, 8, 20), 40m));

        // on 15 June: as much as a year ago, twice as much as in May; the invoice of the 30th is in the month it is dated in
        var june = (await app.ReportAsync(admin, r => r.SummaryAsync(Month))).Figures;
        Assert.Equal((1000m, 50m, 100m), (june[0].Value, june[0].Previous, june[0].LastYear));
        Assert.Equal((1m, 0m), (june[0].PreviousChange, june[0].LastYearChange));
        var count = june.Single(f => f.Measure == ReportMeasures.Invoices);
        Assert.Equal((2m, 0m, 0m), (count.Value, count.PreviousChange, count.LastYearChange));
        var average = june.Single(f => f.Measure == ReportMeasures.Average);
        Assert.Equal((500m, 1m, 0m), (average.Value, average.PreviousChange, average.LastYearChange));
        var tile = (await TilesAsync(admin)).Single(t => t.Id == "reports.revenue").Kpi!;
        Assert.Equal((1000m, 1m), (tile.RawValue, tile.RawDelta));

        // the same in a view, in its rows and in its total
        var months = await app.ViewsAsync(admin, v => v.RunAsync(new ViewDefinition { Period = "thisYear" }));
        Assert.Equal((1000m, 100m, 0m, true), (months.Rows[5].Value, months.Rows[5].Compared, months.Rows[5].Change, months.Rows[5].Runs));
        Assert.Equal((40m, null, null), (months.Rows[7].Value, months.Rows[7].Compared, months.Rows[7].Change));
        Assert.Equal((1090m, 100m, 0.5m), (months.Total!.Value, months.Total.Compared, months.Total.Change));
        foreach (var group in new[] { ReportGroups.Contact, ReportGroups.TaxCase })
        {
            var view = await app.ViewsAsync(admin, v => v.RunAsync(new ViewDefinition { GroupBy = group, Period = "thisYear", Compare = ReportCompares.LastYear }));
            Assert.Equal((1090m, 100m, 0.5m), view.Rows.Single() is var row ? (row.Value, row.Compared, row.Change) : default);
            Assert.Equal((1090m, 100m, 0.5m), (view.Total!.Value, view.Total.Compared, view.Total.Change));
        }

        // a month that is over is compared whole
        var last = await app.ReportAsync(admin, r => r.SummaryAsync(new PeriodInput { Day = new DateOnly(2025, 7, 1) }));
        Assert.Equal((0m, 1000m, -1m), (last.Figures[0].Value, last.Figures[0].Previous, last.Figures[0].PreviousChange));
    }

    [DatabaseFact]
    public async Task What_was_taken_back_before_its_own_day_waits_for_it_in_what_is_compared_with_too()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.AddAsync(
            company,
            Revenue(new(2026, 5, 10), 1000m), Revenue(new(2026, 5, 30), 1000m), Back(new(2026, 5, 12), new(2026, 5, 30), 1000m),
            Revenue(new(2025, 6, 10), 1000m), Revenue(new(2025, 6, 30), 1000m), Back(new(2025, 6, 12), new(2025, 6, 30), 1000m),
            Revenue(new(2026, 6, 10), 1000m),
            Revenue(new(2026, 6, 30), 500m), Back(new(2026, 4, 20), new(2026, 6, 30), 500m),
            Revenue(new(2025, 6, 30), 500m), Back(new(2025, 4, 20), new(2025, 6, 30), 500m));

        // on 15 June: what was taken back of the 30th of May, or of the 30th of June a year ago, is no more in the first half of that month than the document itself
        var june = (await app.ReportAsync(admin, r => r.SummaryAsync(Month))).Figures[0];
        Assert.Equal((1500m, 1000m, 0m, 1000m, 0m), (june.Value, june.Previous, june.PreviousChange, june.LastYear, june.LastYearChange));
        Assert.Equal(0m, (await TilesAsync(admin)).Single(t => t.Id == "reports.revenue").Kpi!.RawDelta);

        // the year, however it is cut: 2,000 by today against 1,000; taken back in April of the 30th of June waits as well
        var year = (await app.ReportAsync(admin, r => r.SummaryAsync(Year))).Figures[0];
        Assert.Equal((2000m, 1000m, 1m), (year.Value, year.LastYear, year.LastYearChange));
        foreach (var group in new[] { ReportGroups.Month, ReportGroups.Quarter, ReportGroups.Contact, ReportGroups.TaxCase })
        {
            var view = await app.ViewsAsync(admin, v => v.RunAsync(new ViewDefinition { GroupBy = group, Period = "thisYear", Compare = ReportCompares.LastYear }));
            Assert.Equal((2000m, 1000m, 1m), (view.Total!.Value, view.Total.Compared, view.Total.Change));
            Assert.Equal((2000m, 1000m), (view.Rows.Sum(r => r.Value), view.Rows.Sum(r => r.Compared)));
        }

        // a period that is over is compared as it is, with everything dated in it
        var may = (await app.ReportAsync(admin, r => r.SummaryAsync(new PeriodInput { Day = new DateOnly(2026, 5, 1) }))).Figures[0];
        Assert.Equal((1000m, -500m), (may.Value, may.Previous));
        var july = (await app.ReportAsync(admin, r => r.SummaryAsync(new PeriodInput { Day = new DateOnly(2025, 7, 1) }))).Figures[0];
        Assert.Equal((0m, 1500m, -1m), (july.Value, july.Previous, july.PreviousChange));

        static MatBiz.Reports.Models.Fact Back(DateOnly day, DateOnly original, decimal amount)
        {
            var fact = Revenue(day, -amount);
            (fact.DocumentType, fact.ComparedFrom, fact.Documents, fact.Stands) = (Contracts.Invoicing.InvoicingDocuments.CreditNote, original, 0, false);
            return fact;
        }
    }

    [DatabaseFact]
    public async Task A_customer_has_the_name_it_has_now_also_when_an_older_order_is_invoiced()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, "Alt GmbH");
        var input = await app.InputAsync(admin, SalesDocuments.Order, contact, Line("Regalbox", 1m, 100m));
        var order = await app.ActAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(SalesDocuments.Order, input with { DocumentDate = new DateOnly(2026, 5, 10) })), OrderActions.Confirm);
        await app.RenameAsync(admin, contact, "Neu GmbH");
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 6, 5), 50m);
        var invoice = await app.IssueAsync(admin, await app.PartAsync(admin, order));
        Assert.Equal((contact, "Alt GmbH", Today), (invoice.ContactId, invoice.Contact!.Name, invoice.DocumentDate));
        await app.DispatchAsync();

        Assert.Equal(("Neu GmbH", 150m), (await app.ReportAsync(admin, r => r.TopContactsAsync(Year))).Single() is var top ? (top.Name, top.Amount) : default);
        var view = await app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = "Kunden", Definition = new ViewDefinition { GroupBy = ReportGroups.Contact, Period = "thisYear" } }));
        Assert.Equal("Neu GmbH", (await app.ViewsAsync(admin, v => v.RunAsync(view.Id))).Rows.Single().Name);
        Assert.Contains("Neu GmbH", System.Text.Encoding.UTF8.GetString((await app.ViewsAsync(admin, v => v.CsvAsync(view.Id))).Content), StringComparison.Ordinal);
        var chosen = await app.ReportAsync(admin, r => r.FactsDefinitionAsync(new Dictionary<string, string> { ["contact"] = contact.ToString("D") }));
        Assert.Equal("Neu GmbH", chosen.Filters.Single(f => f.Name == "contact").Options.Single(o => o.Value == contact.ToString("D")).Label);

        // the single values still say what stands on the paper
        Assert.Equal(["Alt GmbH", "Alt GmbH", "Neu GmbH"], (await app.FactsAsync(company)).Select(f => f.ContactName!).Order(StringComparer.Ordinal));

        // one that is gone is called as its newest document says
        await app.ForgetAsync(admin, contact);
        Assert.Equal("Alt GmbH", (await app.ReportAsync(admin, r => r.TopContactsAsync(Year))).Single().Name);
    }

    [DatabaseFact]
    public async Task What_is_dated_ahead_stands_in_every_chart()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.AddAsync(company, Revenue(new(2026, 6, 10), 100m), Revenue(new(2026, 6, 30), 900m), Revenue(new(2026, 8, 20), 40m));

        // day by day: nothing on the 16th to the 29th, then the 30th; the chart adds up to the figure above it
        var june = await app.ReportAsync(admin, r => r.SeriesAsync(ReportMeasures.Revenue, Month));
        Assert.Equal((null, 900m), (june.Points[20].Value, june.Points[29].Value));
        var days = ReportView.Chart(june).Series[0];
        Assert.Equal((30, 1000m, 0m, "\u2013"), (days.Values.Count, days.Values.Sum(), days.Values[20], days.Texts[20]));
        Assert.Equal(1000m, (await app.ReportAsync(admin, r => r.FactsAsync(new ListRequest { Filters = new Dictionary<string, string> { ["period"] = "2026-06-01..2026-06-30" } }))).Items.Sum(f => f.Amount));

        // month by month: July has nothing yet, August has something, and after it there is nothing to draw
        var view = await app.ViewsAsync(admin, v => v.RunAsync(new ViewDefinition { Period = "thisYear", Display = ReportDisplays.Bar }));
        Assert.Equal((null, 40m, null), (view.Rows[6].Value, view.Rows[7].Value, view.Rows[8].Value));
        var tile = (await TilesAsync(admin)).Single(t => t.Id == "reports.revenueByMonth");
        foreach (var chart in new[] { view.Chart!, tile.Chart! })
        {
            var drawn = chart.Series[0];
            Assert.Equal((12, 8, 1040m, "\u2013"), (chart.Labels.Count, drawn.Values.Count, drawn.Values.Sum(), drawn.Texts[6]));
        }
    }

    [DatabaseFact]
    public async Task The_newest_name_comes_from_the_newest_invoice_or_order_not_from_what_belongs_to_an_old_one()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (contact, item, payer) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        MatBiz.Reports.Models.Fact Named(DateOnly day, decimal amount, string name, FactKind kind = FactKind.Revenue)
        {
            var fact = Revenue(day, amount, contact, name + " GmbH", item, name + "box");
            (fact.Kind, fact.ItemNumber) = (kind, name);
            return fact;
        }

        var credit = Named(new(2026, 6, 10), -10m, "Alt");
        (credit.DocumentType, credit.Documents, credit.Stands) = (Contracts.Invoicing.InvoicingDocuments.CreditNote, 0, false);
        var payment = Named(new(2026, 6, 12), 119m, "Alt", FactKind.Payment);
        (payment.ItemAppId, payment.ItemNumber, payment.ItemName) = (null, null, null);
        var cancelled = Named(new(2026, 6, 14), -70m, "Alt", FactKind.OrderIntake);
        cancelled.Step = MatBiz.Reports.Models.Fact.TakenBack;
        var paid = Revenue(new(2026, 6, 14), 20m, payer, "Nur Zahler");
        paid.Kind = FactKind.Payment;

        // what a supplier calls it on its paper is no name of what was sold; only of something nobody ever sold (W-04)
        var bought = Named(new(2026, 6, 15), 50m, "Lieferant", FactKind.Expense);
        bought.ContactName = "Neu GmbH";
        var office = Guid.CreateVersion7();
        var never = Revenue(new(2026, 6, 13), 30m, Guid.CreateVersion7(), "Papier AG", office, "Druckerpapier");
        (never.Kind, never.ItemNumber) = (FactKind.Expense, "P-1");
        await app.AddAsync(company, Named(new(2026, 5, 1), 100m, "Alt"), Named(new(2026, 6, 1), 200m, "Neu"), credit, payment, cancelled, paid, bought, never);

        Assert.Equal("Neu GmbH", (await app.ReportAsync(admin, r => r.TopContactsAsync(Year))).Single().Name);
        Assert.Equal(("Neubox", "Neu"), (await app.ReportAsync(admin, r => r.TopItemsAsync(Year))).Single() is var top ? (top.Name, top.Number) : default);
        var view = await app.ViewsAsync(admin, v => v.RunAsync(new ViewDefinition { GroupBy = ReportGroups.Item, Period = "thisYear" }));
        Assert.Equal("Neu \u00b7 Neubox", view.Rows.Single().Name);
        var expense = await app.ViewsAsync(admin, v => v.RunAsync(new ViewDefinition { Measure = ReportMeasures.Expense, GroupBy = ReportGroups.Item, Period = "thisYear" }));
        Assert.Equal(["Neu \u00b7 Neubox", "P-1 \u00b7 Druckerpapier"], expense.Rows.Select(r => r.Name).Order(StringComparer.Ordinal));

        // who has nothing but a payment is called as it says
        Assert.Equal("Nur Zahler", await app.ReportAsync(admin, r => r.ContactNameAsync(payer)));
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
        Assert.Equal([0m, 0m, 0m, 0m, 0m, null], summary.Figures.Select(f => f.Value));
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

    private async Task<IReadOnlyList<TileDto>> TilesAsync(BizActor actor) => (await app.AsAsync(actor, sp => sp.GetRequiredService<IHome>().LoadAsync(HomePeriod.Month))).Tiles;

    private static decimal Of(SummaryDto summary, string measure) => summary.Figures.Single(f => f.Measure == measure).Value!.Value;
}
