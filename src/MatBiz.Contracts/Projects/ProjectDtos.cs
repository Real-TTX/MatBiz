using System.Text.Json;
using System.Text.Json.Serialization;
using MatBiz.Domain.Projects;

namespace MatBiz.Contracts.Projects;

// The module "Projekte & Zeiten" (id projects, E-05): projects for customers with a budget of hours and money, milestones, the hours people book on them, and the
// runs that make an invoice of them. Money (rate, budget, value) reaches only who may write or bill projects; the hours of one person only that person and who may
// write projects. The sums of a project are for everybody who may read it.

/// <summary>A project as pages and the API see it.</summary>
public sealed record ProjectDto
{
    /// <summary>The id of the project (its <c>AppId</c>).</summary>
    public required Guid Id { get; init; }

    /// <summary>The revision: give it back when changing or deleting.</summary>
    public long Revision { get; init; }

    /// <summary>The number (<c>P-00001</c>), given by the server.</summary>
    public required string Number { get; init; }

    public required string Name { get; init; }

    public ProjectStatus Status { get; init; }

    /// <summary>Whether hours can be booked on it now.</summary>
    public bool TakesHours { get; init; }

    /// <summary>The customer (a contact); null for a project of the company itself.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>The name of the customer when the project was saved last.</summary>
    public string? ContactName { get; init; }

    /// <summary>Who leads it (<c>BizActor.PersonId</c>).</summary>
    public long? ManagerId { get; init; }

    /// <summary>The name of who leads it; null when it is no member of the company any more.</summary>
    public string? ManagerName { get; init; }

    public DateOnly? StartDate { get; init; }

    public DateOnly? EndDate { get; init; }

    public string? Description { get; init; }

    /// <summary>The budget in hours; null for none.</summary>
    public decimal? BudgetHours { get; init; }

    /// <summary>The budget in money without tax; null for none, and for who does not see money.</summary>
    public decimal? BudgetAmount { get; init; }

    /// <summary>The project's own price of an hour without tax; null for the one of the settings, and for who does not see money.</summary>
    public decimal? HourlyRate { get; init; }

    /// <summary>The price of an hour that counts: the project's own, else the one of the settings; null for none, and for who does not see money.</summary>
    public decimal? Rate { get; init; }

    /// <summary>The service whose name and tax rate a line of the invoice takes, its unit is always the hour; null for none.</summary>
    public Guid? ItemId { get; init; }

    /// <summary>All hours booked.</summary>
    public decimal BookedHours { get; init; }

    /// <summary>Those of them the customer pays.</summary>
    public decimal BillableHours { get; init; }

    /// <summary>Billable hours that stand on no invoice and no draft.</summary>
    public decimal UnbilledHours { get; init; }

    /// <summary>The booked hours in percent of the budget, cut off to whole ones; null without a budget of hours.</summary>
    public int? UsedPercent { get; init; }

    /// <summary>What the billable hours are worth without tax; null without a rate, and for who does not see money.</summary>
    public decimal? Value { get; init; }

    /// <summary>What the unbilled hours are worth without tax; null like <see cref="Value"/>.</summary>
    public decimal? UnbilledValue { get; init; }

    /// <summary><see cref="Value"/> in percent of the budget in money, cut off to whole ones; null without one, and for who does not see money.</summary>
    public int? AmountPercent { get; init; }

    /// <summary>Whether a budget is used up and more (the one in money only for who sees money).</summary>
    public bool IsOverBudget { get; init; }

    /// <summary>How many milestones are done.</summary>
    public int MilestonesDone { get; init; }

    /// <summary>How many milestones there are.</summary>
    public int MilestoneCount { get; init; }

    /// <summary>The milestones by their day; empty in a list.</summary>
    public IReadOnlyList<MilestoneDto> Milestones { get; init; } = [];

    /// <summary>The custom fields of the kind <c>projects.project</c>; null without values and in a list.</summary>
    public JsonElement? CustomFields { get; init; }

    /// <summary>When the project was created (UTC).</summary>
    public DateTime Created { get; init; }

    /// <summary>When the project last changed (UTC).</summary>
    public DateTime Updated { get; init; }
}

/// <summary>What makes a project: to create one (the server gives the number) or to change one.</summary>
public sealed record ProjectInput
{
    /// <summary>The id the client chose for a new project; null lets the server choose.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision the client saw; null does not check.</summary>
    public long? Revision { get; init; }

    public string? Name { get; init; }

    public ProjectStatus Status { get; init; } = ProjectStatus.Active;

    /// <summary>The customer, a contact of the module contacts.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>Who leads it: a member of the company.</summary>
    public long? ManagerId { get; init; }

    public DateOnly? StartDate { get; init; }

    public DateOnly? EndDate { get; init; }

    public decimal? BudgetHours { get; init; }

    /// <summary>The budget in money, without tax.</summary>
    public decimal? BudgetAmount { get; init; }

    /// <summary>The price of an hour without tax, more than 0; null for the one of the settings. Free hours are booked as not billable.</summary>
    public decimal? HourlyRate { get; init; }

    /// <summary>The service a line of the invoice takes its name and tax rate from; its unit is always the hour.</summary>
    public Guid? ItemId { get; init; }

    public string? Description { get; init; }

    /// <summary>The custom fields; left out, they stay as they are.</summary>
    public JsonElement? CustomFields { get; init; }
}

/// <summary>A milestone of a project.</summary>
/// <param name="Id">The milestone.</param>
/// <param name="Name">Its name.</param>
/// <param name="DueDate">The day it is planned for.</param>
/// <param name="DoneDate">The day it was reached; null while it is open.</param>
public sealed record MilestoneDto(Guid Id, string Name, DateOnly? DueDate, DateOnly? DoneDate);

/// <summary>What makes a milestone.</summary>
/// <param name="Name">Its name.</param>
/// <param name="DueDate">The day it is planned for.</param>
public sealed record MilestoneInput(string? Name, DateOnly? DueDate = null)
{
    /// <summary>The id the client chose: one the project has already is not added again. Null lets the server choose.</summary>
    public Guid? Id { get; init; }
}

/// <summary>A project to book hours on, in short.</summary>
/// <param name="Id">The project.</param>
/// <param name="Number">Its number.</param>
/// <param name="Name">Its name.</param>
/// <param name="ContactName">The customer; null for none, and for who may not read projects.</param>
public sealed record ProjectChoiceDto(Guid Id, string Number, string Name, string? ContactName);

/// <summary>A change that was made against <paramref name="Revision"/>.</summary>
/// <param name="Revision">The revision that was read; null does not check.</param>
public sealed record ProjectRevisionInput(long? Revision = null);

/// <summary>What is open over all projects.</summary>
/// <param name="Projects">How many projects take hours.</param>
/// <param name="UnbilledHours">Billable hours on no invoice and no draft.</param>
/// <param name="UnbilledValue">What they are worth without tax; null for who does not see money.</param>
/// <param name="OverBudget">How many projects that take hours are over a budget.</param>
public sealed record ProjectSummaryDto(int Projects, decimal UnbilledHours, decimal? UnbilledValue, int OverBudget);

// ----------------------------------------------------------------------------------------------------------------- times

/// <summary>Where the hours of an entry stand.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TimeEntryState>))]
public enum TimeEntryState
{
    /// <summary>The customer pays them, and they stand on no invoice yet.</summary>
    Open = 1,

    /// <summary>The customer does not pay them.</summary>
    NotBillable,

    /// <summary>They stand on the draft of an invoice; they are fixed until it is deleted.</summary>
    Drafted,

    /// <summary>They stand on an issued invoice; they are fixed until it is cancelled.</summary>
    Billed,
}

/// <summary>Hours a person worked on a project on a day.</summary>
public sealed record TimeEntryDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    public required Guid ProjectId { get; init; }

    public required string ProjectNumber { get; init; }

    public required string ProjectName { get; init; }

    public long PersonId { get; init; }

    public required string PersonName { get; init; }

    public DateOnly WorkDate { get; init; }

    public decimal Hours { get; init; }

    public string? Description { get; init; }

    public bool Billable { get; init; }

    public TimeEntryState State { get; init; }

    /// <summary>Whether the one who asks may change or remove it now.</summary>
    public bool CanChange { get; init; }
}

/// <summary>What makes an entry.</summary>
public sealed record TimeInput
{
    /// <summary>The id the client chose for a new entry; null lets the server choose.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision the client saw; null does not check.</summary>
    public long? Revision { get; init; }

    public Guid ProjectId { get; init; }

    /// <summary>The day; null for today.</summary>
    public DateOnly? WorkDate { get; init; }

    /// <summary>The hours in quarters, more than 0 and at most 24.</summary>
    public decimal Hours { get; init; }

    public string? Description { get; init; }

    /// <summary>Whether the customer pays them.</summary>
    public bool Billable { get; init; } = true;

    /// <summary>Who worked them; null for the one who books. Somebody else's need the right <c>projects.write</c>.</summary>
    public long? PersonId { get; init; }
}

/// <summary>A week of a person: Monday to Sunday.</summary>
/// <param name="PersonId">The person.</param>
/// <param name="Monday">The first day.</param>
/// <param name="Hours">The hours of the week.</param>
/// <param name="Days">The seven days, also those without hours.</param>
public sealed record TimeWeekDto(long PersonId, DateOnly Monday, decimal Hours, IReadOnlyList<TimeDayDto> Days);

/// <summary>A day of a week.</summary>
/// <param name="Date">The day.</param>
/// <param name="Hours">Its hours.</param>
/// <param name="Entries">Its entries in the order they were booked.</param>
public sealed record TimeDayDto(DateOnly Date, decimal Hours, IReadOnlyList<TimeEntryDto> Entries);

/// <summary>The stopwatch of a person: at most one runs.</summary>
/// <param name="ProjectId">The project it runs on.</param>
/// <param name="ProjectNumber">Its number.</param>
/// <param name="ProjectName">Its name.</param>
/// <param name="Started">Since when it runs (UTC).</param>
/// <param name="Hours">What it would book now, in quarters of an hour.</param>
/// <param name="Description">What is done.</param>
/// <param name="Billable">Whether the customer pays it.</param>
/// <param name="IsForgotten">It runs longer than anybody works: the hours are booked by hand.</param>
public sealed record TimerDto(Guid ProjectId, string ProjectNumber, string ProjectName, DateTime Started, decimal Hours, string? Description, bool Billable, bool IsForgotten)
{
    /// <summary>The day of the company it was started on.</summary>
    public DateOnly Day { get; init; }
}

/// <summary>What a stopwatch starts with.</summary>
/// <param name="ProjectId">The project.</param>
/// <param name="Description">What is done.</param>
/// <param name="Billable">Whether the customer pays it.</param>
public sealed record TimerInput(Guid ProjectId, string? Description = null, bool Billable = true);

// ----------------------------------------------------------------------------------------------------------------- billing

/// <summary>Where a run stands.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BillingRunStatus>))]
public enum BillingRunStatus
{
    /// <summary>Its invoice is a draft.</summary>
    Drafted = 1,

    /// <summary>Its invoice is issued: the hours are billed.</summary>
    Issued,

    /// <summary>Its draft was deleted or its invoice cancelled: the hours are free again.</summary>
    Discarded,
}

/// <summary>Which hours are billed, and how.</summary>
/// <param name="From">From this day; null for the first open entry.</param>
/// <param name="To">Until this day; null for today.</param>
/// <param name="Grouping">How they become lines; null for the setting.</param>
/// <param name="Again">
/// Bills the hours although an invoice the project does not know names it already, a copy of a cancelled one for instance. Without it such an invoice is refused as <c>invoice_exists</c>.
/// </param>
public sealed record BillingInput(DateOnly? From = null, DateOnly? To = null, TimeGrouping? Grouping = null, bool Again = false);

/// <summary>What a run would bill now.</summary>
public sealed record BillingPreviewDto
{
    public required Guid ProjectId { get; init; }

    public TimeGrouping Grouping { get; init; }

    /// <summary>The first day with hours; null when nothing is open.</summary>
    public DateOnly? From { get; init; }

    /// <summary>The last day with hours.</summary>
    public DateOnly? To { get; init; }

    public decimal Hours { get; init; }

    /// <summary>The price of an hour without tax; null when neither the project nor the settings have one.</summary>
    public decimal? Rate { get; init; }

    /// <summary>The sum of the lines without tax.</summary>
    public decimal Amount { get; init; }

    public required string Currency { get; init; }

    public IReadOnlyList<BillingLineDto> Lines { get; init; } = [];

    /// <summary>The draft that is there already: it is issued or deleted before the next hours are billed. Null for none.</summary>
    public Guid? DraftId { get; init; }

    /// <summary>
    /// An invoice, or a draft of one, the project does not know although it names it, while hours are billed that stood on an invoice before: they may be on it (a copy of the
    /// cancelled one). Null for none.
    /// </summary>
    public Guid? OtherInvoiceId { get; init; }

    /// <summary>Its number; null for a draft.</summary>
    public string? OtherInvoiceNumber { get; init; }
}

/// <summary>A line of the invoice for hours.</summary>
/// <param name="Name">The name of the line as the invoice has it.</param>
/// <param name="Description">What was done.</param>
/// <param name="Hours">The hours.</param>
/// <param name="UnitPrice">The price of an hour without tax.</param>
/// <param name="Amount">The amount without tax.</param>
public sealed record BillingLineDto(string Name, string? Description, decimal Hours, decimal UnitPrice, decimal Amount);

/// <summary>A run: the hours that went onto one invoice.</summary>
public sealed record BillingRunDto
{
    public required Guid Id { get; init; }

    public required Guid ProjectId { get; init; }

    public BillingRunStatus Status { get; init; }

    /// <summary>The first day with hours.</summary>
    public DateOnly FromDate { get; init; }

    /// <summary>The last day with hours.</summary>
    public DateOnly ToDate { get; init; }

    public TimeGrouping Grouping { get; init; }

    public decimal Hours { get; init; }

    /// <summary>What the hours came to without tax.</summary>
    public decimal Amount { get; init; }

    public required string Currency { get; init; }

    /// <summary>The invoice.</summary>
    public Guid DocumentId { get; init; }

    /// <summary>Its number once it is issued.</summary>
    public string? DocumentNumber { get; init; }

    /// <summary>What the issued invoice asks for without tax: another amount than <see cref="Amount"/> when somebody changed the draft. Null before.</summary>
    public decimal? InvoicedAmount { get; init; }

    /// <summary>When it was made (UTC).</summary>
    public DateTime Created { get; init; }
}

/// <summary>What billing the hours of a project did.</summary>
/// <param name="Run">The run with its invoice.</param>
/// <param name="Existing">Whether the draft was there already: nothing new was made.</param>
public sealed record BillingResultDto(BillingRunDto Run, bool Existing);
