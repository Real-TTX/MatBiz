using System.Globalization;
using MatBiz.Contracts.Projects;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Projects;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Texts;
using MatBiz.Projects;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Projects;

/// <summary>How the pages of the module write projects and hours, in the language of the page.</summary>
public static class ProjectView
{
    private static string Language => BizLanguages.Current;

    /// <summary>An amount with its currency; a dash for none.</summary>
    public static string Money(decimal? amount, string currency) => amount is { } value ? DocumentFormat.Money(value, currency, Language) : "\u2013";

    /// <summary>Hours with their unit, without needless zeros (<c>7,5 h</c>); it never breaks.</summary>
    public static string Hours(decimal hours) => hours.ToString("#,0.##", DocumentFormat.Culture(Language)) + "\u00a0h";

    /// <summary>A day; a dash for none.</summary>
    public static string Day(DateOnly? day) => DocumentFormat.Date(day, Language);

    /// <summary>A day with its weekday (<c>Mo, 02.11.2026</c>).</summary>
    public static string DayLong(DateOnly day) => day.ToString("ddd", DocumentFormat.Culture(Language)) + ", " + Day(day);

    /// <summary>A moment on the clock of the person (<c>Mo, 02.11.2026, 09:15</c>).</summary>
    public static string Moment(DateTime utc, string timeZone)
    {
        var local = HomeClock.Local(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), timeZone);
        return DayLong(DateOnly.FromDateTime(local)) + ", " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>A span of days; one day alone.</summary>
    public static string Span(DateOnly from, DateOnly to) => from == to ? Day(from) : Day(from) + " \u2013 " + Day(to);

    /// <summary>A number for a field.</summary>
    public static string? Number(decimal? value) => value?.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>The name of a status, and its pill.</summary>
    public static (string Label, string Css) Status(ProjectStatus status) => (Text.T("projects.Status." + status), DocumentFormat.Pill(status switch
    {
        ProjectStatus.Active => DocumentTone.Success,
        ProjectStatus.Planned => DocumentTone.Info,
        ProjectStatus.OnHold => DocumentTone.Warning,
        _ => DocumentTone.Neutral,
    }));

    /// <summary>Where hours stand, and the pill.</summary>
    public static (string Label, string Css) State(TimeEntryState state) => (Text.T("projects.State." + state), DocumentFormat.Pill(state switch
    {
        TimeEntryState.Billed => DocumentTone.Success,
        TimeEntryState.Drafted => DocumentTone.Info,
        TimeEntryState.Open => DocumentTone.Warning,
        _ => DocumentTone.Neutral,
    }));

    /// <summary>Where a run stands, and the pill.</summary>
    public static (string Label, string Css) Run(BillingRunStatus status) => (Text.T("projects.Run." + status), DocumentFormat.Pill(status switch
    {
        BillingRunStatus.Issued => DocumentTone.Success,
        BillingRunStatus.Drafted => DocumentTone.Info,
        _ => DocumentTone.Neutral,
    }));

    /// <summary>The budgets of a project as meters: hours, and money for who sees it.</summary>
    public static IReadOnlyList<BudgetMeter> Budgets(ProjectDto project, string currency)
    {
        ArgumentNullException.ThrowIfNull(project);
        var meters = new List<BudgetMeter>();
        if (project is { UsedPercent: { } hours, BudgetHours: { } planned })
        {
            meters.Add(Meter("hours", Text.T("projects.Budget.Hours"), hours, project.BookedHours > planned, Text.T("projects.Budget.Of", Hours(project.BookedHours), Hours(planned))));
        }

        if (project is { AmountPercent: { } amount, BudgetAmount: { } money })
        {
            meters.Add(Meter("amount", Text.T("projects.Budget.Amount"), amount, project.Value > money, Text.T("projects.Budget.Of", Money(project.Value, currency), Money(money, currency))));
        }

        return meters;
    }

    private static BudgetMeter Meter(string key, string label, int percent, bool over, string text) => new(key, label, percent, over ? "error" : percent >= 80 ? "warn" : null, text);

    /// <summary>The page of a project, on one of its tabs.</summary>
    public static string Details(Guid id, string? tab = null) => ProjectsModule.DetailsPage + "?id=" + id.ToString("D") + (tab is null ? string.Empty : "&tab=" + tab);

    /// <summary>The form of a project.</summary>
    public static string Edit(Guid id) => ProjectsModule.EditPage + "?id=" + id.ToString("D");

    /// <summary>The page that bills the hours of a project, with the days and the lines <paramref name="input"/> chose.</summary>
    public static string Bill(Guid id, BillingInput? input = null) => ProjectsModule.Pages + "/Bill?id=" + id.ToString("D")
        + (input?.From is { } from ? "&from=" + DocumentFormat.Iso(from) : string.Empty)
        + (input?.To is { } to ? "&to=" + DocumentFormat.Iso(to) : string.Empty)
        + (input?.Grouping is { } grouping ? "&grouping=" + grouping : string.Empty);

    /// <summary>The form goes back to the hours of the project.</summary>
    public const string FromProject = "project";

    /// <summary>The form goes back to the hours of everybody.</summary>
    public const string FromAll = "all";

    /// <summary>The form of an entry; it goes back to one's own week, or where <paramref name="origin"/> says.</summary>
    public static string EditTime(Guid id, string? origin = null) => ProjectsModule.TimesPage + "/Edit?id=" + id.ToString("D") + (origin is null ? string.Empty : "&origin=" + origin);

    /// <summary>The form of a new entry.</summary>
    public static string NewTime(Guid? project, string origin) => ProjectsModule.TimesPage + "/Edit?origin=" + origin + (project is { } id ? "&project=" + id.ToString("D") : string.Empty);

    /// <summary>One's own hours of a week.</summary>
    public static string Week(DateOnly day) => ProjectsModule.TimesPage + "?week=" + DocumentFormat.Iso(day);
}

/// <summary>A budget as a meter.</summary>
/// <param name="Key">Which one: <c>hours</c> or <c>amount</c>.</param>
/// <param name="Label">Its name.</param>
/// <param name="Percent">How much of it is used.</param>
/// <param name="Tone">The tone of the meter; null for the usual one.</param>
/// <param name="Text">How much of how much.</param>
public sealed record BudgetMeter(string Key, string Label, int Percent, string? Tone, string Text)
{
    /// <summary>The bar: at most full.</summary>
    public int Share => Math.Min(Percent, 100);
}

/// <summary>What <c>_Budgets</c> draws.</summary>
/// <param name="Meters">The budgets.</param>
/// <param name="Booked">The hours booked, shown when there is no budget.</param>
public sealed record BudgetList(IReadOnlyList<BudgetMeter> Meters, decimal Booked);
