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

    /// <summary>
    /// A tick went out and nobody knows whether it arrived: MatDo moves a repeating task on with every one, so it is looked up before the next. Null once that is known.
    /// </summary>
    public DateTime? CompleteTriedAt { get; set; }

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
        (RemoteTaskId, MayExist, IsDoneThere, CompleteTriedAt, ClientId) = (null, false, false, null, Guid.CreateVersion7());
        (SentTitle, SentLink, SentDueDate, SentPriority, SentProjectId) = (null, null, null, 0, null);
    }

    /// <summary>What has to go to MatDo so that the task is as the point: always from what is true now, never from an event, so one that comes twice changes nothing.</summary>
    /// <param name="fate">What became of the point.</param>
    /// <param name="wish">The task as it should be; only with <see cref="TodoFate.Open"/>.</param>
    public TaskAction Next(TodoFate fate, TaskPush? wish)
    {
        if (fate == TodoFate.Open && wish is not null)
        {
            return Status == TaskLinkStatus.Gone ? TaskAction.None
                : RemoteTaskId is null ? TaskAction.Create
                : IsDoneThere || CompleteTriedAt is not null ? TaskAction.Reopen
                : Changes(wish).Any ? TaskAction.Update : TaskAction.None;
        }

        return Status == TaskLinkStatus.Gone || (RemoteTaskId is null && !MayExist) ? TaskAction.None
            : fate == TodoFate.Deleted ? TaskAction.Delete
            : IsDoneThere ? TaskAction.None : TaskAction.Complete;
    }
}

/// <summary>
/// The text of a task in MatDo: the link of MatBiz and whatever people wrote around it. MatDo takes only the whole text, so a new link goes into what is there now and never
/// takes a word of theirs away.
/// </summary>
internal static class TaskNotes
{
    /// <summary>The longest text MatDo keeps; it cuts the rest off.</summary>
    public const int MaxLength = 10_000;

    /// <summary>The text with <paramref name="link"/> in the place of <paramref name="old"/>, else in front of it; as it is when there is no room.</summary>
    public static string? With(string? text, string? old, string? link)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return link;
        }

        string next;
        if (old is not null && PlaceOf(text, old) is >= 0 and var at)
        {
            var after = text[(at + old.Length)..];
            next = text[..at] + (link is not null ? link + after : after.StartsWith("\r\n", StringComparison.Ordinal) ? after[2..] : after.StartsWith('\n') ? after[1..] : after);
        }
        else if (link is null || PlaceOf(text, link) >= 0)
        {
            return text;
        }
        else
        {
            next = link + "\n" + text;
        }

        return next.Length > MaxLength ? text : string.IsNullOrWhiteSpace(next) ? null : next;
    }

    /// <summary>Where the link stands by itself: a longer one that begins the same is another link.</summary>
    private static int PlaceOf(string text, string link)
    {
        for (var at = text.IndexOf(link, StringComparison.Ordinal); at >= 0; at = text.IndexOf(link, at + 1, StringComparison.Ordinal))
        {
            var end = at + link.Length;
            if ((at == 0 || char.IsWhiteSpace(text[at - 1])) && (end == text.Length || char.IsWhiteSpace(text[end])))
            {
                return at;
            }
        }

        return -1;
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
