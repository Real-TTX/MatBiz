using System.Globalization;
using MatBiz.Contracts.Lists;
using MatBiz.Domain.Projects;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Projects.Data;
using MatBiz.Projects.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Projects.Business;

/// <summary>The list of projects: its search, filters, sorts and columns.</summary>
public static class ProjectList
{
    /// <summary>The id of the list (saved views).</summary>
    public const string Id = "projects.projects";

    /// <summary>The filter of the state (<c>status</c>).</summary>
    public const string StatusFilter = "status";

    /// <summary>The value of <see cref="StatusFilter"/> for all that take hours: planned and active ones.</summary>
    public const string Open = "open";

    /// <summary>The filter by customer (<c>contact</c>).</summary>
    public const string ContactFilter = DocumentLists.ContactFilter;

    /// <summary>The filter of the budget (<c>budget=over</c>).</summary>
    public const string BudgetFilter = "budget";

    /// <summary>A budget is used up and more.</summary>
    public const string Over = "over";

    /// <summary>What <c>ProjectSummaryDto.OverBudget</c> counts, as the address of the list: projects that take hours and are over a budget.</summary>
    public const string OpenAndOver = StatusFilter + "=" + Open + "&" + BudgetFilter + "=" + Over;

    /// <summary>Billable hours wait for an invoice.</summary>
    public const string Unbilled = "unbilled";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>The definition in <paramref name="language"/>; <paramref name="contact"/> is the one the filter names, if any.</summary>
    internal static ListDefinitionDto Definition(ListSpec<Project> spec, string language, (Guid Id, string Name)? contact)
    {
        var definition = spec.Describe(language);
        return definition with
        {
            Filters =
            [
                .. definition.Filters.Where(f => f.Name != ContactFilter),
                new FilterDefinitionDto(ContactFilter, Text.In(language, "projects.Filter.Contact"), contact is { } c ? [new FilterOptionDto(c.Id.ToString("D"), c.Name)] : []) { AnyValue = true },
            ],
        };
    }

    /// <summary>What a request does.</summary>
    /// <param name="db">The context the sums come from.</param>
    /// <param name="contact">The customer the request names.</param>
    /// <param name="money">Whether budgets in money count: only for who sees them.</param>
    /// <param name="defaultRate">The price of an hour of projects without their own.</param>
    internal static ListSpec<Project> Spec(ProjectsDbContext db, string? contact, bool money, decimal? defaultRate) => new()
    {
        Id = Id,
        Title = "projects.Title",
        PageSize = PageSize,
        Search = (all, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return all.Where(p => EF.Functions.ILike(p.Name, pattern, SqlLike.Escape) || EF.Functions.ILike(p.Number, pattern, SqlLike.Escape) || EF.Functions.ILike(p.ContactName!, pattern, SqlLike.Escape));
        },
        Filters =
        [
            new FilterSpec<Project>(
                StatusFilter,
                "projects.Filter.Status",
                [new FilterOptionDto(Open, "projects.Filter.Status.open"), .. Enum.GetValues<ProjectStatus>().Select(s => new FilterOptionDto(s.ToString(), "projects.Status." + s))],
                (all, value) => value == Open
                    ? all.Where(p => p.Status == ProjectStatus.Planned || p.Status == ProjectStatus.Active)
                    : Enum.TryParse<ProjectStatus>(value, out var status) ? all.Where(p => p.Status == status) : all),
            new FilterSpec<Project>(
                BudgetFilter,
                "projects.Filter.Budget",
                [new FilterOptionDto(Over, "projects.Filter.Budget.over"), new FilterOptionDto(Unbilled, "projects.Filter.Budget.unbilled")],
                (all, value) => value == Unbilled
                    ? all.Where(p => db.TimeEntry.Any(t => t.ProjectId == p.Id && t.Billable && t.BillingRunId == null))
                    : all.Where(p => (p.BudgetHours > 0 && db.TimeEntry.Where(t => t.ProjectId == p.Id).Sum(t => (decimal?)t.Hours) > p.BudgetHours)
                        || (money && p.BudgetAmount > 0
                            && Math.Round((db.TimeEntry.Where(t => t.ProjectId == p.Id && t.Billable).Sum(t => (decimal?)t.Hours) ?? 0m) * (p.HourlyRate ?? defaultRate ?? 0m), 2) > p.BudgetAmount))),
            new FilterSpec<Project>(ContactFilter, "projects.Filter.Contact", contact is null ? [] : [new FilterOptionDto(contact, "projects.Filter.Contact")], (all, value) =>
            {
                var id = Guid.TryParse(value, CultureInfo.InvariantCulture, out var known) ? known : Guid.Empty;
                return all.Where(p => p.ContactAppId == id);
            }),
        ],
        Sorts =
        [
            SortSpec<Project>.By("number", "projects.Sort.Number", p => p.Number),
            SortSpec<Project>.By("name", "projects.Sort.Name", p => p.Name),
            SortSpec<Project>.By("contact", "projects.Sort.Contact", p => p.ContactName),

            // what has no end comes last, whichever way
            new SortSpec<Project>("end", "projects.Sort.End", (all, descending) => descending
                ? all.OrderBy(p => p.EndDate == null).ThenByDescending(p => p.EndDate)
                : all.OrderBy(p => p.EndDate == null).ThenBy(p => p.EndDate)),
        ],
        DefaultSort = "number",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("name", "projects.Column.Name", Fixed: true),
            new ColumnSpec("contact", "projects.Column.Contact"),
            new ColumnSpec("status", "projects.Column.Status"),
            new ColumnSpec("budget", "projects.Column.Budget"),
            new ColumnSpec("unbilled", "projects.Column.Unbilled", Numeric: true),
            new ColumnSpec("end", "projects.Column.End", Visible: false),
        ],
    };
}

/// <summary>The list of hours: its search, filters, sorts and columns.</summary>
public static class TimeList
{
    /// <summary>The id of the list (saved views, the export).</summary>
    public const string Id = "projects.times";

    /// <summary>The filter by project.</summary>
    public const string ProjectFilter = "project";

    /// <summary>The filter by person.</summary>
    public const string PersonFilter = "person";

    /// <summary>The filter of a period by name (<c>month</c>, <c>last-month</c> \u2026).</summary>
    public const string PeriodFilter = DocumentLists.PeriodFilter;

    /// <summary>The filter from a day on (<c>yyyy-MM-dd</c>).</summary>
    public const string FromFilter = "from";

    /// <summary>The filter until a day.</summary>
    public const string ToFilter = "to";

    /// <summary>The filter of where the hours stand (<c>open</c>, <c>notBillable</c>, <c>billed</c>).</summary>
    public const string StateFilter = "state";

    /// <summary>The customer pays them, and they are on no invoice.</summary>
    public const string Open = "open";

    /// <summary>The customer does not pay them.</summary>
    public const string NotBillable = "notBillable";

    /// <summary>They are on an invoice or its draft.</summary>
    public const string Billed = "billed";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 50;

    /// <summary>What a request does.</summary>
    /// <param name="request">The request: its days are values of their own.</param>
    /// <param name="projects">The projects to choose from, with the one the request names.</param>
    /// <param name="persons">The people to choose from; null for who sees only their own hours.</param>
    /// <param name="today">Today: the periods count from it.</param>
    /// <param name="language">The language of the labels that are no keys.</param>
    internal static ListSpec<TimeEntry> Spec(ListRequest? request, IReadOnlyList<(Guid Id, string Name)> projects, IReadOnlyList<(long Id, string Name)>? persons, DateOnly today, string language)
    {
        FilterSpec<TimeEntry>[] Any(string name, string label, Func<IQueryable<TimeEntry>, string, IQueryable<TimeEntry>> apply) =>
            request?.Filters.GetValueOrDefault(name) is { Length: > 0 } value ? [new FilterSpec<TimeEntry>(name, Text.In(language, label), [new FilterOptionDto(value, value)], apply) { Literal = true }] : [];

        // what the address names counts, however it is written and also when nobody knows it: hours that are not found must never become those of everybody
        List<FilterOptionDto> Named<T>(string name, IEnumerable<(T Id, string Name)> known, Func<string, T?> read, Func<T, string> write)
            where T : struct
        {
            var asked = request?.Filters.GetValueOrDefault(name) is { Length: > 0 } value ? value : null;
            var id = asked is null ? null : read(asked);
            List<FilterOptionDto> options = [.. known.Select(k => new FilterOptionDto(id is { } same && same.Equals(k.Id) ? asked! : write(k.Id), k.Name))];
            if (asked is not null && options.All(o => o.Value != asked))
            {
                options.Add(new FilterOptionDto(asked, Text.In(language, "projects.Filter.Unknown")));
            }

            return options;
        }

        return new ListSpec<TimeEntry>
        {
            Id = Id,
            Title = "projects.Times.Title",
            PageSize = PageSize,
            Search = (all, text) =>
            {
                var pattern = SqlLike.Contains(text);
                return all.Where(t => EF.Functions.ILike(t.Description!, pattern, SqlLike.Escape) || EF.Functions.ILike(t.Project!.Name, pattern, SqlLike.Escape)
                    || EF.Functions.ILike(t.Project!.Number, pattern, SqlLike.Escape));
            },
            Filters =
            [
                new FilterSpec<TimeEntry>(PeriodFilter, "projects.Filter.Period", [.. DocumentLists.Periods.Select(p => new FilterOptionDto(p, "doc.List.Period." + p))], (all, value) =>
                {
                    var (from, to) = DocumentLists.Period(value, today);
                    return all.Where(t => t.WorkDate >= from && t.WorkDate <= to);
                }),
                new FilterSpec<TimeEntry>(
                    StateFilter,
                    "projects.Filter.State",
                    [new FilterOptionDto(Open, "projects.Filter.State.open"), new FilterOptionDto(Billed, "projects.Filter.State.billed"), new FilterOptionDto(NotBillable, "projects.Filter.State.notBillable")],
                    (all, value) => value switch
                    {
                        Open => all.Where(t => t.Billable && t.BillingRunId == null),
                        Billed => all.Where(t => t.BillingRunId != null),
                        _ => all.Where(t => !t.Billable),
                    }),
                .. persons is null
                    ? Array.Empty<FilterSpec<TimeEntry>>()
                    : [new FilterSpec<TimeEntry>(
                        PersonFilter, Text.In(language, "projects.Filter.Person"), Named(PersonFilter, persons, Person, p => p.ToString(CultureInfo.InvariantCulture)),
                        (all, value) => Person(value) is { } id ? all.Where(t => t.PersonId == id) : all.Where(t => false)) { Literal = true }],
                new FilterSpec<TimeEntry>(
                    ProjectFilter, Text.In(language, "projects.Filter.Project"), Named(ProjectFilter, projects, Project, p => p.ToString("D")),
                    (all, value) => Project(value) is { } id ? all.Where(t => t.Project!.AppId == id) : all.Where(t => false)) { Literal = true },
                .. Any(FromFilter, "projects.Filter.From", (all, value) => Day(value) is { } day ? all.Where(t => t.WorkDate >= day) : all.Where(t => false)),
                .. Any(ToFilter, "projects.Filter.To", (all, value) => Day(value) is { } day ? all.Where(t => t.WorkDate <= day) : all.Where(t => false)),
            ],
            Sorts =
            [
                SortSpec<TimeEntry>.By("date", "projects.Sort.Date", t => t.WorkDate),
                SortSpec<TimeEntry>.By("project", "projects.Sort.Project", t => t.Project!.Number),
                SortSpec<TimeEntry>.By("person", "projects.Sort.Person", t => t.PersonName),
                SortSpec<TimeEntry>.By("hours", "projects.Sort.Hours", t => t.Hours),
            ],
            DefaultSort = "date",
            DefaultDescending = true,
            Columns =
            [
                new ColumnSpec("project", "projects.Column.Project", Fixed: true),
                new ColumnSpec("date", "projects.Column.Date"),
                new ColumnSpec("person", "projects.Column.Person"),
                new ColumnSpec("description", "projects.Column.Description"),
                new ColumnSpec("state", "projects.Column.State"),
                new ColumnSpec("hours", "projects.Column.Hours", Numeric: true),
            ],
        };
    }

    /// <summary>The definition in <paramref name="language"/>: a person, a project and days of an address count whatever they are.</summary>
    internal static ListDefinitionDto Definition(ListSpec<TimeEntry> spec, string language)
    {
        var definition = spec.Describe(language);
        FilterDefinitionDto[] free =
        [
            .. new[] { (ProjectFilter, "projects.Filter.Project"), (FromFilter, "projects.Filter.From"), (ToFilter, "projects.Filter.To") }
                .Select(f => (definition.Filters.FirstOrDefault(d => d.Name == f.Item1) ?? new FilterDefinitionDto(f.Item1, Text.In(language, f.Item2), [])) with { AnyValue = true }),
        ];
        return definition with { Filters = [.. definition.Filters.Where(f => free.All(o => o.Name != f.Name)).Select(f => f.Name == PersonFilter ? f with { AnyValue = true } : f), .. free] };
    }

    private static long? Person(string value) => long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

    private static Guid? Project(string value) => Guid.TryParse(value, CultureInfo.InvariantCulture, out var id) ? id : null;

    private static DateOnly? Day(string value) => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}
