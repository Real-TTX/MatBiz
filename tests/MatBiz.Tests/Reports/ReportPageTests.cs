using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Reports;
using MatBiz.Kernel.Hosting;
using MatBiz.Reports.Data;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Reports.ReportsFactory;

namespace MatBiz.Tests.Reports;

/// <summary>The pages of the reports, as a browser without the script reads and posts them.</summary>
[Collection(ReportsCollection.Name)]
public sealed partial class ReportPageTests(ReportsFactory app)
{
    [DatabaseFact]
    public async Task The_page_shows_the_period_its_neighbours_and_the_way_to_the_single_values()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var box = await app.ItemAsync(admin, "Regalbox", 100m);
        var hotel = await app.CustomerAsync(admin, "Hotel <Sonne>");
        var invoice = await app.InvoiceOnAsync(admin, hotel, Today, null, Line("Regalbox", 3m, 1234.56m) with { ItemId = box.Id });
        await app.InvoiceOnAsync(admin, hotel, new DateOnly(2026, 2, 1), 50m);
        await app.DispatchAsync();
        using var client = app.ClientAs(admin);

        var month = await client.AssertPageAsync("/reports", "Auswertungen");
        Assert.Equal(3703.68m, Figure(month, "revenue"));
        Assert.Contains("data-from=\"2026-06-01\" data-to=\"2026-06-30\">Juni 2026 \u00b7 Vergleich bis zum selben Tag", month, StringComparison.Ordinal);
        Assert.Contains("3.703,68\u00a0\u20ac", month, StringComparison.Ordinal);
        Assert.Contains("<figure class=\"mat-chart\"", month, StringComparison.Ordinal);

        // every link of the head leads to a page with the figures of its period
        Assert.Equal(0m, Figure(await client.AssertPageAsync(Href(month, "reports-previous")), "revenue"));
        Assert.Contains("data-from=\"2026-07-01\"", await client.AssertPageAsync(Href(month, "reports-next")), StringComparison.Ordinal);
        Assert.Equal(3753.68m, Figure(await client.AssertPageAsync("/reports?period=year"), "revenue"));
        Assert.Contains("data-grain=\"Week\"", await client.AssertPageAsync("/reports?period=quarter"), StringComparison.Ordinal);
        var own = await client.AssertPageAsync("/reports?period=custom&from=2026-02-01&to=2026-02-10");
        Assert.Equal(50m, Figure(own, "revenue"));
        Assert.Contains("data-from=\"2026-01-22\" data-to=\"2026-01-31\"", await client.AssertPageAsync(Href(own, "reports-previous")), StringComparison.Ordinal);

        // whole months go on by months, forth and back again
        var months = await client.AssertPageAsync("/reports?period=custom&from=2026-01-01&to=2026-03-31");
        var next = await client.AssertPageAsync(Href(months, "reports-next"));
        Assert.Contains("data-from=\"2026-04-01\" data-to=\"2026-06-30\"", next, StringComparison.Ordinal);
        Assert.Contains("data-from=\"2026-01-01\" data-to=\"2026-03-31\"", await client.AssertPageAsync(Href(next, "reports-previous")), StringComparison.Ordinal);
        Assert.Contains("data-from=\"2025-10-01\" data-to=\"2025-12-31\"", await client.AssertPageAsync(Href(months, "reports-previous")), StringComparison.Ordinal);

        // the figure leads to what it adds up, the document to its page
        var facts = await client.AssertPageAsync(WebUtility.HtmlDecode(FigureLink().Match(month).Groups[1].Value));
        Assert.Contains("/invoicing/Invoices/Details?id=" + invoice.Id, facts, StringComparison.Ordinal);
        Assert.Contains("Hotel <Sonne>", facts, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_address_somebody_changed_by_hand_leads_back_to_this_month()
    {
        var company = await app.CompanyAsync();
        await app.AddAsync(company, Revenue(Today, 100m));
        using var client = app.ClientAs(TestActors.Admin(company));

        // no period, one without an end, one before all days, one over more than a hundred years
        foreach (var wrong in new[] { "/reports?period=decade", "/reports?period=custom&from=2026-02-01", "/reports?period=year&day=0001-01-01", "/reports?period=custom&from=1950-01-01&to=2100-12-31" })
        {
            using var response = await client.GetAsync(new Uri(wrong, UriKind.Relative));
            Assert.Equal((HttpStatusCode.Redirect, "/reports"), (response.StatusCode, response.Headers.Location?.ToString()));
        }
    }

    [DatabaseFact]
    public async Task A_view_is_made_changed_and_deleted_with_the_form()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.AddAsync(company, Revenue(Today, 100m, Guid.CreateVersion7(), "Hotel"));
        using var client = app.ClientAs(admin);
        const string edit = "/reports/Views/Edit";
        var fields = new Dictionary<string, string>
        {
            ["Name"] = string.Empty, ["Measure"] = "revenue", ["GroupBy"] = "contact", ["Period"] = "thisYear", ["Compare"] = "lastYear", ["Display"] = "bar", ["Shared"] = "true",
        };
        using (var refused = await client.PostFormAsync(edit, fields))
        {
            var html = WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            Assert.Contains("Gib der Ansicht einen Namen.", html, StringComparison.Ordinal);
        }

        fields["Name"] = "Umsatz nach Kunde";
        using var saved = await client.PostFormAsync(edit, fields);
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var run = saved.Headers.Location!.ToString();
        var page = await client.AssertPageAsync(run, "Umsatz nach Kunde");
        Assert.Contains("Ansicht gespeichert.", page, StringComparison.Ordinal);
        Assert.Contains("Hotel", page, StringComparison.Ordinal);
        Assert.Contains("Umsatz nach Kunde", await client.AssertPageAsync("/reports"), StringComparison.Ordinal);

        // the stored values are in the form again
        var id = run[^36..];
        var form = await client.AssertPageAsync(edit + "?id=" + id);
        Assert.Matches("name=\"GroupBy\"[^>]*value=\"contact\"|value=\"contact\"[^>]*name=\"GroupBy\"", form);
        fields["Id"] = id;
        fields["Revision"] = RevisionField().Match(form).Groups[1].Value;
        fields["Display"] = "line";
        using (var refused = await client.PostFormAsync(edit + "?id=" + id, fields))
        {
            Assert.Contains("Nimm die Linie f\u00fcr Monate und Quartale", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var deleted = await client.PostFormAsync(edit + "?id=" + id, new Dictionary<string, string> { ["Id"] = id, ["Revision"] = fields["Revision"] }, edit + "?id=" + id + "&handler=Delete"))
        {
            Assert.Equal((HttpStatusCode.Redirect, "/reports"), (deleted.StatusCode, deleted.Headers.Location?.ToString()));
        }

        Assert.Empty(await app.ViewsAsync(admin, v => v.ListAsync()));

        // the button that has everything read anew
        using var rebuilt = await client.PostFormAsync("/reports/Facts", new Dictionary<string, string>(), "/reports/Facts?handler=Rebuild");
        Assert.Equal(HttpStatusCode.Redirect, rebuilt.StatusCode);
        Assert.Contains("0 Belege gelesen, alles war schon da.", await client.AssertPageAsync("/reports/Facts"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_form_keeps_what_the_view_has_and_lets_go_of_a_filter()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var hotel = await app.CustomerAsync(admin, "Hotel");
        var box = await app.ItemAsync(admin, "Regalbox", 100m);
        await app.AddAsync(company, Revenue(Today, 100m, hotel, "Hotel", box.Id, "Regalbox"), Revenue(Today, 30m, Guid.CreateVersion7(), "Cafe"));
        var view = await app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = "Export", Definition = new ViewDefinition { ContactId = hotel, ItemId = box.Id, TaxCase = "export" } }));
        using var client = app.ClientAs(admin);
        var address = "/reports/Views/Edit?id=" + view.Id;
        var form = await client.AssertPageAsync(address);

        // both pickers can be emptied; the tax case is among the choices although no document has it
        foreach (var field in new[] { "ContactId", "ItemId" })
        {
            Assert.Matches("<div class=\"mat-picker\"[^>]* data-clearable[^>]*><input [^>]*name=\"" + field + "\"", form);
        }

        Assert.Contains("data-value=\"export\"", form, StringComparison.Ordinal);

        // emptied and saved, the view is about everyone again
        using var saved = await client.PostFormAsync(address, new Dictionary<string, string>
        {
            ["Id"] = view.Id.ToString("D"), ["Revision"] = RevisionField().Match(form).Groups[1].Value, ["Name"] = "Alle", ["Measure"] = "revenue", ["GroupBy"] = "contact", ["Period"] = "thisYear", ["Compare"] = "none",
            ["Display"] = "bar", ["ContactId"] = string.Empty, ["ItemId"] = string.Empty, ["TaxCase"] = string.Empty,
        });
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.Equal(["Hotel", "Cafe"], (await app.ViewsAsync(admin, v => v.RunAsync(view.Id))).Rows.Select(r => r.Name));
    }

    [DatabaseFact]
    public async Task On_a_phone_every_figure_keeps_its_name()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.AddAsync(company, Revenue(Today, 100m, Guid.CreateVersion7(), "Hotel", Guid.CreateVersion7(), "Regalbox"), Revenue(new(2025, 3, 1), 80m, Guid.CreateVersion7(), "Cafe", Guid.CreateVersion7(), "Kabel"));
        Task<ViewDto> SavedAsync(string name, string compare) =>
            app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = name, Definition = new ViewDefinition { GroupBy = ReportGroups.Contact, Period = "thisYear", Compare = compare } }));
        var compared = await SavedAsync("Vergleich", ReportCompares.LastYear);
        var shares = await SavedAsync("Anteile", ReportCompares.None);
        using var client = app.ClientAs(admin);

        // MatUi hides the name of a cell in the cards of a phone unless the cell keeps it
        foreach (var (address, cells) in new[] { ("/reports?period=year", 5), ("/reports/Views/Run?id=" + compared.Id, 9), ("/reports/Views/Run?id=" + shares.Id, 4), ("/reports/Facts", 2) })
        {
            var numbers = NumberCell().Matches(ChartTable().Replace(await client.AssertPageAsync(address), string.Empty)).Select(m => m.Value).ToList();
            Assert.Equal(cells, numbers.Count);
            Assert.All(numbers, cell => Assert.Matches("mat-table__keep-label.* data-label=\"[^\"]+\"|data-label=\"[^\"]+\".*mat-table__keep-label", cell));
        }

        // and a table that compares a running year says up to when
        Assert.Contains("2026 \u00b7 Vergleich bis zum selben Tag", await client.TextAsync("/reports/Views/Run?id=" + compared.Id), StringComparison.Ordinal);
        Assert.DoesNotContain("Vergleich bis zum selben Tag", await client.TextAsync("/reports/Views/Run?id=" + shares.Id), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Very_long_names_stay_whole_in_the_tables_and_short_in_the_chart()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var name = "Donaudampfschifffahrtselektrizit\u00e4tenhauptbetriebswerkbauunterbeamtengesellschaft " + new string('m', 200);
        await app.AddAsync(company, Revenue(Today, 98765432.10m, Guid.CreateVersion7(), name, Guid.CreateVersion7(), name));
        using var client = app.ClientAs(admin);
        foreach (var address in new[] { "/reports", "/reports/Facts" })
        {
            Assert.Contains(name, await client.AssertPageAsync(address), StringComparison.Ordinal);
        }

        var view = await app.ViewsAsync(admin, v => v.SaveAsync(new ViewInput { Name = new string('N', 100), Definition = new ViewDefinition { GroupBy = ReportGroups.Contact } }));
        var page = await client.AssertPageAsync("/reports/Views/Run?id=" + view.Id);
        Assert.Contains(name, page, StringComparison.Ordinal);
        Assert.DoesNotContain(name, Chart().Match(page).Value, StringComparison.Ordinal);
        Assert.Contains("Donaudampfschiff", Chart().Match(page).Value, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Ten_thousand_values_take_as_many_queries_as_ten()
    {
        var small = await app.CompanyAsync();
        var large = await app.CompanyAsync();
        await ManyAsync(small, 10);
        await ManyAsync(large, 10_000);
        Assert.Equal(10_000, await app.AsAsync(TestActors.Admin(large), sp => sp.GetRequiredService<ReportsDbContext>().Fact.CountAsync()));

        foreach (var address in new[] { "/reports?period=year", "/reports/Facts" })
        {
            var counts = new List<int>();
            foreach (var company in new[] { small, large })
            {
                using var client = app.ClientAs(TestActors.Admin(company));
                await client.AssertPageAsync(address);
                app.Queries.Take();
                await client.AssertPageAsync(address);
                counts.Add(app.Queries.Take());
            }

            Assert.Equal(counts[0], counts[1]);
            Assert.InRange(counts[1], 1, 12);
        }

        // and the database added up right: 1 to 10,000 cents, half of it this year
        var admin = TestActors.Admin(large);
        var summary = await app.ReportAsync(admin, r => r.SummaryAsync(Year));
        Assert.Equal((250050.00m, 250000.00m), (summary.Figures[0].Value!.Value, (await app.ReportAsync(admin, r => r.SummaryAsync(new PeriodInput { Kind = Domain.Reports.PeriodKind.Year, Day = new DateOnly(2025, 1, 1) }))).Figures[0].Value!.Value));
    }

    /// <summary>That many invoices with a line each, straight into the table: 0.01, 0.02 and so on, turn by turn this year and the last one, over 50 customers and 40 items.</summary>
    private Task ManyAsync(long company, int count) => app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<ReportsDbContext>().Database.ExecuteSqlAsync(
        $"""
        INSERT INTO reports."Fact" ("CompanyId", "Kind", "FactDate", "ComparedFrom", "DocumentType", "DocumentAppId", "Step", "Part", "Reference", "ContactAppId", "ContactName", "ItemAppId", "ItemNumber", "ItemName",
            "Quantity", "Amount", "Currency", "TaxCase", "TaxPercent", "Documents", "Stands", "AppId", "Revision", "CreateDate", "UpdateDate")
        SELECT {company}, 'Revenue', CASE WHEN n % 2 = 0 THEN DATE '2026-01-01' ELSE DATE '2025-01-01' END + (n % 160), CASE WHEN n % 2 = 0 THEN DATE '2026-01-01' ELSE DATE '2025-01-01' END + (n % 160), 'invoicing.invoice', gen_random_uuid(), 0, 1, 'RE-' || n,
            md5('c' || (n % 50))::uuid, 'Kunde ' || (n % 50), md5('i' || (n % 40))::uuid, 'A-' || (n % 40), 'Artikel ' || (n % 40), 1, n / 100.0, 'EUR', 'taxable', 19, 1, TRUE, gen_random_uuid(), 1, now(), now()
        FROM generate_series(1, {count}) n
        """));

    /// <summary>The value of a figure of the page.</summary>
    internal static decimal Figure(string html, string measure) =>
        decimal.Parse(Regex.Match(html, $"data-figure=\"{measure}\" data-value=\"([^\"]*)\"").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);

    private static string Href(string html, string id) => WebUtility.HtmlDecode(Regex.Match(html, $"<a[^>]*id=\"{id}\"[^>]*>").Value is var tag ? Regex.Match(tag, "href=\"([^\"]+)\"").Groups[1].Value : string.Empty);

    [GeneratedRegex("href=\"([^\"]+)\" data-figure=\"revenue\"")]
    private static partial Regex FigureLink();

    [GeneratedRegex("<td [^>]*class=\"[^\"]*mat-num[^>]*>")]
    private static partial Regex NumberCell();

    /// <summary>The table below a chart: it stays a table on a phone, with its heads.</summary>
    [GeneratedRegex("<(\\w+)[^>]* class=\"[^\"]*mat-chart__data.*?</\\1>", RegexOptions.Singleline)]
    private static partial Regex ChartTable();

    [GeneratedRegex("name=\"Revision\" value=\"([^\"]+)\"")]
    private static partial Regex RevisionField();

    [GeneratedRegex("<figure class=\"mat-chart\".*?</figure>", RegexOptions.Singleline)]
    private static partial Regex Chart();
}
