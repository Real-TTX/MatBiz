using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Projects;
using MatBiz.Domain.Projects;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Projects;
using MatBiz.Projects.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Projects;

/// <summary>Projects and the hours on them (E-05): what is taken, who sees and changes what, and that companies stay apart.</summary>
[Collection(ProjectsCollection.Name)]
public sealed class ProjectsTests(ProjectsFactory app)
{
    [DatabaseFact]
    public async Task Hours_are_booked_by_people_against_the_budget()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        Assert.Equal("end_before_start", await CodeAsync(() => app.ProjectAsync(admin, p => p with { StartDate = Today, EndDate = Today.AddDays(-1) })));
        var project = await app.ProjectAsync(admin, p => p with { BudgetHours = 10m });
        Assert.Equal(("P-00001", ProjectStatus.Active), (project.Number, project.Status));

        // an hour for nothing would become an hour at the price of the settings: free hours are not billable
        var free = await Assert.ThrowsAsync<BizException>(() => app.ChangeAsync(admin, project.Id, p => p with { HourlyRate = 0m }));
        Assert.Equal(("out_of_range", nameof(ProjectInput.HourlyRate), "projects.Error.HourlyRateZero"), (free.Code, free.Field, free.TextKey));

        // a key of another program is nobody: it says whose hours they are
        var key = TestActors.System(company);
        Assert.Equal("no_person", await CodeAsync(() => app.BookAsync(key, project.Id, 1m)));

        var six = await app.BookAsync(admin, project.Id, 6m, day: Today.AddDays(-1));
        await app.BookAsync(admin, project.Id, 2.5m, billable: false, day: Today.AddDays(-1));
        var stored = await app.StoredAsync(admin, project.Id);
        Assert.Equal((8.5m, 6m, 6m, 85, 540m, false), (stored.BookedHours, stored.BillableHours, stored.UnbilledHours, stored.UsedPercent, stored.Value, stored.IsOverBudget));

        Assert.Equal("day_full", await CodeAsync(() => app.BookAsync(admin, project.Id, 16m, day: Today.AddDays(-1))));
        Assert.Equal("invalid_hours", await CodeAsync(() => app.BookAsync(admin, project.Id, 0.1m)));
        Assert.Equal("too_far_ahead", await CodeAsync(() => app.BookAsync(admin, project.Id, 1m, day: Today.AddDays(8))));
        Assert.Equal("project_closed", await CodeAsync(async () =>
        {
            await app.ChangeAsync(admin, project.Id, p => p with { Status = ProjectStatus.Completed });
            await app.BookAsync(admin, project.Id, 1m);
        }));

        // a closed project: what is there can be corrected, but gets no more hours
        Assert.Equal("project_closed", await CodeAsync(() => app.UpdateAsync(admin, six, t => t with { Hours = 6.25m })));
        Assert.Equal(5.5m, (await app.UpdateAsync(admin, six, t => t with { Hours = 5.5m })).Hours);
        Assert.Equal("project_has_hours", await CodeAsync(() => app.ProjectsAsync(admin, async p =>
        {
            await p.DeleteAsync(project.Id);
            return true;
        })));
    }

    [DatabaseFact]
    public async Task Two_bookings_at_once_never_make_more_than_a_day()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var one = await app.ProjectAsync(admin);
        var two = await app.ProjectAsync(admin);
        var codes = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => CodeAsync(() => app.BookAsync(admin, i % 2 == 0 ? one.Id : two.Id, 10m))));
        Assert.Equal(2, codes.Count(c => c is null));
        Assert.All(codes.Where(c => c is not null), c => Assert.Equal("day_full", c));
        Assert.Equal(20m, (await app.StoredAsync(admin, one.Id)).BookedHours + (await app.StoredAsync(admin, two.Id)).BookedHours);
    }

    [DatabaseFact]
    public async Task Everybody_sees_their_own_hours_and_only_the_lead_those_of_others_and_the_money()
    {
        var company = await app.ProjectCompanyAsync();
        var lead = await app.PersonAsync(company, "manager");
        var anna = await app.PersonAsync(company, "staff");
        var bert = await app.PersonAsync(company, "staff");
        var viewer = await app.PersonAsync(company, "viewer");
        var project = await app.ProjectAsync(TestActors.Admin(company), p => p with { BudgetAmount = 900m, BudgetHours = 20m });
        var hers = await app.BookAsync(anna, project.Id, 3m, text: "Plan");
        var his = await app.BookAsync(bert, project.Id, 4m, text: "Kabel");

        // the sum is for everybody, the money is not
        var seen = await app.StoredAsync(anna, project.Id);
        Assert.Equal(7m, seen.BookedHours);
        Assert.Equal((null, null, null, null, null, null), (seen.HourlyRate, seen.Rate, seen.Value, seen.UnbilledValue, seen.BudgetAmount, seen.AmountPercent));
        Assert.Null((await app.ProjectsAsync(viewer, p => p.ListAsync(ListRequest.Default))).Items.Single().Value);
        Assert.Equal((630m, 70), ((await app.StoredAsync(lead, project.Id)).Value, (await app.StoredAsync(lead, project.Id)).AmountPercent));

        // each their own, the lead all of them; a filter by person does not open what is closed
        Assert.Equal([hers.Id], (await app.EntriesAsync(anna, project.Id)).Select(t => t.Id));
        Assert.Empty(await app.EntriesAsync(viewer, project.Id));
        Assert.Equal(2, (await app.EntriesAsync(lead, project.Id)).Count);
        Assert.DoesNotContain((await app.TimesAsync(anna, t => t.ListDefinitionAsync())).Filters, f => f.Name == TimeList.PersonFilter);
        var asked = new ListRequest { Filters = new Dictionary<string, string> { [TimeList.PersonFilter] = bert.PersonId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) } };
        Assert.DoesNotContain((await app.TimesAsync(anna, t => t.ListAsync(asked))).Items, t => t.PersonId == bert.PersonId);
        Assert.Equal(4m, await app.TimesAsync(lead, t => t.SumAsync(asked)));

        // the entry of somebody else is not there, whatever is asked
        Assert.Null(await app.TimesAsync(anna, t => t.GetAsync(his.Id)));
        Assert.Equal("not_found", await CodeAsync(() => app.UpdateAsync(anna, his, t => t with { Hours = 1m })));
        Assert.Equal("not_found", await CodeAsync(() => DeleteAsync(anna, his.Id)));
        Assert.Equal("forbidden", await CodeAsync(() => app.TimesAsync(anna, t => t.WeekAsync(Today, bert.PersonId))));
        Assert.Equal("forbidden", await CodeAsync(() => app.BookAsync(anna, project.Id, 1m, person: bert.PersonId)));
        Assert.Equal("forbidden", await CodeAsync(() => app.BookAsync(viewer, project.Id, 1m)));

        // the lead corrects it, and it stays his
        var changed = await app.UpdateAsync(lead, his, t => t with { Hours = 4.5m });
        Assert.Equal((bert.PersonId, 4.5m), (changed.PersonId, changed.Hours));
        Assert.Equal(bert.PersonId, (await app.BookAsync(lead, project.Id, 1m, person: bert.PersonId)).PersonId);
        Assert.Equal("not_member", await CodeAsync(() => app.BookAsync(lead, project.Id, 1m, person: 999_999)));
        Assert.Equal("conflict", await CodeAsync(() => app.UpdateAsync(bert, his, t => t with { Hours = 2m })));

        // one's own can go
        await DeleteAsync(anna, hers.Id);
        Assert.Equal(5.5m, (await app.StoredAsync(lead, project.Id)).BookedHours);
    }

    [DatabaseFact]
    public async Task Companies_stay_apart()
    {
        var first = await app.ProjectCompanyAsync();
        var second = await app.ProjectCompanyAsync();
        var (a, b) = (TestActors.Admin(first), TestActors.Admin(second));
        var project = await app.ProjectAsync(a);
        var entry = await app.BookAsync(a, project.Id, 20m);
        await app.TimerAsync(a, t => t.StartAsync(new TimerInput(project.Id)));

        Assert.Null(await app.ProjectsAsync(b, p => p.GetAsync(project.Id)));
        Assert.Null(await app.TimesAsync(b, t => t.GetAsync(entry.Id)));
        Assert.Equal(0, (await app.TimesAsync(b, t => t.ListAsync(ListRequest.Default))).Total);
        Assert.Equal("not_found", await CodeAsync(() => app.BookAsync(b, project.Id, 1m)));
        Assert.Equal("not_found", await CodeAsync(() => app.BillAsync(b, project.Id)));
        Assert.Equal("not_found", await CodeAsync(() => app.TimerAsync(b, t => t.StartAsync(new TimerInput(project.Id)))));
        Assert.Null(await app.TimerAsync(b, t => t.GetAsync()));

        // the numbers start anew, a customer of the other company is none here
        Assert.Equal("P-00001", (await app.ProjectAsync(b)).Number);
        Assert.Equal("contact_not_found", await CodeAsync(() => app.ProjectAsync(b, p => p with { ContactId = project.ContactId })));
        Assert.Equal((0m, 1), ((await app.ProjectsAsync(b, p => p.SummaryAsync())).UnbilledHours, (await app.ProjectsAsync(b, p => p.SummaryAsync())).Projects));
    }

    [DatabaseFact]
    public async Task Milestones_are_reached_and_opened_again()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        Assert.Equal("required", await CodeAsync(() => app.ProjectsAsync(admin, p => p.AddMilestoneAsync(project.Id, new MilestoneInput(" ")))));
        await app.ProjectsAsync(admin, p => p.AddMilestoneAsync(project.Id, new MilestoneInput("Abnahme", Today.AddDays(5))));
        var added = await app.ProjectsAsync(admin, p => p.AddMilestoneAsync(project.Id, new MilestoneInput("Plan", Today)));
        Assert.Equal(["Plan", "Abnahme"], added.Milestones.Select(m => m.Name));
        var plan = added.Milestones[0].Id;
        var done = await app.ProjectsAsync(admin, p => p.ToggleMilestoneAsync(project.Id, plan));

        // sent twice with one id it is there once
        var id = Guid.CreateVersion7();
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(3, (await app.ProjectsAsync(admin, p => p.AddMilestoneAsync(project.Id, new MilestoneInput("Aufmass") { Id = id }))).MilestoneCount);
        }

        await app.ProjectsAsync(admin, p => p.RemoveMilestoneAsync(project.Id, id));
        Assert.Equal((1, 2, Today), (done.MilestonesDone, done.MilestoneCount, done.Milestones.Single(m => m.Id == plan).DoneDate));
        Assert.Equal(0, (await app.ProjectsAsync(admin, p => p.ToggleMilestoneAsync(project.Id, plan))).MilestonesDone);
        Assert.Single((await app.ProjectsAsync(admin, p => p.RemoveMilestoneAsync(project.Id, plan))).Milestones);
        Assert.Equal("not_found", await CodeAsync(() => app.ProjectsAsync(admin, p => p.ToggleMilestoneAsync(project.Id, plan))));
        Assert.Equal("forbidden", await CodeAsync(() => app.ProjectsAsync(TestActors.Person(company, ProjectsFactory.Booking), p => p.AddMilestoneAsync(project.Id, new MilestoneInput("Nein")))));
    }

    [DatabaseFact]
    public async Task The_lists_find_what_they_are_asked_for()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var over = await app.ProjectAsync(admin, p => p with { Name = "Halle", BudgetHours = 2m });
        var money = await app.ProjectAsync(admin, p => p with { Name = "Saal", BudgetAmount = 100m });
        var quiet = await app.ProjectAsync(admin, p => p with { Name = "Keller", Status = ProjectStatus.OnHold });
        await app.BookAsync(admin, over.Id, 2.25m, billable: false);
        await app.BookAsync(admin, money.Id, 1.25m, day: new DateOnly(2026, 5, 20));

        Assert.Equal([over.Id, money.Id], await FindAsync(ProjectList.BudgetFilter, ProjectList.Over));
        Assert.Equal([money.Id], await FindAsync(ProjectList.BudgetFilter, ProjectList.Unbilled));
        Assert.Equal([over.Id, money.Id], await FindAsync(ProjectList.StatusFilter, ProjectList.Open));
        Assert.Equal([quiet.Id], await FindAsync(ProjectList.StatusFilter, nameof(ProjectStatus.OnHold)));
        Assert.Equal([quiet.Id], await FindAsync(ProjectList.ContactFilter, quiet.ContactId!.Value.ToString("D")));
        Assert.Equal(2, (await app.ProjectsAsync(admin, p => p.SummaryAsync())).OverBudget);

        // who sees no money is not told that the one over its amount is over
        var reader = TestActors.Person(company, ProjectsModule.Read);
        Assert.Equal([over.Id], (await app.ProjectsAsync(reader, p => p.ListAsync(Asking(ProjectList.BudgetFilter, ProjectList.Over)))).Items.Select(p => p.Id));
        Assert.Equal((1, null), ((await app.ProjectsAsync(reader, p => p.SummaryAsync())).OverBudget, (await app.ProjectsAsync(reader, p => p.SummaryAsync())).UnbilledValue));

        Assert.Equal(1.25m, await app.TimesAsync(admin, t => t.SumAsync(Asking("to", "2026-05-31"))));
        Assert.Equal(2.25m, await app.TimesAsync(admin, t => t.SumAsync(Asking("from", "2026-06-01"))));
        Assert.Equal(0m, await app.TimesAsync(admin, t => t.SumAsync(Asking("from", "gestern"))));
        Assert.Equal(1.25m, await app.TimesAsync(admin, t => t.SumAsync(Asking(TimeList.StateFilter, TimeList.Open))));

        // whom and what nobody knows has no hours, and an id is the same in capitals
        Assert.Equal(3.5m, await app.TimesAsync(admin, t => t.SumAsync(ListRequest.Default)));
        foreach (var (filter, value) in new[] { (TimeList.PersonFilter, "999999"), (TimeList.PersonFilter, "niemand"), (TimeList.ProjectFilter, Guid.NewGuid().ToString("D")), (TimeList.ProjectFilter, "keins") })
        {
            Assert.Equal((value, 0m), (value, await app.TimesAsync(admin, t => t.SumAsync(Asking(filter, value)))));
            Assert.Empty((await app.TimesAsync(admin, t => t.ListAsync(Asking(filter, value)))).Items);
            Assert.Empty(await ExportAsync(Asking(filter, value)));
        }

        var capitals = over.Id.ToString("D").ToUpperInvariant();
        Assert.Equal(2.25m, await app.TimesAsync(admin, t => t.SumAsync(Asking(TimeList.ProjectFilter, capitals))));
        Assert.Single(await ExportAsync(Asking(TimeList.ProjectFilter, capitals)));
        using var client = app.ClientAs(admin);
        Assert.Equal(0, (await client.GetJsonAsync<System.Text.Json.JsonElement>(ProjectsFactory.ProjectsApi + "times?person=999999")).GetProperty("matching").GetInt32());
        Assert.DoesNotContain(">Halle</a>", await client.AssertPageAsync("/projects/Times/All?person=999999"), StringComparison.Ordinal);
        Assert.Contains(">Halle</a>", await client.AssertPageAsync("/projects/Times/All?project=" + capitals), StringComparison.Ordinal);

        Task<List<TimeEntryDto>> ExportAsync(ListRequest request) => app.TimesAsync(admin, async t =>
        {
            var rows = new List<TimeEntryDto>();
            await foreach (var row in t.ExportAsync(request, CancellationToken.None))
            {
                rows.Add(row);
            }

            return rows;
        });

        static ListRequest Asking(string filter, string value) => new() { Filters = new Dictionary<string, string> { [filter] = value } };

        async Task<IEnumerable<Guid>> FindAsync(string filter, string value) =>
            (await app.ProjectsAsync(admin, p => p.ListAsync(Asking(filter, value)))).Items.OrderBy(p => p.Number, StringComparer.Ordinal).Select(p => p.Id);
    }

    [DatabaseFact]
    public async Task The_number_over_budget_is_the_length_of_the_list_behind_it()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        foreach (var (name, status) in new[] { ("Laufend", ProjectStatus.Active), ("Fertig", ProjectStatus.Completed), ("Pause", ProjectStatus.OnHold) })
        {
            var project = await app.ProjectAsync(admin, p => p with { Name = name, BudgetHours = 1m });
            await app.BookAsync(admin, project.Id, 2m);
            await app.ChangeAsync(admin, project.Id, p => p with { Status = status });
        }

        Assert.Equal(1, (await app.ProjectsAsync(admin, p => p.SummaryAsync())).OverBudget);
        using var client = app.ClientAs(admin);
        var tile = (await app.AsAsync(admin, sp => sp.GetRequiredService<IHome>().LoadAsync())).Tiles.Single(t => t.Id == "projects.hours");
        Assert.Equal("/projects?" + ProjectList.OpenAndOver, tile.Href);
        foreach (var address in new[] { tile.Href!, "/projects?status=open&budget=over&view=all" })
        {
            var html = await client.AssertPageAsync(address);
            Assert.Contains("/projects?status=open&budget=over&view=all", html, StringComparison.Ordinal);
            Assert.Contains(">Laufend</a>", html, StringComparison.Ordinal);
            Assert.DoesNotContain("Fertig", html, StringComparison.Ordinal);
            Assert.DoesNotContain(">Pause<", html, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task A_week_has_seven_days_from_monday_with_their_sums()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        await app.BookAsync(admin, project.Id, 2m); // Monday
        await app.BookAsync(admin, project.Id, 1.5m);
        await app.BookAsync(admin, project.Id, 4m, day: Today.AddDays(6)); // Sunday
        await app.BookAsync(admin, project.Id, 8m, day: Today.AddDays(-1)); // the Sunday before
        var week = await app.TimesAsync(admin, t => t.WeekAsync(Today.AddDays(6)));
        Assert.Equal((Today, 7.5m, 7), (week.Monday, week.Hours, week.Days.Count));
        Assert.Equal([3.5m, 0m, 0m, 0m, 0m, 0m, 4m], week.Days.Select(d => d.Hours));
        Assert.Equal(8m, (await app.TimesAsync(admin, t => t.WeekAsync(Today.AddDays(-1)))).Hours);
        Assert.Equal(0m, (await app.TimesAsync(admin, t => t.WeekAsync(DateOnly.MaxValue))).Hours);
    }

    private Task DeleteAsync(BizActor actor, Guid id) => app.TimesAsync(actor, async t =>
    {
        await t.DeleteAsync(id);
        return true;
    });
}
