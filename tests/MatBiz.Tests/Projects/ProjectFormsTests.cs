using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Projects;
using MatBiz.Domain.Projects;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Documents.Editing;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Projects;

/// <summary>The forms of the module (E-05): sent twice they make one record, the billing page bills what stands in its fields, and what a form starts with can be saved.</summary>
[Collection(ProjectsCollection.Name)]
public sealed partial class ProjectFormsTests(ProjectsFactory app)
{
    [DatabaseFact]
    public async Task Hours_sent_twice_are_booked_once()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        using var client = app.ClientAs(admin);
        foreach (var (page, address, target) in new[]
                 {
                     ("/projects/Times", "/projects/Times?handler=Book", "/projects/Times?week=2026-06-15"),
                     ($"/projects/Times/Edit?project={project.Id}&origin=project", $"/projects/Times/Edit?project={project.Id}&origin=project", $"/projects/Details?id={project.Id}&tab=times"),
                 })
        {
            // thirteen hours fit into the day once: the second time must not speak of a full day, but go where the first one went
            var form = new Dictionary<string, string>
            {
                ["Key"] = Hidden(await client.TextAsync(page), "Key"), ["ProjectId"] = project.Id.ToString(), ["WorkDate"] = "2026-06-15", ["Hours"] = "13", ["Description"] = "Aufbau", ["Billable"] = "true",
            };
            for (var i = 0; i < 2; i++)
            {
                using var sent = await client.PostFormAsync(page, form, address);
                Assert.Equal((HttpStatusCode.Redirect, target), (sent.StatusCode, sent.Headers.Location?.ToString()));
            }

            var entry = Assert.Single(await app.EntriesAsync(admin, project.Id));
            Assert.Equal((13m, form["Key"]), (entry.Hours, entry.Id.ToString()));

            // the entry is gone, and the old form comes back: it is not swallowed, a new id lets it through
            await DeleteAsync(admin, entry.Id);
            using (var gone = await client.PostFormAsync(page, form, address))
            {
                var html = WebUtility.HtmlDecode(await gone.Content.ReadAsStringAsync());
                Assert.Equal(HttpStatusCode.OK, gone.StatusCode);
                Assert.Contains("Speichere es noch einmal.", html, StringComparison.Ordinal);
                Assert.NotEqual(form["Key"], Hidden(html, "Key"));
                form["Key"] = Hidden(html, "Key");
            }

            using (var again = await client.PostFormAsync(page, form, address))
            {
                Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
            }

            await DeleteAsync(admin, Assert.Single(await app.EntriesAsync(admin, project.Id)).Id);
        }
    }

    [DatabaseFact]
    public async Task A_refused_form_keeps_its_id_and_two_at_once_book_once()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        using var client = app.ClientAs(admin);
        var form = new Dictionary<string, string>
        {
            ["Key"] = Hidden(await client.TextAsync("/projects/Times"), "Key"), ["ProjectId"] = project.Id.ToString(), ["WorkDate"] = "2026-06-15", ["Hours"] = "1.3", ["Billable"] = "true",
        };
        using (var refused = await client.PostFormAsync("/projects/Times", form, "/projects/Times?handler=Book"))
        {
            Assert.Equal(form["Key"], Hidden(WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), "Key"));
        }

        form["Hours"] = "1.5";
        var sent = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            using var response = await client.PostFormAsync("/projects/Times", form, "/projects/Times?handler=Book");
            return response.Headers.Location?.ToString();
        }));
        Assert.All(sent, target => Assert.Equal("/projects/Times?week=2026-06-15", target));
        Assert.Equal(1.5m, (await app.StoredAsync(admin, project.Id)).BookedHours);
    }

    [DatabaseFact]
    public async Task A_project_and_a_milestone_sent_twice_are_there_once()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var form = new Dictionary<string, string> { ["Key"] = Hidden(await client.TextAsync("/projects/Edit"), "Key"), ["Name"] = "Halle 4", ["Status"] = "Active" };
        var details = $"/projects/Details?id={form["Key"]}";
        for (var i = 0; i < 2; i++)
        {
            using var sent = await client.PostFormAsync("/projects/Edit", form);
            Assert.Equal((HttpStatusCode.Redirect, details), (sent.StatusCode, sent.Headers.Location?.ToString()));
        }

        Assert.Equal(1, (await app.ProjectsAsync(admin, p => p.SummaryAsync())).Projects);
        Assert.Equal("P-00002", (await app.ProjectAsync(admin)).Number);

        var tab = details + "&tab=milestones";
        var milestone = new Dictionary<string, string> { ["Id"] = form["Key"], ["Key"] = Hidden(await client.TextAsync(tab), "Key"), ["Name"] = "Abnahme" };
        for (var i = 0; i < 2; i++)
        {
            using var sent = await client.PostFormAsync(tab, milestone, details + "&handler=Milestone");
            Assert.Equal((HttpStatusCode.Redirect, tab), (sent.StatusCode, sent.Headers.Location?.ToString()));
        }

        Assert.Equal(milestone["Key"], Assert.Single((await app.StoredAsync(admin, Guid.Parse(form["Key"]))).Milestones).Id.ToString());
    }

    [DatabaseFact]
    public async Task The_billing_page_bills_what_stands_in_its_fields_and_shows_it_first()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        await app.BookAsync(admin, project.Id, 4m, day: new DateOnly(2026, 5, 29));
        await app.BookAsync(admin, project.Id, 2m, day: new DateOnly(2026, 6, 10));
        using var client = app.ClientAs(admin);
        var page = $"/projects/Bill?id={project.Id}";
        var html = await client.AssertPageAsync(page);
        Assert.Contains("540,00", html, StringComparison.Ordinal);

        // the end of May typed, and the draft at once: nothing is made, the page shows May first
        var form = new Dictionary<string, string> { ["Id"] = project.Id.ToString(), ["Shown"] = Hidden(html, "Shown"), ["From"] = string.Empty, ["To"] = "2026-05-31", ["Grouping"] = "PerPerson" };
        html = await SendAsync();
        Assert.Contains("data-bill-changed", html, StringComparison.Ordinal);
        Assert.Contains("360,00", html, StringComparison.Ordinal);
        Assert.DoesNotContain("540,00", html, StringComparison.Ordinal);
        Assert.Equal("2026-05-31", Hidden(html, "To"));
        Assert.Equal(0, await app.InvoiceCountAsync(admin));

        // another way to make lines is another draft too, and so are hours somebody booked meanwhile
        form["Shown"] = Hidden(html, "Shown");
        form["Grouping"] = "PerEntry";
        html = await SendAsync();
        Assert.Contains("data-bill-changed", html, StringComparison.Ordinal);
        form["Shown"] = Hidden(html, "Shown");
        await app.BookAsync(admin, project.Id, 1m, day: new DateOnly(2026, 5, 28));
        html = await SendAsync();
        Assert.Contains("data-bill-changed", html, StringComparison.Ordinal);
        Assert.Equal(0, await app.InvoiceCountAsync(admin));

        // what was seen is billed: the hours of May, those of June stay open
        form["Shown"] = Hidden(html, "Shown");
        for (var i = 0; i < 2; i++)
        {
            using var made = await client.PostFormAsync(page, form);
            Assert.StartsWith("/Open/invoicing.invoice/", made.Headers.Location?.ToString(), StringComparison.Ordinal);
        }

        var run = Assert.Single(await app.RunsAsync(admin, project.Id));
        Assert.Equal((5m, new DateOnly(2026, 5, 28), new DateOnly(2026, 5, 29), TimeGrouping.PerEntry), (run.Hours, run.FromDate, run.ToDate, run.Grouping));
        Assert.Equal(2m, (await app.StoredAsync(admin, project.Id)).UnbilledHours);

        // the preview keeps the fields in the address, and nothing else
        using (var preview = await client.PostFormAsync(page, form, page + "&handler=Preview"))
        {
            Assert.Equal(page + "&to=2026-05-31&grouping=PerEntry", preview.Headers.Location?.ToString());
        }

        async Task<string> SendAsync()
        {
            using var response = await client.PostFormAsync(page, form);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        }
    }

    [DatabaseFact]
    public async Task A_forgotten_stopwatch_says_when_it_started_and_fills_the_form()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        app.GoTo(new DateTimeOffset(2026, 6, 14, 22, 12, 0, TimeSpan.Zero)); // a quarter past midnight in Berlin: already Monday
        await app.TimerAsync(admin, t => t.StartAsync(new TimerInput(project.Id, "Kabel gezogen", false)));
        app.GoTo(new DateTimeOffset(2026, 6, 16, 7, 0, 0, TimeSpan.Zero));
        using var client = app.ClientAs(admin);
        var html = await client.AssertPageAsync("/projects/Times");
        Assert.Contains("Mo, 15.06.2026, 00:12", html, StringComparison.Ordinal);
        Assert.Equal(("2026-06-15", "Kabel gezogen", project.Id.ToString()), (Hidden(html, "WorkDate"), Hidden(html, "Description"), Hidden(html, "ProjectId")));
        Assert.Equal(new DateOnly(2026, 6, 15), (await app.TimerAsync(admin, t => t.GetAsync()))!.Day);

        // what somebody typed stays, also when it is refused
        using var refused = await client.PostFormAsync(
            "/projects/Times", new Dictionary<string, string> { ["ProjectId"] = project.Id.ToString(), ["WorkDate"] = "2026-06-12", ["Hours"] = "0.1", ["Description"] = "Anderes" }, "/projects/Times?handler=Book");
        html = WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync());
        Assert.Equal(("2026-06-12", "Anderes"), (Hidden(html, "WorkDate"), Hidden(html, "Description")));
    }

    [DatabaseFact]
    public async Task A_new_project_is_led_by_its_maker_only_when_they_are_a_member()
    {
        var company = await app.ProjectCompanyAsync();

        // an administrator of the installation works here without being a member
        var admin = TestActors.Admin(company);
        using (var client = app.ClientAs(admin))
        {
            Assert.Equal(string.Empty, EditorForms.FormOf(await client.AssertPageAsync("/projects/Edit"), "project-form")["ManagerId"]);
        }

        var lead = await app.PersonAsync(company, "manager");
        using (var client = app.ClientAs(lead))
        {
            Assert.Equal(lead.PersonId!.Value.ToString(CultureInfo.InvariantCulture), EditorForms.FormOf(await client.AssertPageAsync("/projects/Edit"), "project-form")["ManagerId"]);
        }
    }

    [DatabaseFact]
    public async Task The_way_back_and_the_sum_of_a_day_are_readable()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin, p => p with { Name = "Halle 4" });
        await app.BookAsync(admin, project.Id, 5.5m);
        using var client = app.ClientAs(admin);

        // the day and its sum are two things, for the eye and for the ear
        var divider = DividerTag().Match(await client.AssertPageAsync("/projects/Times")).Groups[1].Value;
        Assert.Equal("Mo, 15.06.2026: 5,5\u00a0h", Tag().Replace(divider, string.Empty).Trim());
        Assert.Contains("mat-ms-auto", divider, StringComparison.Ordinal);

        // hours booked from the project lead back to it
        Assert.Contains($"href=\"/projects/Details?id={project.Id}&tab=times\">Halle 4<", await client.AssertPageAsync($"/projects/Times/Edit?project={project.Id}&origin=project"), StringComparison.Ordinal);
    }

    private Task DeleteAsync(BizActor actor, Guid id) => app.TimesAsync(actor, async t =>
    {
        await t.DeleteAsync(id);
        return true;
    });

    /// <summary>The value of the field <paramref name="name"/> in the page.</summary>
    private static string Hidden(string html, string name)
    {
        var tag = InputTag().Matches(html).Select(m => m.Value).First(t => t.Contains($" name=\"{name}\"", StringComparison.Ordinal));
        return ValueField().Match(tag) is { Success: true } value ? value.Groups[1].Value : string.Empty;
    }

    [GeneratedRegex("<input\\b[^>]*>")]
    private static partial Regex InputTag();

    [GeneratedRegex("\\bvalue=\"([^\"]*)\"")]
    private static partial Regex ValueField();

    [GeneratedRegex("<li class=\"mat-itemlist__divider\"[^>]*>(.*?)</li>", RegexOptions.Singleline)]
    private static partial Regex DividerTag();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tag();
}
