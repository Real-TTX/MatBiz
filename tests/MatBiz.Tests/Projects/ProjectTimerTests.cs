using MatBiz.Contracts;
using MatBiz.Contracts.Projects;
using MatBiz.Domain.Projects;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Projects;

/// <summary>The stopwatch (E-05): one per person, across midnight and the change of the clock, two clicks at once, and one that was forgotten.</summary>
[Collection(ProjectsCollection.Name)]
public sealed class ProjectTimerTests(ProjectsFactory app)
{
    [DatabaseFact]
    public async Task Across_midnight_each_day_gets_its_hours()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        app.GoTo(new DateTimeOffset(2026, 6, 15, 20, 40, 0, TimeSpan.Zero)); // 22:40 in Berlin
        await app.TimerAsync(admin, t => t.StartAsync(new TimerInput(project.Id, "Nachtschicht", false)));
        app.GoTo(new DateTimeOffset(2026, 6, 15, 23, 20, 0, TimeSpan.Zero)); // 01:20
        Assert.Equal((2.75m, false), ((await app.TimerAsync(admin, t => t.GetAsync()))!.Hours, (await app.TimerAsync(admin, t => t.GetAsync()))!.IsForgotten));
        var booked = await app.TimerAsync(admin, t => t.StopAsync());
        Assert.Equal([(Today, 1.25m), (Today.AddDays(1), 1.5m)], booked.Select(t => (t.WorkDate, t.Hours)));
        Assert.All(booked, t => Assert.Equal(("Nachtschicht", false), (t.Description, t.Billable)));
        Assert.Null(await app.TimerAsync(admin, t => t.GetAsync()));
    }

    [DatabaseFact]
    public async Task When_the_clock_changes_the_hours_that_passed_count()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        app.GoTo(new DateTimeOffset(2026, 10, 24, 21, 0, 0, TimeSpan.Zero)); // 23:00 in summer time
        await app.TimerAsync(admin, t => t.StartAsync(new TimerInput(project.Id)));
        app.GoTo(new DateTimeOffset(2026, 10, 25, 5, 0, 0, TimeSpan.Zero)); // 06:00 in winter time
        Assert.Equal([(new DateOnly(2026, 10, 24), 1m), (new DateOnly(2026, 10, 25), 7m)], (await app.TimerAsync(admin, t => t.StopAsync())).Select(t => (t.WorkDate, t.Hours)));
    }

    [DatabaseFact]
    public async Task Two_clicks_start_one_and_book_once()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var one = await app.ProjectAsync(admin);
        var two = await app.ProjectAsync(admin);
        var starts = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => CodeAsync(() => app.TimerAsync(admin, t => t.StartAsync(new TimerInput(i % 2 == 0 ? one.Id : two.Id))))));
        Assert.Equal([null, "timer_running", "timer_running", "timer_running"], starts.Order(StringComparer.Ordinal));
        app.GoTo(app.Clock.GetUtcNow().AddHours(2));
        var stops = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CodeAsync(() => app.TimerAsync(admin, t => t.StopAsync()))));
        Assert.Equal([null, "timer_not_running", "timer_not_running", "timer_not_running"], stops.Order(StringComparer.Ordinal));
        Assert.Equal(2m, (await app.StoredAsync(admin, one.Id)).BookedHours + (await app.StoredAsync(admin, two.Id)).BookedHours);

        // everybody has one of their own
        var other = await app.PersonAsync(company, "staff");
        await app.TimerAsync(admin, t => t.StartAsync(new TimerInput(one.Id)));
        await app.TimerAsync(other, t => t.StartAsync(new TimerInput(one.Id)));
        Assert.NotNull(await app.TimerAsync(other, t => t.GetAsync()));
    }

    [DatabaseFact]
    public async Task A_refused_stop_leaves_it_running_and_a_forgotten_one_is_only_thrown_away()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        await app.TimerAsync(admin, t => t.StartAsync(new TimerInput(project.Id)));
        app.GoTo(app.Clock.GetUtcNow().AddHours(3));
        await app.ChangeAsync(admin, project.Id, p => p with { Status = ProjectStatus.OnHold });
        Assert.Equal("project_closed", await CodeAsync(() => app.TimerAsync(admin, t => t.StopAsync())));
        Assert.NotNull(await app.TimerAsync(admin, t => t.GetAsync()));
        await app.ChangeAsync(admin, project.Id, p => p with { Status = ProjectStatus.Active });

        app.GoTo(app.Clock.GetUtcNow().AddDays(3));
        Assert.True((await app.TimerAsync(admin, t => t.GetAsync()))!.IsForgotten);
        Assert.Equal("timer_forgotten", await CodeAsync(() => app.TimerAsync(admin, t => t.StopAsync())));
        await app.TimerAsync(admin, async t =>
        {
            await t.DiscardAsync();
            return true;
        });
        Assert.Null(await app.TimerAsync(admin, t => t.GetAsync()));
        Assert.Equal(0m, (await app.StoredAsync(admin, project.Id)).BookedHours);
        Assert.Equal("no_person", await CodeAsync(() => app.TimerAsync(TestActors.System(company), t => t.StartAsync(new TimerInput(project.Id)))));
    }
}
