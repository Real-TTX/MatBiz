using MatBiz.Contracts.Records;

namespace MatBiz.Contracts.Todos;

/// <summary>How pressing a point of "Zu erledigen" is.</summary>
public enum TodoSeverity
{
    /// <summary>Worth a look.</summary>
    Info = 0,

    /// <summary>Should be done soon.</summary>
    Warn = 1,

    /// <summary>Overdue or pressing.</summary>
    Urgent = 2,
}

/// <summary>Whether a point is still open.</summary>
public enum TodoState
{
    /// <summary>Still to do.</summary>
    Open = 0,

    /// <summary>Done (ticked off by a person or resolved by its module).</summary>
    Done = 1,
}

/// <summary>Who closed a point.</summary>
public enum TodoClosedBy
{
    /// <summary>A person ticked it off: it stays closed until its module resolves it.</summary>
    Person = 0,

    /// <summary>Its module resolved it: when the module reports it again, it opens again.</summary>
    Module = 1,
}

/// <summary>The events of "Zu erledigen" (K-17), payload <see cref="TodoEvent"/>.</summary>
public static class TodoEvents
{
    /// <summary>A point was created (by a person or a module).</summary>
    public const string Created = "kernel.todo.created";

    /// <summary>Its title, due date or assignee changed, or it was opened again.</summary>
    public const string Changed = "kernel.todo.changed";

    /// <summary>It was done (<see cref="TodoEvent.ClosedBy"/> says by whom).</summary>
    public const string Done = "kernel.todo.done";

    /// <summary>A person deleted an own point.</summary>
    public const string Removed = "kernel.todo.removed";

    /// <summary>The version of the payload.</summary>
    public const int Version = 1;
}

/// <summary>The payload of <see cref="TodoEvents"/>.</summary>
/// <param name="Id">The point.</param>
/// <param name="Key">The key a module gave it; null for an own point.</param>
/// <param name="Kind">The kind (<c>invoice.overdue</c>); null for an own point.</param>
/// <param name="Title">The title in the language of the company.</param>
/// <param name="DueDate">When it is due; null for no date.</param>
/// <param name="Record">The record it is about; null for none.</param>
/// <param name="AssigneePersonId">The person it was given to; null for nobody.</param>
/// <param name="ClosedBy">Who closed it (only <see cref="TodoEvents.Done"/>); else null.</param>
public sealed record TodoEvent(
    Guid Id,
    string? Key,
    string? Kind,
    string Title,
    DateOnly? DueDate,
    RecordRef? Record,
    long? AssigneePersonId,
    TodoClosedBy? ClosedBy);

/// <summary>Which points: open or done (null for both), only those of the one who acts, one page.</summary>
/// <param name="State">Open, done, or null for both.</param>
/// <param name="Mine">Only the points given to the one who acts and the own ones nobody else was given.</param>
/// <param name="Page">The page, from 1.</param>
/// <param name="PageSize">The rows of a page.</param>
public sealed record TodoQuery(TodoState? State = TodoState.Open, bool Mine = false, int Page = 1, int PageSize = 50);

/// <summary>
/// A point of "Zu erledigen" as the one who acts sees it: a module's point with its title and second line in the person's language, or an
/// own point with its free text.
/// </summary>
/// <param name="Id">Its id.</param>
/// <param name="Key">The key its module gave it; null for an own point.</param>
/// <param name="Module">The module that reported it; null for an own point.</param>
/// <param name="Kind">The kind (<c>invoice.overdue</c>); null for an own point.</param>
/// <param name="Title">The title.</param>
/// <param name="Line">The second line; null for none.</param>
/// <param name="Note">The note of an own point; null for none.</param>
/// <param name="Record">The record it is about; null for none.</param>
/// <param name="ActionTitle">The text of its button; null for none.</param>
/// <param name="ActionHref">Where its button leads (a local path); null for none.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Severity">How pressing it is.</param>
/// <param name="DueDate">When it is due; null for no date.</param>
/// <param name="AssigneePersonId">The person it was given to; null for nobody.</param>
/// <param name="AssigneeName">That person's name; null for nobody.</param>
/// <param name="State">Open or done.</param>
/// <param name="ClosedBy">Who closed it; null while it is open.</param>
/// <param name="ClosedUtc">When it was closed; null while it is open.</param>
/// <param name="IsOwn">A point a person wrote (it can be changed and deleted).</param>
/// <param name="IsDue">Open and due today or earlier.</param>
/// <param name="CreatedUtc">When it was created.</param>
/// <param name="Revision">The revision (for a change).</param>
public sealed record TodoDto(
    Guid Id,
    string? Key,
    string? Module,
    string? Kind,
    string Title,
    string? Line,
    string? Note,
    RecordRef? Record,
    string? ActionTitle,
    string? ActionHref,
    string Icon,
    TodoSeverity Severity,
    DateOnly? DueDate,
    long? AssigneePersonId,
    string? AssigneeName,
    TodoState State,
    TodoClosedBy? ClosedBy,
    DateTimeOffset? ClosedUtc,
    bool IsOwn,
    bool IsDue,
    DateTimeOffset CreatedUtc,
    long Revision);

/// <summary>What an own point is to be.</summary>
/// <param name="Title">The title (required, at most 200 characters).</param>
/// <param name="DueDate">When it is due; null for no date.</param>
/// <param name="Note">A note (at most 2000 characters).</param>
/// <param name="AssigneePersonId">A member of the company it is given to; null for nobody.</param>
/// <param name="Id">The id a client chose for a new point; null lets the server choose (ignored for a change).</param>
/// <param name="Revision">The revision the client saw (a change through the API); null checks nothing.</param>
public sealed record TodoInput(string? Title, DateOnly? DueDate = null, string? Note = null, long? AssigneePersonId = null, Guid? Id = null, long? Revision = null);
