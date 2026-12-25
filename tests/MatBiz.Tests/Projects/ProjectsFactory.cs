using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Projects;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Projects;
using MatBiz.Projects.Business;
using MatBiz.Projects.Data;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Notifications;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Projects;

/// <summary>
/// The app of the tests of projects and hours (E-05): the module with the real invoices and contacts. Its clock goes where a test says (<see cref="GoTo"/>), also back; every
/// test has a company of its own. Events go out when a test says so (<see cref="DispatchAsync"/>).
/// </summary>
public sealed class ProjectsFactory : InvoicingFactory
{
    /// <summary>The API of the module.</summary>
    public const string ProjectsApi = "/api/apps/v1/projects/";

    /// <summary>The rights of somebody who books hours.</summary>
    public static readonly string[] Booking = [ProjectsModule.Read, ProjectsModule.Book];

    /// <summary>The clock at ten in the morning (UTC) of <paramref name="day"/>.</summary>
    public void GoTo(DateOnly day) => GoTo(new DateTimeOffset(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));

    /// <summary>The clock at <paramref name="moment"/>.</summary>
    public void GoTo(DateTimeOffset moment) => Clock.AdjustTime(moment);

    /// <summary>A company with the module on, on 15 June 2026.</summary>
    public async Task<long> ProjectCompanyAsync()
    {
        GoTo(Today);
        var company = await CompanyAsync("Projekt");
        await AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Projects, withRequirements: true));
        return company;
    }

    /// <summary>A person of <paramref name="company"/> with the role <paramref name="role"/>, as it acts there.</summary>
    public async Task<BizActor> PersonAsync(long company, string role)
    {
        var account = await CreatePersonAsync(company, role);
        while (account.PersonId <= TestActors.PersonId)
        {
            // the first accounts of a database have the ids of the actors of the tests
            account = await CreatePersonAsync(company, role);
        }

        return await this.ActorAsync(account, new TestCompany(company, Guid.Empty, string.Empty));
    }

    public Task<T> ProjectsAsync<T>(BizActor actor, Func<ProjectService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<ProjectService>()));

    public Task<T> TimesAsync<T>(BizActor actor, Func<TimeService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<TimeService>()));

    public Task<T> TimerAsync<T>(BizActor actor, Func<TimerService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<TimerService>()));

    public Task<T> BillingAsync<T>(BizActor actor, Func<ProjectBillingService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<ProjectBillingService>()));

    /// <summary>A running project for a new customer at 90.00 an hour; <paramref name="change"/> makes another one of it.</summary>
    public async Task<ProjectDto> ProjectAsync(BizActor actor, Func<ProjectInput, ProjectInput>? change = null)
    {
        var input = new ProjectInput { Name = "Umbau", ContactId = await CustomerAsync(actor), HourlyRate = 90m };
        return await ProjectsAsync(actor, p => p.SaveAsync(change?.Invoke(input) ?? input));
    }

    /// <summary>A project as it is stored now.</summary>
    public async Task<ProjectDto> StoredAsync(BizActor actor, Guid id) => (await ProjectsAsync(actor, p => p.GetAsync(id)))!;

    /// <summary>Changes a project as it is stored now.</summary>
    public async Task<ProjectDto> ChangeAsync(BizActor actor, Guid id, Func<ProjectInput, ProjectInput> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var p = await StoredAsync(actor, id);
        var input = new ProjectInput
        {
            Revision = p.Revision, Name = p.Name, Status = p.Status, ContactId = p.ContactId, ManagerId = p.ManagerId, StartDate = p.StartDate, EndDate = p.EndDate, BudgetHours = p.BudgetHours,
            BudgetAmount = p.BudgetAmount, HourlyRate = p.HourlyRate, ItemId = p.ItemId, Description = p.Description,
        };
        return await ProjectsAsync(actor, s => s.SaveAsync(change(input), id));
    }

    /// <summary>Books hours of the one who acts, today when no day is given.</summary>
    public Task<TimeEntryDto> BookAsync(BizActor actor, Guid project, decimal hours, bool billable = true, DateOnly? day = null, string? text = null, long? person = null) =>
        TimesAsync(actor, t => t.BookAsync(new TimeInput { ProjectId = project, Hours = hours, Billable = billable, WorkDate = day, Description = text, PersonId = person }));

    /// <summary>Changes an entry as it is stored now.</summary>
    public Task<TimeEntryDto> UpdateAsync(BizActor actor, TimeEntryDto entry, Func<TimeInput, TimeInput> change)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(change);
        return TimesAsync(actor, t => t.UpdateAsync(entry.Id, change(new TimeInput
        {
            Revision = entry.Revision, ProjectId = entry.ProjectId, WorkDate = entry.WorkDate, Hours = entry.Hours, Description = entry.Description, Billable = entry.Billable,
        })));
    }

    /// <summary>Every entry of a project, the oldest first.</summary>
    public async Task<List<TimeEntryDto>> EntriesAsync(BizActor actor, Guid project) =>
    [
        .. (await TimesAsync(actor, t => t.ListAsync(new ListRequest { PageSize = 200, Filters = new Dictionary<string, string> { [TimeList.ProjectFilter] = project.ToString("D") } }))).Items
            .OrderBy(t => t.WorkDate).ThenBy(t => t.Id),
    ];

    /// <summary>Bills what is open.</summary>
    public Task<BillingResultDto> BillAsync(BizActor actor, Guid project, BillingInput? input = null) => BillingAsync(actor, b => b.BillAsync(project, input ?? new BillingInput()));

    /// <summary>The runs of a project, the newest first.</summary>
    public Task<IReadOnlyList<BillingRunDto>> RunsAsync(BizActor actor, Guid project) => BillingAsync(actor, b => b.RunsAsync(project));

    /// <summary>How many invoices the company has, drafts too.</summary>
    public async Task<int> InvoiceCountAsync(BizActor actor) =>
        (await DocsAsync(actor, d => d.ListAsync(new DocumentQuery(InvoicingDocuments.Invoice, Page: new PageQuery(1, 100))))).Items.Count;

    /// <summary>Deletes a draft as it is stored now.</summary>
    public async Task DeleteDraftAsync(BizActor actor, Guid invoice)
    {
        var draft = await GetAsync(actor, invoice);
        await AsAsync(actor, sp => sp.GetRequiredService<IDocuments>().DeleteDraftAsync(invoice, draft.Revision));
    }

    /// <summary>Hands out every event that waits, and those that follow from them.</summary>
    public Task DispatchAsync() => PaymentsFactory.DispatchAsync(this);

    /// <summary>The events of the module of one type, the oldest first.</summary>
    public Task<List<T>> ToldAsync<T>(long company, string type) => AsAsync(TestActors.Admin(company), async sp =>
        (await sp.GetRequiredService<ProjectsDbContext>().OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company && m.Type == type).OrderBy(m => m.Id).Select(m => m.Payload).ToListAsync())
        .Select(p => JsonSerializer.Deserialize<T>(p, PageKit.Json)!).ToList());

    /// <summary>Stores settings of the module.</summary>
    public Task ConfigureAsync(long company, params (string Key, string? Value)[] values) => AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<SettingsService>().SaveAsync(ModuleIds.Projects, SettingScope.Company, new SettingsInput(values.ToDictionary(v => v.Key, v => v.Value))));
}

/// <summary>The test classes that share one <see cref="ProjectsFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class ProjectsCollection : ICollectionFixture<ProjectsFactory>
{
    public const string Name = "projects";
}
