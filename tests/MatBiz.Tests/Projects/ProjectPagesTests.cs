using System.Net;
using MatBiz.Contracts.Projects;
using MatBiz.Projects;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Projects;

/// <summary>The pages of the module (E-05): from the project over the hours to the draft of the invoice, and what those see who may do less.</summary>
[Collection(ProjectsCollection.Name)]
public sealed class ProjectPagesTests(ProjectsFactory app)
{
    [DatabaseFact]
    public async Task From_the_project_to_the_invoice()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin);
        using var client = app.ClientAs(admin);
        Assert.Contains("Noch kein Projekt", await client.AssertPageAsync("/projects", "Projekte"), StringComparison.Ordinal);
        Assert.Contains(contact.ToString(), await client.AssertPageAsync($"/projects/Edit?contact={contact}"), StringComparison.Ordinal);

        var form = new Dictionary<string, string> { ["Name"] = "Halle 4", ["ContactId"] = contact.ToString(), ["Status"] = "Active", ["BudgetHours"] = "10", ["HourlyRate"] = "90.5" };
        using (var wrong = await client.PostFormAsync("/projects/Edit", new Dictionary<string, string>(form) { ["StartDate"] = "2026-06-15", ["EndDate"] = "2026-06-14" }))
        {
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.Contains("Das Ende liegt vor dem Beginn.", WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var free = await client.PostFormAsync("/projects/Edit", new Dictionary<string, string>(form) { ["HourlyRate"] = "0" }))
        {
            Assert.Equal(HttpStatusCode.OK, free.StatusCode);
            Assert.Contains("Buche kostenlose Stunden als nicht abrechenbar.", WebUtility.HtmlDecode(await free.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        string details;
        using (var made = await client.PostFormAsync("/projects/Edit", form))
        {
            Assert.Equal(HttpStatusCode.Redirect, made.StatusCode);
            details = made.Headers.Location!.ToString();
        }

        var id = Guid.Parse(details.Split("id=")[1]);
        Assert.Equal((10m, 90.5m), ((await app.StoredAsync(admin, id)).BudgetHours, (await app.StoredAsync(admin, id)).HourlyRate));

        // by hand, with a refusal first
        var time = new Dictionary<string, string> { ["ProjectId"] = id.ToString(), ["WorkDate"] = "2026-06-15", ["Hours"] = "1.3", ["Description"] = "Kabel", ["Billable"] = "true" };
        using (var refused = await client.PostFormAsync("/projects/Times", time, "/projects/Times?handler=Book"))
        {
            Assert.Contains("Gib Viertelstunden", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        time["Hours"] = "8.5";
        await PostAsync("/projects/Times", time, "/projects/Times?handler=Book", "/projects/Times?week=2026-06-15");

        // with the stopwatch
        await PostAsync("/projects/Times", new Dictionary<string, string> { ["ProjectId"] = id.ToString(), ["Description"] = "Aufbau", ["Billable"] = "true" }, "/projects/Times?handler=Start", "/projects/Times");
        Assert.Contains("data-timer=\"running\"", await client.TextAsync("/projects/Times"), StringComparison.Ordinal);
        app.GoTo(app.Clock.GetUtcNow().AddMinutes(30));
        await PostAsync("/projects/Times", [], "/projects/Times?handler=Stop", "/projects/Times?week=2026-06-15");
        var week = await client.AssertPageAsync("/projects/Times", "Meine Stunden");
        Assert.Contains("9 h in dieser Woche", week.Replace('\u00a0', ' '), StringComparison.Ordinal);

        // the project shows them, and its tabs
        Assert.Contains("data-percent=\"90\"", await client.AssertPageAsync(details, "Halle 4"), StringComparison.Ordinal);
        await PostAsync(details + "&tab=milestones", new Dictionary<string, string> { ["Id"] = id.ToString(), ["Name"] = "Abnahme", ["DueDate"] = "2026-06-10" }, details + "&handler=Milestone", details + "&tab=milestones");
        Assert.Contains("data-milestone=\"open\"", await client.TextAsync(details + "&tab=milestones"), StringComparison.Ordinal);
        Assert.Contains("Aufbau", await client.AssertPageAsync(details + "&tab=times"), StringComparison.Ordinal);
        Assert.Contains("data-project-bill", await client.AssertPageAsync(details + "&tab=billing"), StringComparison.Ordinal);
        Assert.Contains("Halle 4", await client.AssertPageAsync("/projects"), StringComparison.Ordinal);
        Assert.Contains("Halle 4", await client.AssertPageAsync($"/projects?contact={contact}"), StringComparison.Ordinal);
        Assert.Contains("Halle 4", await client.AssertPageAsync($"/projects/Contact?id={contact}"), StringComparison.Ordinal);
        Assert.Contains("Aufbau", await client.AssertPageAsync("/projects/Times/All"), StringComparison.Ordinal);
        Assert.Contains("Aufbau", await client.AssertPageAsync($"/projects/Times/All?project={id}&from=2026-06-01"), StringComparison.Ordinal);

        // the hours change on their own page
        var entry = (await app.EntriesAsync(admin, id)).Single(t => t.Description == "Aufbau");
        var edit = $"/projects/Times/Edit?id={entry.Id}&origin=project";
        await client.AssertPageAsync(edit);
        time = new Dictionary<string, string>
        {
            ["Id"] = entry.Id.ToString(), ["Revision"] = entry.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture), ["ProjectId"] = id.ToString(), ["Person"] = "1", ["WorkDate"] = "2026-06-12",
            ["Hours"] = "0.75", ["Description"] = "Aufbau", ["Billable"] = "false",
        };
        await PostAsync(edit, time, edit, details + "&tab=times");
        Assert.Equal((9.25m, 8.5m), ((await app.StoredAsync(admin, id)).BookedHours, (await app.StoredAsync(admin, id)).BillableHours));

        // the draft; the second click finds it
        var bill = $"/projects/Bill?id={id}";
        var preview = await client.AssertPageAsync(bill);
        Assert.Contains("769,25", preview, StringComparison.Ordinal);
        var shown = Assert.Single(System.Text.RegularExpressions.Regex.Matches(preview, "name=\"Shown\" value=\"([^\"]+)\"")).Groups[1].Value;
        string opened;
        using (var made = await client.PostFormAsync(bill, new Dictionary<string, string> { ["Id"] = id.ToString(), ["Grouping"] = "PerPerson", ["Shown"] = shown }))
        {
            opened = made.Headers.Location!.ToString();
            Assert.StartsWith("/Open/invoicing.invoice/", opened, StringComparison.Ordinal);
        }

        Assert.Equal(1, await app.InvoiceCountAsync(admin));
        Assert.Contains(opened, await client.AssertPageAsync(bill), StringComparison.Ordinal);
        Assert.Contains("data-run=\"Drafted\"", await client.AssertPageAsync(details + "&tab=billing"), StringComparison.Ordinal);

        async Task PostAsync(string page, Dictionary<string, string> fields, string address, string target)
        {
            using var response = await client.PostFormAsync(page, fields, address);
            Assert.Equal((HttpStatusCode.Redirect, target), (response.StatusCode, response.Headers.Location?.ToString()));
        }
    }

    [DatabaseFact]
    public async Task Who_may_do_less_sees_less()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin, p => p with { BudgetAmount = 777m });
        await app.BookAsync(admin, project.Id, 4m, text: "Geheim");
        using var client = app.ClientAs(TestActors.Person(company, ProjectsFactory.Booking));
        foreach (var page in new[]
                 {
                     "/projects", $"/projects/Details?id={project.Id}", $"/projects/Details?id={project.Id}&tab=times", $"/projects/Details?id={project.Id}&tab=billing", "/projects/Times", "/projects/Times/All",
                     $"/projects/Times/Edit?project={project.Id}&origin=project",
                 })
        {
            var html = await client.AssertPageAsync(page);
            Assert.DoesNotContain("Geheim", html, StringComparison.Ordinal);
            Assert.DoesNotContain("777,00", html, StringComparison.Ordinal);
            Assert.DoesNotContain("/projects/Edit", html, StringComparison.Ordinal);
            Assert.DoesNotContain("tab=billing", html, StringComparison.Ordinal);
        }

        foreach (var page in new[] { "/projects/Edit", $"/projects/Edit?id={project.Id}", $"/projects/Bill?id={project.Id}" })
        {
            using var refused = await client.GetAsync(new Uri(page, UriKind.Relative));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using var reader = app.ClientAs(TestActors.Person(company, ProjectsModule.Read));
        await reader.AssertPageAsync($"/projects/Details?id={project.Id}");
        using var none = await reader.GetAsync(new Uri("/projects/Times", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Forbidden, none.StatusCode);
    }
}
