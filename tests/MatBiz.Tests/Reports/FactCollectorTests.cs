using System.Globalization;
using System.Net;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Reports;
using MatBiz.Contracts.Sales;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Payments.Business;
using MatBiz.Reports;
using MatBiz.Reports.Business;
using MatBiz.Reports.Data;
using MatBiz.Reports.Models;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Reports.ReportsFactory;

namespace MatBiz.Tests.Reports;

/// <summary>How the single values come together: by events that come twice, late or beside a rebuild, and by reading everything anew.</summary>
[Collection(ReportsCollection.Name)]
public sealed class FactCollectorTests(ReportsFactory app)
{
    /// <summary>The events of the invoices that the module listens to.</summary>
    private static readonly string[] Heard = [InvoicingEvents.InvoiceIssued, InvoicingEvents.InvoiceCancelled, InvoicingEvents.CreditNoteIssued];

    [DatabaseFact]
    public async Task An_event_delivered_twice_counts_once()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin, "Hotel"), Today, null, Line("Box", 1m, 100m), Line("Kabel", 2m, 9.99m));
        await app.CancelAsync(admin, invoice.Id);
        await app.PayAsync(admin, (await app.InvoiceOnAsync(admin, invoice.ContactId!.Value, Today, 50m)).Id, 10m, Today);
        await app.DispatchAsync();
        var before = await app.FactsAsync(company);

        // the same events again, with the same id and with another one, the last one first
        var events = (await app.EventsAsync(company)).Where(e => Heard.Contains(e.Type)).ToList();
        Assert.Equal(4, events.Count);
        foreach (var (type, said) in Enumerable.Reverse(events))
        {
            var envelope = Envelope(type, said);
            await app.HandleAsync(company, envelope);
            await app.HandleAsync(company, envelope);
        }

        Assert.Equal(before.Select(f => f.Id), (await app.FactsAsync(company)).Select(f => f.Id));
        Assert.Equal((50m, 10m, 2m), (await app.ValueAsync(admin, ReportMeasures.Revenue), await app.ValueAsync(admin, ReportMeasures.Payments), await app.ValueAsync(admin, ReportMeasures.Invoices)));
    }

    [DatabaseFact]
    public async Task An_invoice_is_cancelled_whichever_way_it_was_taken_back()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, "Hotel");
        Task<DocumentDto> BoxesAsync(decimal count) => app.InvoiceOnAsync(admin, contact, Today, null, Line("Box", count, 100m));
        async Task CreditAsync(DocumentDto invoice, decimal count) => await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, count));
        await BoxesAsync(10m);
        await app.CancelAsync(admin, (await BoxesAsync(5m)).Id);
        await CreditAsync(await BoxesAsync(3m), 3m);
        var inParts = await BoxesAsync(4m);
        await CreditAsync(inParts, 1m);
        await CreditAsync(inParts, 3m);
        await CreditAsync(await BoxesAsync(2m), 1m);
        await app.DispatchAsync();
        var before = await app.FactsAsync(company);
        await CheckAsync();

        // read anew it is the same, and there was nothing to change
        Assert.Equal(0, (await app.ReportAsync(admin, r => r.RebuildAsync())).Changed);
        await ChangeAsync(company, db => db.Fact.ExecuteDeleteAsync());
        await app.ReportAsync(admin, r => r.RebuildAsync());
        Same(before, await app.FactsAsync(company));
        await CheckAsync();

        // five invoices, three of them cancelled; the average is over what the other two were made out for, 1,000 and 200, and the credit note over a part only lowers the revenue
        async Task CheckAsync()
        {
            var summary = await app.ReportAsync(admin, r => r.SummaryAsync(Year));
            Assert.Equal((1100m, 5m, 600m, 3), (Value(summary, ReportMeasures.Revenue), Value(summary, ReportMeasures.Invoices), Value(summary, ReportMeasures.Average), summary.CancelledInvoices));
            using var client = app.ClientAs(admin);
            var told = await client.GetJsonAsync<SummaryDto>(ReportsApi + "summary?period=year");
            Assert.Equal(summary.Figures.Select(f => f.Value), told.Figures.Select(f => f.Value));
            Assert.Equal(3, told.CancelledInvoices);
            var page = await client.TextAsync("/reports?period=year");
            Assert.Contains("data-figure-average>\u00d8 600,00\u00a0\u20ac<", page, StringComparison.Ordinal);
            Assert.Contains("data-figure-cancelled>3 storniert<", page, StringComparison.Ordinal);
            foreach (var (measure, value) in new[] { (ReportMeasures.Revenue, 1100m), (ReportMeasures.Invoices, 5m) })
            {
                var view = await app.ViewsAsync(admin, v => v.RunAsync(new ViewDefinition { Measure = measure, GroupBy = ReportGroups.Contact, Period = "thisYear" }));
                Assert.Equal((value, value), (view.Total!.Value, view.Rows.Single().Value));
            }

            var tile = (await app.AsAsync(admin, sp => sp.GetRequiredService<IHome>().LoadAsync(HomePeriod.Year))).Tiles.Single(t => t.Id == "reports.revenue");
            Assert.Equal(1100m, tile.Kpi!.RawValue);
        }
    }

    [DatabaseFact]
    public async Task A_cancellation_in_a_later_month_belongs_to_the_month_of_its_invoice()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, "Hotel");
        var may = await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 5, 10), 500m);
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 5, 20), 300m);
        await app.InvoiceOnAsync(admin, contact, Today, 1000m);
        await app.InvoiceOnAsync(admin, contact, Today, 500m);
        await app.CancelAsync(admin, may.Id);
        await app.DispatchAsync();
        await CheckAsync();
        await ChangeAsync(company, db => db.Fact.ExecuteDeleteAsync());
        await app.ReportAsync(admin, r => r.RebuildAsync());
        await CheckAsync();

        async Task CheckAsync()
        {
            async Task<(decimal?, decimal?, decimal?, int)> OfAsync(PeriodInput period) => await app.ReportAsync(admin, r => r.SummaryAsync(period)) is var s
                ? (Value(s, ReportMeasures.Revenue), Value(s, ReportMeasures.Invoices), Value(s, ReportMeasures.Average), s.CancelledInvoices)
                : default;

            // May: the revenue of its day stays, one of its two invoices is gone. June: the credit note lowers the revenue, but not the average of its own two invoices
            Assert.Equal((800m, 2m, 300m, 1), await OfAsync(new PeriodInput { Day = new DateOnly(2026, 5, 1) }));
            Assert.Equal((1000m, 2m, 750m, 0), await OfAsync(new PeriodInput()));
            Assert.Equal((1800m, 4m, 600m, 1), await OfAsync(Year));
        }
    }

    [DatabaseFact]
    public async Task The_events_of_a_cancelled_invoice_may_come_in_any_order()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin, "Hotel"), Today, null, Line("Box", 3m, 100m), Line("Kabel", 1m, 9.99m));
        await app.CancelAsync(admin, invoice.Id);
        await app.DispatchAsync();
        var expected = await app.FactsAsync(company);
        Assert.Equal(0, expected.Count(f => f.Stands));
        var events = (await app.EventsAsync(company)).Where(e => Heard.Contains(e.Type)).ToList();
        Assert.Equal([InvoicingEvents.CreditNoteIssued, InvoicingEvents.InvoiceCancelled, InvoicingEvents.InvoiceIssued], events.Select(e => e.Type).Order(StringComparer.Ordinal));
        foreach (var order in new[] { "012", "021", "102", "120", "201", "210" })
        {
            await ChangeAsync(company, db => db.Fact.ExecuteDeleteAsync());
            foreach (var (type, said) in order.Select(i => events[i - '0']))
            {
                await app.HandleAsync(company, Envelope(type, said));
            }

            Same(expected, await app.FactsAsync(company));
        }

        Assert.Equal((0m, 1m, null, 1), await app.ReportAsync(admin, r => r.SummaryAsync(Year)) is var s
            ? (Value(s, ReportMeasures.Revenue), Value(s, ReportMeasures.Invoices), Value(s, ReportMeasures.Average), s.CancelledInvoices)
            : default);
    }

    [DatabaseFact]
    public async Task A_read_that_was_cut_off_is_finished_by_the_job_and_the_pages_say_so_meanwhile()
    {
        const string Reading = "Lade die Seite gleich noch einmal, \u00e4ltere Belege werden noch eingelesen.";
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, "Hotel");
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2025, 2, 1), 100m);
        await app.InvoiceOnAsync(admin, contact, Today, 200m);
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 5, 2), 50m);
        var view = await app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = "Monate" }));
        string[] pages = ["/reports", "/reports/Facts", "/reports/Views/Run?id=" + view.Id];
        using var client = app.ClientAs(admin);
        await SaidAsync(false);

        // the server stops while the second piece is written
        using (var stop = new CancellationTokenSource())
        {
            var pieces = 0;
            await WhileAsync(
                () => ++pieces == 2 ? stop.CancelAsync() : Task.CompletedTask,
                () => Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.AsAsync(TestActors.System(company), sp => sp.GetRequiredService<FactCollector>().ReadAllAsync(stop.Token))));
        }

        Assert.Single(await app.FactsAsync(company));
        await SaidAsync(true);
        Assert.Equal(("\u00e4ltere Belege fehlen noch", null), await TileAsync());

        // after the start the job reads the rest, once
        Assert.Contains(app.Services.GetRequiredService<IModules>().Find(ModuleIds.Reports)!.Of<JobDefinition>(), j => j.JobType == typeof(ReadJob));
        await JobAsync(company);
        Assert.Equal(3, (await app.FactsAsync(company)).Count);
        await SaidAsync(false);
        Assert.Equal(("zum Vormonat bis 15.5.", 3m), await TileAsync());
        app.Queries.Take();
        await JobAsync(company);
        Assert.Equal(1, app.Queries.Take());

        // whoever began last says when it is through: here somebody began anew while the values were written
        await ChangeAsync(company, db => db.Fact.ExecuteDeleteAsync());
        await WhileAsync(() => ChangeAsync(company, db => db.ReadMark.ExecuteUpdateAsync(s => s.SetProperty(m => m.Round, m => m.Round + 1))), () => app.ReportAsync(admin, r => r.RebuildAsync()));
        await SaidAsync(true);
        await JobAsync(company);
        await SaidAsync(false);

        // nobody is told to write a first invoice while the old ones are on their way
        var empty = await app.CompanyAsync();
        await ChangeAsync(empty, db => db.ReadMark.ExecuteUpdateAsync(s => s.SetProperty(m => m.DoneDate, (DateTime?)null)));
        using var other = app.ClientAs(TestActors.Admin(empty));
        var page = await other.TextAsync("/reports");
        Assert.Contains(Reading, page, StringComparison.Ordinal);
        Assert.DoesNotContain("reports-empty", page, StringComparison.Ordinal);

        async Task SaidAsync(bool said)
        {
            Assert.Equal(said, (await app.ReportAsync(admin, r => r.SummaryAsync(Year))).Reading);
            Assert.Equal(said, (await app.ViewsAsync(admin, v => v.RunAsync(view.Id))).Reading);
            foreach (var address in pages)
            {
                Assert.Equal(said, (await client.TextAsync(address)).Contains(Reading, StringComparison.Ordinal));
            }
        }

        async Task<(string?, decimal?)> TileAsync() =>
            (await app.AsAsync(admin, sp => sp.GetRequiredService<IHome>().LoadAsync(HomePeriod.Month))).Tiles.Single(t => t.Id == "reports.revenue").Kpi is { } kpi ? (kpi.Note, kpi.RawDelta) : default;
    }

    [DatabaseFact]
    public async Task A_read_that_is_at_work_is_left_alone_and_none_begins_beside_it()
    {
        const string Running = "Versuch es sp\u00e4ter noch einmal, die Belege werden gerade eingelesen.";
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, "Hotel");
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2025, 2, 1), 100m);
        await app.InvoiceOnAsync(admin, contact, Today, 200m);
        var round = await RoundAsync();

        // the job looks, and somebody presses "Neu einlesen", while the first reader is at work and has written nothing yet
        using var client = app.ClientAs(admin);
        await WhileReadingAsync(async () =>
        {
            await JobAsync(company);
            Assert.Empty(await app.FactsAsync(company));
            Assert.Equal("read_running", await CodeAsync(() => app.ReportAsync(admin, r => r.RebuildAsync())));
            using var told = await client.PostJsonAsync(ReportsApi + "rebuild", new { });
            Assert.Equal(HttpStatusCode.Conflict, told.StatusCode);
            Assert.Contains("\"read_running\"", await told.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            using var pressed = await client.PostFormAsync("/reports/Facts", new Dictionary<string, string>(), "/reports/Facts?handler=Rebuild");
            Assert.Equal(HttpStatusCode.Redirect, pressed.StatusCode);
            Assert.Contains(Running, WebUtility.HtmlDecode(await client.TextAsync("/reports/Facts")), StringComparison.Ordinal);
            Assert.Empty(await app.FactsAsync(company));
        });
        Assert.Equal((2, round + 1, false), ((await app.FactsAsync(company)).Count, await RoundAsync(), await ReadingAsync()));

        // switched off and on again meanwhile: that read may be past what happened since, so the job reads once more, and nobody waits
        await WhileReadingAsync(() => app.AsAsync(admin, async sp =>
        {
            await new ReportsModule().OnEnabledAsync(new ModuleEnableContext(company, sp, false), default);
            return true;
        }));
        Assert.True(await ReadingAsync());
        await JobAsync(company);
        Assert.Equal((round + 4, false), (await RoundAsync(), await ReadingAsync()));

        Task<int> RoundAsync() => app.AsAsync(admin, sp => sp.GetRequiredService<ReportsDbContext>().ReadMark.Select(m => m.Round).SingleAsync());
        async Task<bool> ReadingAsync() => (await app.ReportAsync(admin, r => r.SummaryAsync(Year))).Reading;

        // everything is read, and before the first values are held to be written something else comes in between
        async Task WhileReadingAsync(Func<Task> between)
        {
            var holds = 0;
            app.Queries.Before = async command =>
            {
                if (command.CommandText.Contains("pg_advisory_xact_lock", StringComparison.Ordinal) && ++holds == 2)
                {
                    app.Queries.Before = null;
                    await between();
                }
            };
            try
            {
                await app.ReportAsync(admin, r => r.RebuildAsync());
            }
            finally
            {
                app.Queries.Before = null;
            }

            Assert.Equal(2, holds);
        }
    }

    [DatabaseFact]
    public async Task The_lock_of_a_reader_that_died_is_free_again()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin, "Hotel"), Today, 200m);
        await ChangeAsync(company, db => db.ReadMark.ExecuteUpdateAsync(s => s.SetProperty(m => m.DoneDate, (DateTime?)null)));
        await app.AsAsync(TestActors.System(company), async sp =>
        {
            // a reader of another process: it holds the lock on its own connection, and nothing more is heard of it
            var reader = sp.GetRequiredService<ReportsDbContext>().Database;
            await reader.OpenConnectionAsync();
            await reader.ExecuteSqlAsync($"SELECT pg_advisory_lock(hashtextextended({"reports:" + company.ToString(CultureInfo.InvariantCulture) + ":read"}, 0))");
            var process = (await reader.SqlQuery<int>($"SELECT pg_backend_pid() AS \"Value\"").ToListAsync()).Single();
            await JobAsync(company);
            Assert.Empty(await app.FactsAsync(company));

            // its connection ends with it; the next look reads
            await ChangeAsync(company, async db => (await db.Database.SqlQuery<bool>($"SELECT pg_terminate_backend({process}, 10000) AS \"Value\"").ToListAsync()).Single() ? 1 : 0);
            await Assert.ThrowsAnyAsync<Exception>(() => reader.ExecuteSqlAsync($"SELECT 1"));
            await JobAsync(company);
            return true;
        });
        Assert.Single(await app.FactsAsync(company));
        Assert.False((await app.ReportAsync(admin, r => r.SummaryAsync(Year))).Reading);
    }

    [DatabaseFact]
    public async Task What_takes_back_a_document_dated_ahead_waits_for_it_in_every_change()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, "Hotel");
        var ahead = new DateOnly(2026, 6, 30);
        foreach (var day in new DateOnly[] { new(2025, 6, 10), new(2026, 5, 10), new(2026, 6, 10) })
        {
            await app.InvoiceOnAsync(admin, contact, day, 1000m);
            await app.OrderAsync(admin, d => d with { DocumentDate = day }, Line("Regalbox", 1m, 1000m));
        }

        // today: an invoice and an order with the wrong date are cancelled, and of another invoice of that day a part is taken back
        await app.CancelAsync(admin, (await app.InvoiceOnAsync(admin, contact, ahead, 1000m)).Id);
        await app.IssueAsync(admin, await app.CreditAsync(admin, await app.InvoiceOnAsync(admin, contact, ahead, null, Line("Box", 3m, 100m)), 1m));
        await app.ActAsync(admin, await app.OrderAsync(admin, d => d with { DocumentDate = ahead }, Line("Regalbox", 1m, 700m)), OrderActions.Cancel, "Falsches Datum");
        await app.DispatchAsync();
        var before = await app.FactsAsync(company);
        Assert.Equal([(Today, ahead), (Today, ahead), (Today, ahead)], before.Where(f => f.Amount < 0m).Select(f => (f.FactDate, f.ComparedFrom)));
        Assert.All(before.Where(f => f.Amount > 0m), f => Assert.Equal(f.FactDate, f.ComparedFrom));
        await CheckAsync();

        // the read contracts say the same as the events
        Assert.Equal(0, (await app.ReportAsync(admin, r => r.RebuildAsync())).Changed);
        await ChangeAsync(company, db => db.Fact.ExecuteDeleteAsync());
        await app.ReportAsync(admin, r => r.RebuildAsync());
        Same(before, await app.FactsAsync(company));
        await CheckAsync();

        // by today as much as in May and as a year ago, whatever is written for the 30th; that is in the figures themselves
        async Task CheckAsync()
        {
            using var client = app.ClientAs(admin);
            foreach (var summary in new[] { await app.ReportAsync(admin, r => r.SummaryAsync(new PeriodInput())), await client.GetJsonAsync<SummaryDto>(ReportsApi + "summary?period=month") })
            {
                Assert.Equal(
                    [(1200m, 1000m, 0m, 1000m, 0m), (1000m, 1000m, 0m, 1000m, 0m)],
                    new[] { ReportMeasures.Revenue, ReportMeasures.Orders }.Select(m => summary.Figures.Single(f => f.Measure == m))
                        .Select(f => (f.Value!.Value, f.Previous!.Value, f.PreviousChange!.Value, f.LastYear!.Value, f.LastYearChange!.Value)));
            }

            Assert.DoesNotContain("mat-stat__delta--", await client.TextAsync("/reports?period=month"), StringComparison.Ordinal);
            var tile = (await app.AsAsync(admin, sp => sp.GetRequiredService<IHome>().LoadAsync(HomePeriod.Month))).Tiles.Single(t => t.Id == "reports.revenue").Kpi!;
            Assert.Equal((1200m, 0m), (tile.RawValue, tile.RawDelta));

            // the year: twice as much as up to 15 June a year ago, June itself as much
            foreach (var (measure, june, year) in new[] { (ReportMeasures.Revenue, 1200m, 2200m), (ReportMeasures.Orders, 1000m, 2000m) })
            {
                var months = await app.ViewsAsync(admin, v => v.RunAsync(new ViewDefinition { Measure = measure, Period = "thisYear" }));
                Assert.Equal((june, 1000m, 0m), (months.Rows[5].Value, months.Rows[5].Compared, months.Rows[5].Change));
                Assert.Equal((year, 1000m, 1m), (months.Total!.Value, months.Total.Compared, months.Total.Change));
            }

            foreach (var group in new[] { ReportGroups.Contact, ReportGroups.Item, ReportGroups.TaxCase })
            {
                foreach (var compare in new[] { ReportCompares.Previous, ReportCompares.LastYear })
                {
                    var view = await app.ViewsAsync(admin, v => v.RunAsync(new ViewDefinition { GroupBy = group, Period = "thisMonth", Compare = compare }));
                    Assert.All([view.Rows.Single(), view.Total!], r => Assert.Equal((1200m, 1000m, 0m), (r.Value, r.Compared, r.Change)));
                }
            }
        }
    }

    [DatabaseFact]
    public async Task Cancelling_an_old_invoice_does_not_bring_its_name_back()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var box = await app.ItemAsync(admin, "Regalbox", 100m);
        var contact = await app.CustomerAsync(admin, "Alt GmbH");
        var old = await app.InvoiceOnAsync(admin, contact, Today, null, Line("Altbox", 1m, 100m) with { ItemId = box.Id, ItemNumber = "A-1" });
        await app.RenameAsync(admin, contact, "Neu GmbH");
        await app.InvoiceOnAsync(admin, contact, Today, null, Line("Neubox", 1m, 70m) with { ItemId = box.Id, ItemNumber = "N-1" });
        await app.DispatchAsync();
        var before = await app.FactsAsync(company);
        await app.CancelAsync(admin, old.Id);

        // the contact is gone, so only the documents know what it was called
        await app.ForgetAsync(admin, contact);
        await app.DispatchAsync();
        var after = await app.FactsAsync(company);
        Assert.Equal([false], after.Where(f => f.DocumentAppId == old.Id).Select(f => f.Stands));
        Assert.Equal(before.Select(f => f.Id), after.Where(f => f.Amount > 0m).Select(f => f.Id));
        await CheckAsync();
        await ChangeAsync(company, db => db.Fact.ExecuteDeleteAsync());
        Assert.Equal(new RebuildDto(3, 3), await app.ReportAsync(admin, r => r.RebuildAsync()));
        await CheckAsync();

        // read before it was cancelled and written after it: it stays cancelled, and one that is not noted yet is noted once
        await ChangeAsync(company, db => db.Fact.Where(f => f.DocumentAppId == old.Id).ExecuteUpdateAsync(s => s.SetProperty(f => f.Stands, true)));
        Assert.Equal(new RebuildDto(3, 1), await app.ReportAsync(admin, r => r.RebuildAsync()));
        Assert.Equal(new RebuildDto(3, 0), await app.ReportAsync(admin, r => r.RebuildAsync()));

        async Task CheckAsync()
        {
            Assert.Equal(("Neubox", "N-1"), (await app.ReportAsync(admin, r => r.TopItemsAsync(Year))).Single() is var item ? (item.Name, item.Number) : default);
            Assert.Equal("Neu GmbH", (await app.ReportAsync(admin, r => r.TopContactsAsync(Year))).Single().Name);
        }
    }

    [DatabaseFact]
    public async Task Whoever_does_not_wait_for_the_answer_still_gets_every_document_read()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, "Hotel");
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2025, 2, 1), 100m);
        await app.InvoiceOnAsync(admin, contact, Today, 200m);

        // switched on by somebody who closed the page
        await app.AsAsync(admin, async sp =>
        {
            await new ReportsModule().OnEnabledAsync(new ModuleEnableContext(company, sp, false), new CancellationToken(true));
            return true;
        });
        Assert.Equal(2, (await app.FactsAsync(company)).Count);

        // read anew by somebody whose proxy gave up in the middle
        await ChangeAsync(company, db => db.Fact.ExecuteDeleteAsync());
        using var gone = new CancellationTokenSource();
        await WhileAsync(gone.CancelAsync, () => app.ReportAsync(admin, r => r.RebuildAsync(gone.Token)));
        Assert.Equal(2, (await app.FactsAsync(company)).Count);
        Assert.False((await app.ReportAsync(admin, r => r.SummaryAsync(Year))).Reading);
    }

    [DatabaseFact]
    public async Task A_name_cut_at_an_emoji_neither_loses_its_event_nor_stops_a_rebuild()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var name = new string('x', 299) + "\U0001F600 mit Montage";
        await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin, "Hotel"), Today, null, Line(name, 1m, 100m));
        await app.DispatchAsync();
        Assert.Equal(new string('x', 299), Assert.Single(await app.FactsAsync(company)).ItemName);
        await ChangeAsync(company, db => db.Fact.ExecuteDeleteAsync());
        Assert.Equal(new RebuildDto(1, 1), await app.ReportAsync(admin, r => r.RebuildAsync()));
        Assert.Equal(100m, await app.ValueAsync(admin, ReportMeasures.Revenue));
    }

    [DatabaseFact]
    public async Task Rebuilding_twice_changes_nothing()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var documents = await MixedAsync(admin);
        await app.DispatchAsync();
        var before = await app.FactsAsync(company);

        // events and reading say the same of the same document, so there is nothing to change
        Assert.Equal(new RebuildDto(documents, 0), await app.ReportAsync(admin, r => r.RebuildAsync()));
        Assert.Equal(new RebuildDto(documents, 0), await app.ReportAsync(admin, r => r.RebuildAsync()));
        Assert.Equal(before.Select(f => f.Id), (await app.FactsAsync(company)).Select(f => f.Id));

        // everything lost, one amount wrong: it is there again as it was
        await ChangeAsync(company, db => db.Fact.ExecuteDeleteAsync());
        Assert.Equal(new RebuildDto(documents, documents), await app.ReportAsync(admin, r => r.RebuildAsync()));
        Same(before, await app.FactsAsync(company));
        var wrong = before.First(f => f.Kind == FactKind.Revenue && f.Amount != 0m).DocumentAppId;
        await ChangeAsync(company, db => db.Fact.Where(f => f.DocumentAppId == wrong).ExecuteUpdateAsync(s => s.SetProperty(f => f.Amount, 1234m)));
        Assert.Equal(new RebuildDto(documents, 1), await app.ReportAsync(admin, r => r.RebuildAsync()));
        Same(before, await app.FactsAsync(company));
    }

    [DatabaseFact]
    public async Task The_values_of_every_document_add_up_to_its_net_amount()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await MixedAsync(admin);
        await app.DispatchAsync();
        var facts = await app.FactsAsync(company);
        foreach (var group in facts.Where(f => f.Kind == FactKind.Revenue).GroupBy(f => f.DocumentAppId))
        {
            Assert.Equal((await app.GetAsync(admin, group.Key)).Totals.Net, group.Sum(f => f.Amount));
        }

        foreach (var group in facts.Where(f => f.Kind == FactKind.OrderIntake).GroupBy(f => (f.DocumentAppId, f.Step)))
        {
            Assert.Equal((group.Key.Step == Fact.Made ? 1m : -1m) * (await app.GetAsync(admin, group.Key.DocumentAppId)).Totals.Net, group.Sum(f => f.Amount));
        }

        // and the revenue is what the invoices and credit notes say
        var documents = facts.Where(f => f.Kind == FactKind.Revenue).Select(f => f.DocumentAppId).Distinct().ToList();
        var net = 0m;
        foreach (var id in documents)
        {
            net += (await app.GetAsync(admin, id)).Totals.Net;
        }

        Assert.Equal(net, await app.ValueAsync(admin, ReportMeasures.Revenue));
    }

    [DatabaseFact]
    public async Task Events_and_a_rebuild_at_the_same_moment_neither_double_nor_lose()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, "Hotel");
        for (var i = 1; i <= 8; i++)
        {
            await app.InvoiceOnAsync(admin, contact, Today, null, Line("Box", i, 100m), Line("Kabel", 1m, 0.99m));
        }

        var order = await app.OrderAsync(admin, null, Line("Regalbox", 1m, 80m));
        await app.ActAsync(admin, order, OrderActions.Cancel, "Doch nicht");
        var events = await app.EventsAsync(company);
        var work = new List<Task>();
        for (var round = 0; round < 2; round++)
        {
            work.Add(Task.Run(async () =>
            {
                // two at once: the second one may be told that a read is running
                var code = await CodeAsync(() => app.ReportAsync(admin, r => r.RebuildAsync()));
                Assert.True(code is null or "read_running", code);
            }));
            work.Add(Task.Run(async () =>
            {
                foreach (var (type, said) in events.Where(e => e.Type == InvoicingEvents.InvoiceIssued))
                {
                    await app.HandleAsync(company, Envelope(type, said));
                }
            }));
            work.Add(Task.Run(() => app.HandleAsync(company, Envelope(SalesEvents.OrderCancelled, new SalesDocumentEvent { AppId = order.Id, TypeId = order.TypeId, State = OrderStates.Cancelled, Currency = "EUR" }))));
        }

        await Task.WhenAll(work);
        var facts = await app.FactsAsync(company);
        Assert.Equal((16, 3607.92m), (facts.Count(f => f.Kind == FactKind.Revenue), facts.Where(f => f.Kind == FactKind.Revenue).Sum(f => f.Amount)));
        Assert.Equal([-80m, 80m], facts.Where(f => f.Kind == FactKind.OrderIntake).Select(f => f.Amount).Order());
        await app.DispatchAsync();
        Assert.Equal(facts.Select(f => f.Id), (await app.FactsAsync(company)).Select(f => f.Id));
    }

    [DatabaseFact]
    public async Task With_the_module_off_handlers_do_not_run_and_switching_on_catches_up()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, "Hotel");
        await app.InvoiceOnAsync(admin, contact, Today, 100m);
        await app.DispatchAsync();
        await app.WhileOffAsync(company, ModuleIds.Reports, async () =>
        {
            var second = await app.InvoiceOnAsync(admin, contact, Today, 200m);
            await app.PayAsync(admin, second.Id, 20m, Today);
            await app.DispatchAsync();
            Assert.Single(await app.FactsAsync(company));
        });

        // switched on: what happened meanwhile is there without another event, once
        var facts = await app.FactsAsync(company);
        Assert.Equal(3, facts.Count);
        await app.DispatchAsync();
        Assert.Equal(facts.Select(f => f.Id), (await app.FactsAsync(company)).Select(f => f.Id));
        Assert.Equal((300m, 20m), (await app.ValueAsync(admin, ReportMeasures.Revenue), await app.ValueAsync(admin, ReportMeasures.Payments)));
    }

    [DatabaseFact]
    public async Task A_source_switched_off_takes_its_figures_along_and_brings_them_back()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin, "Hotel"), Today, 100m);
        await app.PayAsync(admin, invoice.Id, 19m, Today);
        await app.OrderAsync(admin, null, Line("Regalbox", 1m, 80m));
        await app.DispatchAsync();
        await app.WhileOffAsync(company, ModuleIds.Payments, async () =>
        {
            Assert.DoesNotContain(ReportMeasures.Payments, await app.ReportAsync(admin, r => Task.FromResult(r.Measures())));
            Assert.Equal(100m, await app.ValueAsync(admin, ReportMeasures.Revenue));

            // reading anew while it is off leaves its values where they are; here they are gone for another reason
            await app.ReportAsync(admin, r => r.RebuildAsync());
            Assert.Single(await app.FactsAsync(company), f => f.Kind == FactKind.Payment);
            await ChangeAsync(company, db => db.Fact.ExecuteDeleteAsync());
        });

        // the module payments says that it is on, and only its values are read
        await app.DispatchAsync();
        Assert.Equal([FactKind.Payment], (await app.FactsAsync(company)).Select(f => f.Kind));
        Assert.Equal(19m, await app.ValueAsync(admin, ReportMeasures.Payments));
    }

    /// <summary>Invoices and orders of every sort: a discount as percent and as an amount, prices with tax, a fee without tax, a credit note, a cancellation, a refund; how many documents they are.</summary>
    private async Task<int> MixedAsync(BizActor admin)
    {
        const string Reason = "Steuerfrei nach \u00a7 4 Nr. 8 UStG";
        var contact = await app.CustomerAsync(admin, "Hotel");
        DocumentLineInput[] lines =
        [
            Line("Box", 3m, 33.33m, 7.5m), Line("Buch", 1.5m, 19.99m, rate: "reduced"), Line("Kabel", 7m, 0.99m), Line("Geb\u00fchr", 1m, 12.34m) with { TaxCase = "exempt" }, Line("Rabatt", 1m, -4.44m),
        ];
        var percent = await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 1, 31), d => d with { DiscountPercent = 3.33m, ExemptionReason = Reason }, lines);
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 2, 28), d => d with { DiscountAmount = 17.77m, ExemptionReason = Reason }, lines);
        var gross = await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, 4, 1), d => d with { PriceMode = PriceMode.Gross, DiscountPercent = 11.11m, ExemptionReason = Reason }, lines);
        await app.IssueAsync(admin, await app.CreditAsync(admin, percent, 1m, 0.5m));
        await app.CancelAsync(admin, gross.Id);
        var order = await app.OrderAsync(admin, d => d with { DiscountAmount = 17.77m, ExemptionReason = Reason }, lines);
        await app.ActAsync(admin, order, OrderActions.Cancel, "Doch nicht");
        await app.OrderAsync(admin, d => d with { PriceMode = PriceMode.Gross, ExemptionReason = Reason }, lines);
        var payment = await app.PayAsync(admin, percent.Id, 20m, new DateOnly(2026, 2, 3));
        await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().ReverseAsync(payment.Id, new ReverseInput("Falsch")));
        return 9;
    }

    /// <summary>Runs <paramref name="action"/>; before each time it writes single values, <paramref name="before"/> comes first.</summary>
    private async Task WhileAsync(Func<Task> before, Func<Task> action)
    {
        app.Queries.Before = async command =>
        {
            if (command.CommandText.Contains("INSERT INTO reports.\"Fact\"", StringComparison.Ordinal))
            {
                await before();
            }
        };
        try
        {
            await action();
        }
        finally
        {
            app.Queries.Before = null;
        }
    }

    /// <summary>The job looks after <paramref name="company"/>.</summary>
    private Task JobAsync(long company) => app.AsAsync(TestActors.System(company), async sp =>
    {
        await sp.GetRequiredService<ReadJob>().RunAsync(default);
        return true;
    });

    private static decimal? Value(SummaryDto summary, string measure) => summary.Figures.Single(f => f.Measure == measure).Value;

    private Task ChangeAsync(long company, Func<ReportsDbContext, Task<int>> change) =>
        app.AsAsync(TestActors.Admin(company), sp => change(sp.GetRequiredService<ReportsDbContext>()));

    private static void Same(List<Fact> expected, List<Fact> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        Assert.All(expected.Zip(actual), p => Assert.True(p.First.Says(p.Second) && p.First.Stands == p.Second.Stands, $"{p.First.Reference} {p.First.Step}/{p.First.Part}: {p.First.Amount} is {p.Second.Amount}"));
    }
}
