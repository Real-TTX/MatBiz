using MatBiz.Contracts.Projects;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Projects;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;

namespace MatBiz.Projects.Models;

/// <summary>A project (table <c>projects.Project</c>). What it costs shows its history only to who may write projects.</summary>
internal sealed class Project : CompanyEntity, IHasCustomValues
{
    public const int NumberLength = 40;

    public const int NameLength = 200;

    public const int TextLength = 4000;

    /// <summary>The most hours, and the highest rate, a project can have.</summary>
    public const decimal MaxHours = 99_999_999m;

    public const decimal MaxAmount = 9_999_999_999_999m;

    public string Number { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public ProjectStatus Status { get; set; } = ProjectStatus.Active;

    /// <summary>The customer (a contact of the module contacts); null for a project of the company itself.</summary>
    [NoAudit]
    public Guid? ContactAppId { get; set; }

    /// <summary>Its name when the project was saved last.</summary>
    public string? ContactName { get; set; }

    /// <summary>Who leads it (the id of the account, no foreign key).</summary>
    [NoAudit]
    public long? ManagerId { get; set; }

    public DateOnly? StartDate { get; set; }

    public DateOnly? EndDate { get; set; }

    public decimal? BudgetHours { get; set; }

    [AuditRight(ProjectsModule.Write)]
    public decimal? BudgetAmount { get; set; }

    /// <summary>The price of an hour without tax; null for the one of the settings.</summary>
    [AuditRight(ProjectsModule.Write)]
    public decimal? HourlyRate { get; set; }

    /// <summary>The service a line of the invoice is made of.</summary>
    [NoAudit]
    public Guid? ItemAppId { get; set; }

    /// <summary>The threshold in percent people were told of; null for never.</summary>
    [NoAudit]
    public int? WarnedAtPercent { get; set; }

    public string? Description { get; set; }

    public string? CustomValues { get; set; }

    public List<Milestone> Milestones { get; } = [];
}

/// <summary>A milestone of a project (table <c>projects.Milestone</c>).</summary>
internal sealed class Milestone : CompanyEntity, IAuditChild
{
    public long ProjectId { get; set; }

    public Project? Project { get; set; }

    public string Name { get; set; } = string.Empty;

    public DateOnly? DueDate { get; set; }

    public DateOnly? DoneDate { get; set; }

    public RecordRef AuditRoot => new(ProjectsNames.ProjectRecord, Project?.AppId ?? Guid.Empty);
}

/// <summary>
/// Hours of a person on a project (table <c>projects.TimeEntry</c>). It is its own record in the audit log and not a part of the history of its project: who worked
/// when is not for everybody who may read the project.
/// </summary>
internal sealed class TimeEntry : CompanyEntity
{
    public const int DescriptionLength = 500;

    public const int NameLength = 200;

    public long ProjectId { get; set; }

    public Project? Project { get; set; }

    /// <summary>Who worked (the id of the account, no foreign key).</summary>
    [NoAudit]
    public long PersonId { get; set; }

    /// <summary>The name of the person when the hours were booked: for when it is no member any more.</summary>
    [AuditRight(ProjectsModule.Write)]
    public string PersonName { get; set; } = string.Empty;

    [AuditRight(ProjectsModule.Write)]
    public DateOnly WorkDate { get; set; }

    [AuditRight(ProjectsModule.Write)]
    public decimal Hours { get; set; }

    [AuditRight(ProjectsModule.Write)]
    public string? Description { get; set; }

    [AuditRight(ProjectsModule.Write)]
    public bool Billable { get; set; } = true;

    /// <summary>The run the hours went onto an invoice with; null while they are open. An hour is on one run at most, and only the run gives it back.</summary>
    public long? BillingRunId { get; set; }

    public BillingRun? BillingRun { get; set; }
}

/// <summary>The hours that went onto one invoice (table <c>projects.BillingRun</c>). A project has one with a draft at most: the database holds it.</summary>
internal sealed class BillingRun : CompanyEntity
{
    public const int NumberLength = 100;

    public long ProjectId { get; set; }

    public Project? Project { get; set; }

    public BillingRunStatus Status { get; set; } = BillingRunStatus.Drafted;

    public DateOnly FromDate { get; set; }

    public DateOnly ToDate { get; set; }

    public TimeGrouping Grouping { get; set; }

    [AuditRight(ProjectsModule.Write)]
    public decimal Hours { get; set; }

    /// <summary>What the invoice came to without tax when it was made.</summary>
    [AuditRight(ProjectsModule.Write)]
    public decimal Amount { get; set; }

    public string Currency { get; set; } = string.Empty;

    [NoAudit]
    public Guid DocumentAppId { get; set; }

    /// <summary>The number of the invoice once it is issued.</summary>
    public string? DocumentNumber { get; set; }
}

/// <summary>
/// The stopwatch of a person (table <c>projects.RunningTimer</c>): one at most, held by the database. It keeps only the moment it started; what it counted is worked out
/// when it stops. It is nobody else's business, so it is in no log.
/// </summary>
internal sealed class RunningTimer : CompanyEntity, INotAudited, INotInChangeLog
{
    public long PersonId { get; set; }

    public long ProjectId { get; set; }

    public Project? Project { get; set; }

    /// <summary>When it started (UTC).</summary>
    public DateTime StartedDate { get; set; }

    public string? Description { get; set; }

    public bool Billable { get; set; } = true;
}
