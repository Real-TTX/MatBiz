using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Projects;
using MatBiz.Domain.Projects;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Projects.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH": the sound system of a hotel that runs, a caf\u00e9 whose budget is used up, a project of the company itself, and one that
/// comes. The hours of the last days are those of the test account.
/// </summary>
public sealed class ProjectsDemo(ProjectService projects, TimeService times, ModuleSwitchService modules, IItemReader items, IBizHost host) : IDemoData
{
    /// <summary>The key the project of the hotel is remembered under.</summary>
    public const string HotelKey = "projects.hotel";

    /// <summary>The key the test account's person id is remembered under (<c>AccountDemo</c> of the host).</summary>
    private const string AdminKey = "account.admin";

    public int Order => 280;

    public string Key => "projects";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.FindAppId("contacts." + DemoContext.Klangwerk.FirstCustomer) is not { } hotel)
        {
            return;
        }

        await modules.EnableAsync(ModuleIds.Projects, withRequirements: true, ct);
        if ((await projects.ListAsync(ListRequest.Default, ct)).Total > 0)
        {
            return;
        }

        var today = context.Today;
        var person = context.Find(AdminKey);
        var work = (await items.SearchAsync("L-00004", 5, ct: ct)).FirstOrDefault(i => i.Number == "L-00004" && i.Kind == ItemKind.Service);
        var sound = await projects.SaveAsync(
            new ProjectInput
            {
                Name = T("Hotel"), ContactId = hotel, ManagerId = person, StartDate = today.AddDays(-21), EndDate = today.AddDays(40), BudgetHours = 80m, BudgetAmount = 6400m, HourlyRate = 79m,
                ItemId = work?.AppId, Description = T("Hotel.Text"),
            },
            ct: ct);
        context.Remember(HotelKey, sound.Id);
        await projects.AddMilestoneAsync(sound.Id, new MilestoneInput(T("Hotel.Plan"), today.AddDays(-14)), ct);
        await projects.AddMilestoneAsync(sound.Id, new MilestoneInput(T("Hotel.Hall"), today.AddDays(6)), ct);
        var planned = await projects.AddMilestoneAsync(sound.Id, new MilestoneInput(T("Hotel.Handover"), today.AddDays(38)), ct);
        await projects.ToggleMilestoneAsync(sound.Id, planned.Milestones[0].Id, ct);

        var cafe = context.FindAppId("contacts.Caf\u00e9 Elbblick") is { } guest
            ? await projects.SaveAsync(new ProjectInput { Name = T("Cafe"), ContactId = guest, ManagerId = person, StartDate = today.AddDays(-30), EndDate = today.AddDays(5), BudgetHours = 12m, HourlyRate = 85m }, ct: ct)
            : null;
        var own = await projects.SaveAsync(new ProjectInput { Name = T("Shop"), StartDate = today.AddDays(-10), Description = T("Shop.Text") }, ct: ct);
        if (context.FindAppId("contacts.Plattenladen Ottensen") is { } records)
        {
            await projects.SaveAsync(new ProjectInput { Name = T("Records"), ContactId = records, Status = ProjectStatus.Planned, StartDate = today.AddDays(14), BudgetAmount = 2500m, HourlyRate = 79m }, ct: ct);
        }

        if (person is null)
        {
            return;
        }

        Task Book(ProjectDto project, int daysAgo, decimal hours, string text, bool billable = true) => times.BookAsync(
            new TimeInput { ProjectId = project.Id, WorkDate = today.AddDays(-daysAgo), Hours = hours, Description = T(text), Billable = billable, PersonId = person }, ct);

        await Book(sound, 15, 6m, "Hotel.Work.Plan");
        await Book(sound, 9, 7.5m, "Hotel.Work.Cables");
        await Book(sound, 8, 8m, "Hotel.Work.Cables");
        await Book(sound, 2, 5.5m, "Hotel.Work.Speakers");
        await Book(sound, 1, 1m, "Hotel.Work.Talk", billable: false);
        await Book(sound, 0, 3.25m, "Hotel.Work.Speakers");
        await Book(own, 1, 2m, "Shop.Work", billable: false);
        await Book(own, 0, 1.5m, "Shop.Work", billable: false);
        if (cafe is not null)
        {
            await Book(cafe, 13, 7m, "Cafe.Work");
            await Book(cafe, 6, 6.5m, "Cafe.Work.Again");
        }
    }

    private string T(string key) => Text.In(host.Actor.Language, "projects.Demo." + key);
}
