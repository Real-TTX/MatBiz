using MatBiz.Domain.Projects;

namespace MatBiz.Contracts.Projects;

/// <summary>The events of the module projects, all of version 1.</summary>
public static class ProjectsEvents
{
    /// <summary>A project was made (<see cref="ProjectEvent"/>).</summary>
    public const string Created = "projects.project.created";

    /// <summary>A project was changed (<see cref="ProjectEvent"/>).</summary>
    public const string Updated = "projects.project.updated";

    /// <summary>A project is done (<see cref="ProjectEvent"/>); it comes instead of <see cref="Updated"/>.</summary>
    public const string Completed = "projects.project.completed";

    /// <summary>The hours of a project became the draft of an invoice (<see cref="ProjectBilledEvent"/>).</summary>
    public const string Billed = "projects.project.billed";

    /// <summary>Hours were booked (<see cref="TimeEvent"/>).</summary>
    public const string TimeBooked = "projects.time.booked";

    /// <summary>A budget is nearly used, once per project and threshold (<see cref="BudgetEvent"/>).</summary>
    public const string BudgetReached = "projects.budget.reached";
}

/// <summary>The names other modules and clients use.</summary>
public static class ProjectsNames
{
    /// <summary>The kind of record of a project.</summary>
    public const string ProjectRecord = "projects.project";
}

/// <summary>A project as it is after what happened. It names no money: who reads projects hears of it.</summary>
public sealed record ProjectEvent
{
    public required Guid Id { get; init; }

    public required string Number { get; init; }

    public required string Name { get; init; }

    public ProjectStatus Status { get; init; }

    public Guid? ContactId { get; init; }

    public string? ContactName { get; init; }

    public decimal? BudgetHours { get; init; }

    public decimal BookedHours { get; init; }
}

/// <summary>Hours a person booked; only who may read the hours of others hears of it.</summary>
public sealed record TimeEvent
{
    public required Guid Id { get; init; }

    public required Guid ProjectId { get; init; }

    public required string ProjectNumber { get; init; }

    public long PersonId { get; init; }

    public DateOnly WorkDate { get; init; }

    public decimal Hours { get; init; }

    public bool Billable { get; init; }

    public string? Description { get; init; }
}

/// <summary>A budget is nearly used.</summary>
public sealed record BudgetEvent
{
    /// <summary>The project.</summary>
    public required Guid Id { get; init; }

    public required string Number { get; init; }

    /// <summary>The name of the project with how much is used, as a notification shows it.</summary>
    public required string Name { get; init; }

    /// <summary>The threshold in percent that was reached.</summary>
    public int Threshold { get; init; }

    /// <summary>The hours in percent of their budget; null without one.</summary>
    public int? HoursPercent { get; init; }

    /// <summary>The money in percent of its budget; null without one.</summary>
    public int? AmountPercent { get; init; }
}

/// <summary>The hours of a project became the draft of an invoice.</summary>
public sealed record ProjectBilledEvent
{
    /// <summary>The project.</summary>
    public required Guid Id { get; init; }

    public required string Number { get; init; }

    public required string Name { get; init; }

    /// <summary>The run.</summary>
    public Guid RunId { get; init; }

    /// <summary>The invoice.</summary>
    public Guid DocumentId { get; init; }

    public DateOnly FromDate { get; init; }

    public DateOnly ToDate { get; init; }

    public decimal Hours { get; init; }

    /// <summary>The amount without tax.</summary>
    public decimal Amount { get; init; }

    public required string Currency { get; init; }
}
