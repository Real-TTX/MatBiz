using MatBiz.Contracts.Projects;
using MatBiz.Projects;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Projects;

/// <summary>When a budget says that it is nearly used (E-05).</summary>
[Collection(ProjectsCollection.Name)]
public sealed class ProjectBudgetTests(ProjectsFactory app)
{
    [DatabaseFact]
    public async Task Crossing_the_threshold_is_one_event()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin, p => p with { BudgetHours = 10m });
        await app.BookAsync(admin, project.Id, 7.75m);
        Assert.Empty(await ToldAsync(company));
        var entry = await app.BookAsync(admin, project.Id, 0.25m);
        var told = Assert.Single(await ToldAsync(company));
        Assert.Equal((project.Id, 80, 80, null), (told.Id, told.Threshold, told.HoursPercent, told.AmountPercent));

        // more hours, and down and up again: nothing new
        await app.BookAsync(admin, project.Id, 1m);
        entry = await app.UpdateAsync(admin, entry, t => t with { Hours = 0.5m });
        await app.TimesAsync(admin, async t =>
        {
            await t.DeleteAsync(entry.Id);
            return true;
        });
        await app.BookAsync(admin, project.Id, 3m);
        Assert.Single(await ToldAsync(company));

        // a bigger budget is a new one
        await app.ChangeAsync(admin, project.Id, p => p with { BudgetHours = 20m });
        Assert.Single(await ToldAsync(company));
        await app.BookAsync(admin, project.Id, 4.25m);
        Assert.Equal(2, (await ToldAsync(company)).Count);
    }

    [DatabaseFact]
    public async Task Bookings_at_once_tell_once()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin, p => p with { BudgetHours = 4m });
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => app.BookAsync(admin, project.Id, 1m)));
        Assert.Equal((6m, true), ((await app.StoredAsync(admin, project.Id)).BookedHours, (await app.StoredAsync(admin, project.Id)).IsOverBudget));
        Assert.Single(await ToldAsync(company));
    }

    [DatabaseFact]
    public async Task Money_counts_the_billable_hours_and_the_setting_says_when()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        await app.ConfigureAsync(company, (ProjectsModule.HourlyRateKey, "100"), (ProjectsModule.BudgetWarnKey, "50"));
        var project = await app.ProjectAsync(admin, p => p with { HourlyRate = null, BudgetAmount = 1000m });
        await app.BookAsync(admin, project.Id, 9m, billable: false);
        await app.BookAsync(admin, project.Id, 4.75m);
        Assert.Empty(await ToldAsync(company));
        await app.BookAsync(admin, project.Id, 0.25m);
        var told = Assert.Single(await ToldAsync(company));
        Assert.Equal((50, null, 50), (told.Threshold, told.HoursPercent, told.AmountPercent));
        var stored = await app.StoredAsync(admin, project.Id);
        Assert.Equal((null, 100m, 500m, 50), (stored.HourlyRate, stored.Rate, stored.Value, stored.AmountPercent));

        // 0 is never
        await app.ConfigureAsync(company, (ProjectsModule.BudgetWarnKey, "0"));
        var quiet = await app.ProjectAsync(admin, p => p with { BudgetHours = 1m });
        await app.BookAsync(admin, quiet.Id, 3m);
        Assert.Single(await ToldAsync(company));
    }

    private Task<List<BudgetEvent>> ToldAsync(long company) => app.ToldAsync<BudgetEvent>(company, ProjectsEvents.BudgetReached);
}
