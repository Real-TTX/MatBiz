using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Projects;
using MatBiz.Domain.Projects;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Projects.Data;
using MatBiz.Projects.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Projects.Business;

/// <summary>What the services of the module share in one call: who acts and what they may see, today in the company, the settings, the sums of a project.</summary>
internal sealed class ProjectScope(IServiceProvider services, ProjectsDbContext db, IBizHost host, ICompanyClock clock, IModuleSettings<ProjectsModule> settings)
{
    /// <summary>The right of the module contacts to read them.</summary>
    public const string ReadContacts = "contacts.read";

    /// <summary>The right of the module invoicing to read invoices.</summary>
    public const string ReadInvoices = "invoicing.read";

    /// <summary>The right of the module invoicing to write invoices.</summary>
    public const string WriteInvoices = "invoicing.write";

    public ProjectsDbContext Db => db;

    public IServiceProvider Services => services;

    public IBizHost Host => host;

    public BizActor Actor => host.Actor;

    public DateTimeOffset Now => host.Clock.GetUtcNow();

    public IDocuments Documents => services.GetRequiredService<IDocuments>();

    public IDocumentEditor Editor => services.GetRequiredService<IDocumentEditor>();

    public IInvoiceReader Invoices => services.GetRequiredService<IInvoiceReader>();

    public IContactReader Contacts => services.GetRequiredService<IContactReader>();

    public IItemReader Items => services.GetRequiredService<IItemReader>();

    public IPeopleReader People => services.GetRequiredService<IPeopleReader>();

    /// <summary>Whether the one who acts sees what projects cost and bring.</summary>
    public bool SeesMoney => Actor.Has(ProjectsModule.Write) || Actor.Has(ProjectsModule.Bill);

    /// <summary>Whether the one who acts sees the hours of others.</summary>
    public bool SeesEverybody => Actor.Has(ProjectsModule.Write);

    /// <summary>The price of an hour of projects without their own; null when nobody set one.</summary>
    public decimal? DefaultRate => settings.GetDecimal(ProjectsModule.HourlyRateKey, 0m) is > 0m and var rate ? Domain.Rounding.Commercial(rate) : null;

    /// <summary>From how many percent of a budget people are told; 0 for never.</summary>
    public int WarnPercent => settings.GetInt(ProjectsModule.BudgetWarnKey, 80);

    /// <summary>How hours become lines when nobody says it.</summary>
    public TimeGrouping Grouping => Enum.TryParse<TimeGrouping>(settings.Get(ProjectsModule.GroupingKey), out var grouping) ? grouping : TimeGrouping.PerPerson;

    /// <summary>The price of an hour of <paramref name="project"/>.</summary>
    public decimal? RateOf(Project project) => project.HourlyRate ?? DefaultRate;

    public Task<DateOnly> TodayAsync(CancellationToken ct) => clock.TodayAsync(ct);

    public async Task<CompanyDto> CompanyAsync(CancellationToken ct) =>
        await services.GetRequiredService<ICompanyReader>().CurrentAsync(ct) ?? throw NoCompany();

    /// <summary>Stops a call without a company or without one of <paramref name="rights"/>.</summary>
    public void Demand(params string[] rights)
    {
        if (Actor.CompanyId is null)
        {
            throw NoCompany();
        }

        foreach (var right in rights)
        {
            Actor.Demand(right);
        }
    }

    /// <summary>Stops a call without a company or without any of <paramref name="rights"/>.</summary>
    public void DemandAny(params string[] rights)
    {
        Demand();
        if (!rights.Any(Actor.Has))
        {
            Actor.Demand(rights[0]);
        }
    }

    private static BizException NoCompany() => new("no_company", "kernel.Error.NoCompany");

    public static BizException NotFound() => new("not_found", "projects.Error.NotFound");

    /// <summary>What the database says to an id that is there already, before anything else is checked: a form sent twice is no other mistake.</summary>
    public static BizException Taken() => new("id_taken", "kernel.Error.IdTaken") { Field = "Id" };

    /// <summary>A refusal at a field.</summary>
    public static BizException At(string field, string code, string textKey, params object[] args) => new(code, textKey, args) { Field = field };

    /// <summary>A text trimmed; null when empty.</summary>
    /// <exception cref="BizException"><c>too_long</c> at <paramref name="field"/>.</exception>
    public static string? Clean(string? text, int max, string field)
    {
        var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return clean is { Length: var length } && length > max ? throw At(field, "too_long", "projects.Error.TooLong", max) : clean;
    }

    /// <summary>A day as the language writes it.</summary>
    public static string Day(DateOnly day, string language) => day.ToString("d", HomeClock.CultureOf(language));

    /// <summary>The names of <paramref name="persons"/> who are members of the company now.</summary>
    public async Task<IReadOnlyDictionary<long, string>> NamesAsync(IEnumerable<long> persons, CancellationToken ct)
    {
        var ids = persons.Distinct().ToList();
        return ids.Count == 0 ? new Dictionary<long, string>() : (await People.FindAsync(ids, ct)).ToDictionary(p => p.PersonId, p => p.Name);
    }

    /// <summary>The project, held until the running transaction ends: whoever books, changes or bills its hours decides after the one before.</summary>
    /// <exception cref="BizException"><c>not_found</c>.</exception>
    public static async Task<Project> HoldAsync(ProjectsDbContext context, Guid appId, CancellationToken ct)
    {
        var project = await context.Project.FirstOrDefaultAsync(p => p.AppId == appId, ct);
        return project is not null && await context.LockAsync(project, ct) ? project : throw NotFound();
    }

    // ------------------------------------------------------------------------------------------------------------- the sums of a project

    /// <summary>What was booked on a project.</summary>
    public sealed record Sums(decimal Booked, decimal Billable, decimal Unbilled);

    /// <summary>The sums of <paramref name="projects"/>; one without hours is left out.</summary>
    public static async Task<Dictionary<long, Sums>> SumsAsync(ProjectsDbContext context, IReadOnlyCollection<long> projects, CancellationToken ct) =>
        (await context.TimeEntry.AsNoTracking().Where(t => projects.Contains(t.ProjectId)).GroupBy(t => t.ProjectId)
            .Select(g => new
            {
                g.Key,
                Booked = g.Sum(t => t.Hours),
                Billable = g.Sum(t => t.Billable ? t.Hours : 0m),
                Unbilled = g.Sum(t => t.Billable && t.BillingRunId == null ? t.Hours : 0m),
            }).ToListAsync(ct))
        .ToDictionary(g => g.Key, g => new Sums(g.Booked, g.Billable, g.Unbilled));

    /// <summary>
    /// Tells people once that a budget of the held <paramref name="project"/> is nearly used, with the hours as they are saved: hours that are taken away and booked again
    /// tell nobody a second time.
    /// </summary>
    /// <param name="context">The context of the running transaction.</param>
    /// <param name="project">The project.</param>
    /// <param name="budgetChanged">Whether the budget itself is another one now: what is below the threshold again is told anew.</param>
    /// <param name="ct">The cancellation.</param>
    public async Task WarnAsync(ProjectsDbContext context, Project project, bool budgetChanged, CancellationToken ct)
    {
        var sums = (await SumsAsync(context, [project.Id], ct)).GetValueOrDefault(project.Id) ?? new Sums(0m, 0m, 0m);
        var hours = ProjectRules.UsedPercent(sums.Booked, project.BudgetHours);
        var amount = ProjectRules.UsedPercent(ProjectRules.Value(sums.Billable, RateOf(project)), project.BudgetAmount);
        if (budgetChanged && project.WarnedAtPercent is { } told && !(hours >= told) && !(amount >= told))
        {
            project.WarnedAtPercent = null;
        }

        if (!ProjectRules.Warns(hours, amount, WarnPercent, project.WarnedAtPercent))
        {
            return;
        }

        project.WarnedAtPercent = WarnPercent;
        var language = BizLanguages.Normalize((await CompanyAsync(ct)).Language);
        context.Publish(ProjectsEvents.BudgetReached, 1, new BudgetEvent
        {
            Id = project.AppId,
            Number = project.Number,
            Name = Text.In(language, "projects.Budget.Told", project.Name, Math.Max(hours ?? 0, amount ?? 0)),
            Threshold = WarnPercent,
            HoursPercent = hours,
            AmountPercent = amount,
        });
    }
}
