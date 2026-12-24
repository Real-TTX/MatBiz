using System.Net;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Reports;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Contracts.Rights;
using MatBiz.Reports.Business;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Reports.ReportsFactory;

namespace MatBiz.Tests.Reports;

/// <summary>Who sees which figure: the rights of the reports and of the modules they come from, another company, the module switched off, the API and "Heute".</summary>
[Collection(ReportsCollection.Name)]
public sealed class ReportAccessTests(ReportsFactory app)
{
    private static readonly string[] Reads =
        ["summary", "series", "top/contacts", "top/items", "facts", "views"];

    [DatabaseFact]
    public async Task The_API_gives_the_figures_of_the_services()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var box = await app.ItemAsync(admin, "Regalbox", 100m);
        var hotel = await app.CustomerAsync(admin, "Hotel");
        await app.InvoiceOnAsync(admin, hotel, Today, null, Line("Regalbox", 3m, 100m) with { ItemId = box.Id });
        await app.DispatchAsync();
        using var client = app.ClientAs(admin);

        var summary = await client.GetJsonAsync<SummaryDto>(ReportsApi + "summary?period=quarter&day=2026-06-01");
        Assert.Equal((300m, new DateOnly(2026, 4, 1), "2. Quartal 2026"), (summary.Figures[0].Value, summary.Period.From, summary.Period.Name));
        Assert.Equal(300m, (await client.GetJsonAsync<SummaryDto>(ReportsApi + "summary?from=2026-06-15&to=2026-06-15")).Figures[0].Value);
        var series = await client.GetJsonAsync<SeriesDto>(ReportsApi + "series?period=year&grain=quarter");
        Assert.Equal((4, 300m), (series.Points.Count, series.Points[1].Value));
        Assert.Equal((box.Id, 300m, 3m), (await client.GetJsonAsync<List<RankingRowDto>>(ReportsApi + "top/items?period=year")).Single() is var item ? (item.Id, item.Amount, item.Quantity!.Value) : default);
        Assert.Equal((hotel, 1m), (await client.GetJsonAsync<List<RankingRowDto>>(ReportsApi + "top/contacts?period=year&take=3")).Single() is var top ? (top.Id, top.Share!.Value) : default);
        Assert.Equal(300m, (await client.GetJsonAsync<PageResult<FactDto>>(ReportsApi + "facts?kind=Revenue&period=2026-06-01..2026-06-30&item=" + box.Id)).Items.Single().Amount);
        Assert.Equal(0, (await client.GetJsonAsync<PageResult<FactDto>>(ReportsApi + "facts?period=2026-07-01..2026-06-30")).Matching);
        using (var rebuilt = await client.PostJsonAsync(ReportsApi + "rebuild", new { }))
        {
            Assert.Equal(new RebuildDto(1, 0), JsonSerializer.Deserialize<RebuildDto>(await rebuilt.Content.ReadAsStringAsync(), PageKit.Json));
        }

        // a view: made, changed, run, loaded, deleted
        using var made = await client.PostJsonAsync(ReportsApi + "views", new ViewInput { Name = "Kunden", Definition = new ViewDefinition { GroupBy = ReportGroups.Contact } });
        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        var address = made.Headers.Location!.ToString();
        var view = await client.GetJsonAsync<ViewDto>(address);
        using (var put = await client.PutAsync(new Uri(address, UriKind.Relative), Json(new ViewInput { Name = "Beste", Revision = view.Revision, Definition = view.Definition })))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        using (var late = await client.PutAsync(new Uri(address, UriKind.Relative), Json(new ViewInput { Name = "Zu sp\u00e4t", Revision = view.Revision, Definition = view.Definition })))
        {
            await late.ProblemAsync(HttpStatusCode.Conflict, "conflict");
        }

        Assert.Equal("Beste", (await client.GetJsonAsync<List<ViewDto>>(ReportsApi + "views")).Single().Name);
        Assert.Equal(("Hotel", 300m), (await client.GetJsonAsync<ReportResultDto>(address + "/result")).Rows.Single() is var row ? (row.Name, row.Value!.Value) : default);
        using (var csv = await client.GetAsync(new Uri(address + "/csv", UriKind.Relative)))
        {
            Assert.Equal(("text/csv", "Beste.csv"), (csv.Content.Headers.ContentType!.MediaType, csv.Content.Headers.ContentDisposition!.FileNameStar ?? csv.Content.Headers.ContentDisposition.FileName!.Trim('"')));
            Assert.Contains("Hotel;300.00", await csv.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        using (var gone = await client.DeleteAsync(new Uri(address, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, gone.StatusCode);
        }

        using (var missing = await client.GetAsync(new Uri(address, UriKind.Relative)))
        {
            await missing.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        }

        foreach (var (wrong, code) in new[] { ("summary?period=decade", "period_invalid"), ("series?measure=margin", "measure_unknown"), ("series?grain=hour", "period_invalid"), ("summary?period=custom&from=2026-02-01", "period_invalid") })
        {
            using var refused = await client.GetAsync(new Uri(ReportsApi + wrong, UriKind.Relative));
            await refused.ProblemAsync(HttpStatusCode.UnprocessableEntity, code);
        }
    }

    [DatabaseFact]
    public async Task Without_the_right_there_is_nothing_and_without_export_no_file()
    {
        var company = await app.CompanyAsync();
        await app.AddAsync(company, Revenue(Today, 100m, Guid.CreateVersion7(), "Hotel"));
        using (var stranger = app.ClientAs(TestActors.Person(company, "invoicing.read", "contacts.read")))
        {
            foreach (var read in Reads)
            {
                using var response = await stranger.GetAsync(new Uri(ReportsApi + read, UriKind.Relative));
                await response.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
            }

            using var page = await stranger.GetAsync(new Uri("/reports", UriKind.Relative));
            Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        }

        // reads everything, but takes no file along, and has nothing read anew
        var reader = TestActors.Person(company, Viewer);
        using var client = app.ClientAs(reader);
        using var made = await client.PostJsonAsync(ReportsApi + "views", new ViewInput { Name = "Meine" });
        var address = made.Headers.Location!.ToString();
        foreach (var csv in new[] { address + "/csv", "/api/apps/v1/transfer/exports/reports.facts" })
        {
            using var response = await client.GetAsync(new Uri(csv, UriKind.Relative));
            await response.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }

        using (var rebuild = await client.PostJsonAsync(ReportsApi + "rebuild", new { }))
        {
            await rebuild.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }

        Assert.Equal("forbidden", await CodeAsync(() => app.ViewsAsync(reader, v => v.CsvAsync(Guid.Parse(address[^36..])))));
        Assert.Equal("forbidden", await CodeAsync(() => app.ReportAsync(reader, r => r.RebuildAsync())));
        var run = await client.TextAsync("/reports/Views/Run?id=" + address[^36..]);
        Assert.DoesNotContain("CSV", run, StringComparison.Ordinal);
        Assert.DoesNotContain("reports-rebuild", await client.AssertPageAsync("/reports/Facts"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_figure_needs_the_right_of_the_module_it_comes_from()
    {
        var company = await app.CompanyAsync();
        await app.AddAsync(company, Revenue(Today, 100m, Guid.CreateVersion7(), "Geheim GmbH", Guid.CreateVersion7(), "Regalbox"), Other(FactKind.OrderIntake, 70m), Other(FactKind.Payment, 30m));

        // nothing but the reports: no figure, a page that says what to do, no single value
        var nobody = TestActors.Person(company, "reports.read", "reports.export");
        Assert.Empty((await app.ReportAsync(nobody, r => r.SummaryAsync(Year))).Figures);
        Assert.Equal(0, (await app.ReportAsync(nobody, r => r.FactsAsync(ListRequest.Default))).Total);
        Assert.Equal("forbidden", await CodeAsync(() => app.ReportAsync(nobody, r => r.SeriesAsync(ReportMeasures.Revenue, Year))));
        Assert.Equal("forbidden", await CodeAsync(() => app.ReportAsync(nobody, r => r.TopItemsAsync(Year))));
        using (var client = app.ClientAs(nobody))
        {
            var page = await client.TextAsync("/reports");
            Assert.Contains("Keine Kennzahlen", page, StringComparison.Ordinal);
            Assert.DoesNotContain("Geheim", page, StringComparison.Ordinal);
        }

        // only orders: neither revenue nor what was paid, nor a word of the invoices
        var sales = TestActors.Person(company, "reports.read", "sales.orders.read");
        Assert.Equal([ReportMeasures.Orders], (await app.ReportAsync(sales, r => r.SummaryAsync(Year))).Figures.Select(f => f.Measure));
        Assert.Equal([FactKind.OrderIntake], (await app.ReportAsync(sales, r => r.FactsAsync(ListRequest.Default))).Items.Select(f => f.Kind));
        Assert.DoesNotContain((await app.ReportAsync(sales, r => r.FactsAsync(ListRequest.Default with { Filters = new Dictionary<string, string> { ["kind"] = nameof(FactKind.Revenue) } }))).Items, f => f.Kind == FactKind.Revenue);

        // invoices without contacts: the amounts, but no name in the page, the list, its search, its file or the ranking
        var clerk = TestActors.Person(company, "reports.read", "reports.export", KernelRights.TransferExport, "invoicing.read");
        Assert.Equal(100m, await app.ValueAsync(clerk, ReportMeasures.Revenue));
        Assert.Equal("forbidden", await CodeAsync(() => app.ReportAsync(clerk, r => r.TopContactsAsync(Year))));
        var fact = (await app.ReportAsync(clerk, r => r.FactsAsync(ListRequest.Default))).Items.Single();
        Assert.Equal((null, null, "Regalbox"), (fact.ContactId, fact.ContactName, fact.ItemName));
        Assert.Equal(0, (await app.ReportAsync(clerk, r => r.FactsAsync(ListRequest.Default with { Search = "Geheim" }))).Matching);
        using (var client = app.ClientAs(clerk))
        {
            foreach (var address in new[] { "/reports", "/reports/Facts", "/reports/Views/Edit" })
            {
                Assert.DoesNotContain("Geheim", await client.TextAsync(address), StringComparison.Ordinal);
            }

            var csv = await FileAsync(client);
            Assert.Contains("100.00", csv, StringComparison.Ordinal);
            Assert.DoesNotContain("Geheim", csv, StringComparison.Ordinal);
        }

        // and with everything
        using var viewer = app.ClientAs(TestActors.Person(company, [.. Viewer, "reports.export", KernelRights.TransferExport]));
        Assert.Contains("Geheim GmbH", await FileAsync(viewer), StringComparison.Ordinal);
        Assert.Contains("Geheim GmbH", await viewer.TextAsync("/reports"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Nobody_saves_a_view_that_is_about_something_they_may_not_read()
    {
        const string Contacts = "F\u00fcr Kunden brauchst du das Recht, Kontakte zu lesen.";
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var hotel = await app.CustomerAsync(admin, "Geheim GmbH");
        var box = await app.ItemAsync(admin, "Geheimbox", 100m);
        Task<ViewDto> SharedAsync(string name, ViewDefinition definition) => app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = name, Shared = true, Definition = definition }));
        var views = new[]
        {
            (await SharedAsync("Ein Kunde", new ViewDefinition { ContactId = hotel }), Contacts),
            (await SharedAsync("Kunden", new ViewDefinition { GroupBy = ReportGroups.Contact }), Contacts),
            (await SharedAsync("Ein Artikel", new ViewDefinition { ItemId = box.Id }), "F\u00fcr Artikel brauchst du das Recht, Artikel zu lesen."),
            (await SharedAsync("Zahlungen", new ViewDefinition { Measure = ReportMeasures.Payments }), "F\u00fcr diese Kennzahl fehlt dir das Recht oder das Modul ist aus."),
        };
        var manager = TestActors.Person(company, "reports.read", "reports.manage", "invoicing.read");
        using var client = app.ClientAs(manager);
        foreach (var (view, sentence) in views)
        {
            // the form says so before anything is typed, and again when it is sent
            var address = "/reports/Views/Edit?id=" + view.Id;
            var form = await client.TextAsync(address);
            Assert.Contains(sentence, form, StringComparison.Ordinal);
            Assert.DoesNotContain("Geheim", form, StringComparison.Ordinal);
            using (var refused = await client.PostFormAsync(address, new Dictionary<string, string>
            {
                ["Id"] = view.Id.ToString("D"), ["Revision"] = view.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture), ["Name"] = "Umbenannt", ["Measure"] = "revenue", ["GroupBy"] = "month",
                ["Period"] = "thisYear", ["Compare"] = "none", ["Display"] = "bar", ["Shared"] = "true",
            }))
            {
                Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
                Assert.Contains(sentence, WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), StringComparison.Ordinal);
            }

            using (var put = await client.PutAsync(new Uri(ReportsApi + "views/" + view.Id, UriKind.Relative), Json(new ViewInput { Name = "Umbenannt", Shared = true, Revision = view.Revision })))
            {
                await put.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
            }

            Assert.Equal(view, await app.ViewsAsync(admin, v => v.GetAsync(view.Id)));
        }

        // nor does anybody make one
        foreach (var definition in new[] { new ViewDefinition { ContactId = hotel }, new ViewDefinition { GroupBy = ReportGroups.Contact }, new ViewDefinition { ItemId = box.Id }, new ViewDefinition { Measure = ReportMeasures.Payments } })
        {
            using var made = await client.PostJsonAsync(ReportsApi + "views", new ViewInput { Name = "Neu", Definition = definition });
            await made.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }

        // with the rights it is renamed and keeps its filter; without them it can still be deleted
        var all = TestActors.Person(company, [.. Viewer, "reports.manage", "items.read"]);
        foreach (var (view, _) in views)
        {
            var renamed = await app.ViewsAsync(all, v => v.SaveAsync(new ViewInput { Name = view.Name + " 2", Shared = true, Revision = view.Revision, Definition = view.Definition }, view.Id));
            Assert.Equal((view.Name + " 2", view.Definition), (renamed.Name, renamed.Definition));
            using var deleted = await client.DeleteAsync(new Uri(ReportsApi + "views/" + view.Id, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task The_form_of_a_view_tells_nobody_of_items_they_may_not_read()
    {
        var company = await app.CompanyAsync();
        var box = await app.ItemAsync(TestActors.Admin(company), "Geheimbox", 100m);
        const string Edit = "/reports/Views/Edit";
        var fields = new Dictionary<string, string> { ["Name"] = string.Empty, ["Measure"] = "revenue", ["GroupBy"] = "month", ["Period"] = "thisYear", ["Compare"] = "none", ["Display"] = "bar", ["ItemId"] = box.Id.ToString("D") };
        foreach (var (rights, sees) in new[] { (new[] { "reports.read" }, false), (["reports.read", "invoicing.read"], false), (["reports.read", "invoicing.read", "items.read"], true) })
        {
            using var client = app.ClientAs(TestActors.Person(company, rights));
            Assert.Equal(sees, (await client.GetStringAsync(new Uri(Edit + "?handler=Items&q=Geheim", UriKind.Relative))).Contains("Geheimbox", StringComparison.Ordinal));
            using var posted = await client.PostFormAsync(Edit, fields);
            var html = await posted.Content.ReadAsStringAsync();
            Assert.Equal((HttpStatusCode.OK, sees), (posted.StatusCode, html.Contains("Geheimbox", StringComparison.Ordinal)));
            Assert.Equal(sees, html.Contains("name=\"ItemId\"", StringComparison.Ordinal));
        }
    }

    [DatabaseFact]
    public async Task Facts_of_another_company_never_show()
    {
        var mine = await app.CompanyAsync();
        var admin = TestActors.Admin(mine);
        var stranger = TestActors.Admin(await app.CompanyAsync());
        var contact = Guid.CreateVersion7();
        await app.AddAsync(mine, Revenue(Today, 100m, contact, "Geheim GmbH", Guid.CreateVersion7(), "Regalbox"));
        var view = await app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = "Monate", Shared = true }));

        Assert.Equal(0m, await app.ValueAsync(stranger, ReportMeasures.Revenue));
        Assert.Empty(await app.ReportAsync(stranger, r => r.TopContactsAsync(Year)));
        Assert.Empty(await app.ReportAsync(stranger, r => r.TopItemsAsync(Year)));
        Assert.Equal(0, (await app.ReportAsync(stranger, r => r.FactsAsync(ListRequest.Default))).Total);
        Assert.Null(await app.ReportAsync(stranger, r => r.ContactNameAsync(contact)));
        Assert.Empty(await app.ViewsAsync(stranger, v => v.ListAsync()));
        Assert.Equal(new RebuildDto(0, 0), await app.ReportAsync(stranger, r => r.RebuildAsync()));
        using var client = app.ClientAs(stranger);
        using (var response = await client.GetAsync(new Uri(ReportsApi + "views/" + view.Id, UriKind.Relative)))
        {
            await response.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        }

        using (var page = await client.GetAsync(new Uri("/reports/Views/Run?id=" + view.Id, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        }

        Assert.DoesNotContain("Geheim", await client.TextAsync("/reports/Facts?contact=" + contact), StringComparison.Ordinal);
        Assert.Equal(100m, await app.ValueAsync(admin, ReportMeasures.Revenue));
    }

    [DatabaseFact]
    public async Task Switched_off_the_module_answers_nothing_and_leaves_Heute()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.AddAsync(company, Revenue(Today, 112m), Revenue(new(2026, 5, 10), 100m), Revenue(new(2025, 6, 20), 50m));
        var tile = (await TileAsync(admin, "reports.revenue"))!;
        Assert.Equal(("Umsatz Juni", 112m, 0.12m, "zum Vormonat bis 15.5."), (tile.Title, tile.Kpi!.RawValue, tile.Kpi.RawDelta, tile.Kpi.Note));
        Assert.Equal("15\u00a0May", ReportText.ShortDay(new DateOnly(2026, 5, 15), "en"));
        var chart = (await TileAsync(admin, "reports.revenueByMonth"))!.Chart!;
        Assert.Equal((12, 6, 12, 5), (chart.Labels.Count, chart.Series[0].Values.Count, chart.Series[1].Values.Count, chart.Partial));
        Assert.Equal((112m, 50m, "2026", "2025"), (chart.Series[0].Values[5], chart.Series[1].Values[5], chart.Series[0].Name, chart.Series[1].Name));

        // the tile and the page of its link say the same, whatever the period
        foreach (var period in Enum.GetValues<HomePeriod>())
        {
            var shown = (await TileAsync(admin, "reports.revenue", period))!;
            using var client = app.ClientAs(admin);
            var page = await client.AssertPageAsync(shown.Href!);
            Assert.Equal(shown.Kpi!.RawValue, ReportPageTests.Figure(page, "revenue"));
        }

        // without the right to read invoices there is no tile
        Assert.Null(await TileAsync(TestActors.Person(company, "reports.read"), "reports.revenue"));
        Assert.Null(await TileAsync(TestActors.Person(company, "reports.read"), "reports.revenueByMonth"));
        await app.WhileOffAsync(company, ModuleIds.Reports, async () =>
        {
            using var client = app.ClientAs(admin);
            foreach (var read in Reads)
            {
                using var response = await client.GetAsync(new Uri(ReportsApi + read, UriKind.Relative));
                await response.ProblemAsync(HttpStatusCode.NotFound, "module_off");
            }

            Assert.Null(await TileAsync(admin, "reports.revenue"));
            Assert.Null(await TileAsync(admin, "reports.revenueByMonth"));
        });
        Assert.NotNull(await TileAsync(admin, "reports.revenue"));
    }

    private static MatBiz.Reports.Models.Fact Other(FactKind kind, decimal amount)
    {
        var fact = Revenue(Today, amount);
        (fact.Kind, fact.Documents, fact.Stands) = (kind, 0, false);
        return fact;
    }

    private static StringContent Json(ViewInput input) => new(JsonSerializer.Serialize(input, PageKit.Json), Encoding.UTF8, "application/json");

    private static async Task<string> FileAsync(HttpClient client)
    {
        using var response = await client.GetAsync(new Uri("/api/apps/v1/transfer/exports/reports.facts", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private async Task<TileDto?> TileAsync(BizActor actor, string id, HomePeriod period = HomePeriod.Month) =>
        (await app.AsAsync(actor, sp => sp.GetRequiredService<IHome>().LoadAsync(period))).Tiles.SingleOrDefault(t => t.Id == id);
}
