using MatBiz.Contracts.Tasks;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Todos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Tasks;

/// <summary>How a point stands in MatDo.</summary>
internal enum TaskLinkStatus
{
    /// <summary>Something has to go there (<see cref="TaskLink.PendingAction"/>).</summary>
    Pending = 0,

    /// <summary>The open task is as the point is.</summary>
    Pushed = 1,

    /// <summary>Nothing open there: ticked off, deleted with its point, or never sent.</summary>
    Completed = 2,

    /// <summary>A person deleted the task in MatDo: it does not come back for the same occasion.</summary>
    Gone = 3,

    /// <summary>MatDo refused it for good; it is tried again when the point changes or somebody presses "Prüfen".</summary>
    Failed = 4,
}

/// <summary>What a point needs in MatDo.</summary>
internal enum TaskAction
{
    None = 0,
    Create = 1,
    Update = 2,
    Complete = 3,
    Reopen = 4,
    Delete = 5,
}

/// <summary>What became of a point since its task went out.</summary>
internal enum TodoFate
{
    /// <summary>Open, and the person who connected sees it.</summary>
    Open = 0,

    /// <summary>Open, but not to be seen any more: its module is off, a right is gone, somebody else has it.</summary>
    Hidden = 1,

    /// <summary>Done in MatBiz.</summary>
    Closed = 2,

    /// <summary>A person deleted their own point.</summary>
    Deleted = 3,
}

/// <summary>
/// A point of "Zu erledigen" and its task in MatDo, table <c>kernel.TaskLink</c> (C-08): one row per point, so that it never gets a second task. What was sent last stands
/// beside it: only what changed in MatBiz goes out again, and what a person did in MatDo stays.
/// </summary>
internal sealed class TaskLink : CompanyEntity, INotAudited, INotInChangeLog
{
    public const int RemoteIdLength = 40;

    public const int TitleLength = 500;

    public const int LinkLength = 1000;

    /// <summary>The point (<c>Todo.AppId</c>).</summary>
    public Guid TodoId { get; set; }

    /// <summary>The id MatDo knows the task by, chosen here before it is sent: a lost answer is asked for again with the same one.</summary>
    public Guid ClientId { get; set; }

    /// <summary>The task; null as long as MatDo has not answered.</summary>
    public string? RemoteTaskId { get; set; }

    /// <summary>A creation went out without an answer: the task may be there.</summary>
    public bool MayExist { get; set; }

    /// <summary>MatBiz ticked the task off.</summary>
    public bool IsDoneThere { get; set; }

    public TaskLinkStatus Status { get; set; }

    public TaskAction PendingAction { get; set; }

    public int Attempts { get; set; }

    public DateTime? NextAttempt { get; set; }

    /// <summary>Until when the one who sends it has it alone; a worker that died gives it back this way.</summary>
    public DateTime? LeaseUntil { get; set; }

    /// <summary>The text key of what went wrong last.</summary>
    public string? Error { get; set; }

    /// <summary>MatDo's words for it, cleaned.</summary>
    public string? ErrorDetail { get; set; }

    public string? SentTitle { get; set; }

    public string? SentLink { get; set; }

    public DateOnly? SentDueDate { get; set; }

    public int SentPriority { get; set; }

    public string? SentProjectId { get; set; }

    /// <summary>What was sent last; null for nothing.</summary>
    public TaskPush? Sent => SentTitle is { } title && SentProjectId is { } project ? new TaskPush(title, SentLink, SentDueDate, SentPriority, project) : null;

    /// <summary>Notes what goes out now.</summary>
    public void Send(TaskPush task) =>
        (SentTitle, SentLink, SentDueDate, SentPriority, SentProjectId) = (task.Title, task.Link, task.DueDate, task.Priority, task.ProjectId);

    /// <summary>Which fields differ from what was sent last.</summary>
    public TaskChange Changes(TaskPush task) => Sent is not { } sent
        ? TaskChange.All(task)
        : new TaskChange(task, sent.Title != task.Title, sent.Link != task.Link, sent.DueDate != task.DueDate, sent.Priority != task.Priority, sent.ProjectId != task.ProjectId);

    /// <summary>There is no task any more: the next one is a new one, with an id of its own.</summary>
    public void Forget()
    {
        (RemoteTaskId, MayExist, IsDoneThere, ClientId) = (null, false, false, Guid.CreateVersion7());
        (SentTitle, SentLink, SentDueDate, SentPriority, SentProjectId) = (null, null, null, 0, null);
    }

    /// <summary>What has to go to MatDo so that the task is as the point: always from what is true now, never from an event, so a call that runs twice changes nothing.</summary>
    /// <param name="fate">What became of the point.</param>
    /// <param name="wish">The task as it should be; only with <see cref="TodoFate.Open"/>.</param>
    public TaskAction Next(TodoFate fate, TaskPush? wish)
    {
        if (fate == TodoFate.Open && wish is not null)
        {
            return Status == TaskLinkStatus.Gone ? TaskAction.None
                : RemoteTaskId is null ? TaskAction.Create
                : IsDoneThere ? TaskAction.Reopen
                : Changes(wish).Any ? TaskAction.Update : TaskAction.None;
        }

        return Status == TaskLinkStatus.Gone || (RemoteTaskId is null && !MayExist) ? TaskAction.None
            : fate == TodoFate.Deleted ? TaskAction.Delete
            : IsDoneThere ? TaskAction.None : TaskAction.Complete;
    }
}

internal sealed class TaskLinkConfiguration : IEntityTypeConfiguration<TaskLink>
{
    public void Configure(EntityTypeBuilder<TaskLink> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.TodoId }).IsUnique();
        builder.HasIndex(x => new { x.CompanyId, x.Status, x.NextAttempt });
        builder.Property(x => x.RemoteTaskId).HasMaxLength(TaskLink.RemoteIdLength);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.PendingAction).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Error).HasMaxLength(100);
        builder.Property(x => x.ErrorDetail).HasMaxLength(TaskWords.MaxSentence);
        builder.Property(x => x.SentTitle).HasMaxLength(TaskLink.TitleLength);
        builder.Property(x => x.SentLink).HasMaxLength(TaskLink.LinkLength);
        builder.Property(x => x.SentProjectId).HasMaxLength(TaskLink.RemoteIdLength);
        builder.Ignore(x => x.Sent);
    }
}
