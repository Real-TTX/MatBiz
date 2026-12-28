using MatBiz.Contracts;
using MatBiz.Contracts.Tasks;

namespace MatBiz.Kernel.Tasks;

/// <summary>
/// The door to MatDo (C-08): its API for apps (<c>/api/apps/v1</c>, docs/APP-API.md of MatDo). Every method asks once and answers, or says what went wrong with a
/// <see cref="TaskBoardException"/>; whoever calls decides about another attempt.
/// </summary>
public interface ITaskBoard
{
    /// <summary>Asks for a code (<c>POST device/start</c>); needs no key.</summary>
    Task<TaskSignIn> StartSignInAsync(string address, string deviceName, CancellationToken ct = default);

    /// <summary>Asks whether somebody decided about the code (<c>POST device/poll</c>). MatDo hands the key out exactly once.</summary>
    Task<TaskSignInAnswer> PollAsync(string address, string deviceCode, CancellationToken ct = default);

    /// <summary>Whose key it is (<c>GET me</c>).</summary>
    Task<TaskAccount> MeAsync(TaskTarget target, CancellationToken ct = default);

    /// <summary>Makes the project (<c>POST projects</c>); null when MatDo has one of this name already.</summary>
    Task<string?> EnsureProjectAsync(TaskTarget target, string name, CancellationToken ct = default);

    /// <summary>The projects tasks can go to, by name: no inbox and no archived one (<c>GET changes</c>, only its projects). <paramref name="isDrawing"/>: a page waits for it, so it gets less time.</summary>
    Task<IReadOnlyList<TaskBoardProjectDto>> ProjectsAsync(TaskTarget target, bool isDrawing = false, CancellationToken ct = default);

    /// <summary>Whether the account still sees the project (<c>GET projects/{id}/members</c>).</summary>
    Task<bool> HasProjectAsync(TaskTarget target, string projectId, CancellationToken ct = default);

    /// <summary>Makes a task (<c>POST tasks</c>). The same <paramref name="clientId"/> again answers the same task; <see cref="TaskBoardProblem.NotThere"/> when that one was deleted.</summary>
    Task<TaskAnswer> CreateTaskAsync(TaskTarget target, Guid clientId, TaskPush task, CancellationToken ct = default);

    /// <summary>The task as it is now (<c>PATCH tasks/{id}</c> without a field: MatDo changes nothing and answers the whole task; it has no call of its own for one task).</summary>
    Task<TaskAnswer> ReadTaskAsync(TaskTarget target, string id, CancellationToken ct = default);

    /// <summary>Changes the fields of <paramref name="change"/> (<c>PATCH tasks/{id}</c>); what a person wrote into other fields stays.</summary>
    Task<TaskAnswer> UpdateTaskAsync(TaskTarget target, string id, TaskChange change, CancellationToken ct = default);

    /// <summary>Ticks the task off (<c>POST tasks/{id}/complete</c>). A repeating task moves on with every call, so it is never sent twice blindly.</summary>
    Task CompleteTaskAsync(TaskTarget target, string id, CancellationToken ct = default);

    /// <summary>Opens a task that is ticked off (<c>POST tasks/{id}/reopen</c>); only for one MatDo says is completed: on an open repeating one it takes back the last tick.</summary>
    Task ReopenTaskAsync(TaskTarget target, string id, CancellationToken ct = default);

    /// <summary>Deletes the task (<c>DELETE tasks/{id}</c>); one that is gone already is fine.</summary>
    Task DeleteTaskAsync(TaskTarget target, string id, CancellationToken ct = default);
}

/// <summary>Where a call goes: address and key from one reading, so that a key never meets another address.</summary>
/// <param name="Address">The address without a slash at its end.</param>
/// <param name="Key">The key in plain text (<c>mdo_…</c>).</param>
public sealed record TaskTarget(string Address, string Key)
{
    /// <summary>Keeps the key out of logs.</summary>
    public override string ToString() => new Uri(Address).Authority;
}

/// <summary>A sign-in MatDo waits to be confirmed.</summary>
/// <param name="DeviceCode">What MatBiz asks with; never shown (it stands for the key).</param>
/// <param name="UserCode">What the person compares.</param>
/// <param name="VerificationUrl">The page that confirms it.</param>
/// <param name="Interval">The time between two questions.</param>
/// <param name="ExpiresIn">How long the code is valid.</param>
public sealed record TaskSignIn(string DeviceCode, string UserCode, string VerificationUrl, TimeSpan Interval, TimeSpan ExpiresIn)
{
    /// <summary>Keeps the device code out of logs.</summary>
    public override string ToString() => UserCode;
}

/// <summary>What came of a question about a sign-in.</summary>
public enum TaskSignInResult
{
    /// <summary>Nobody has decided yet.</summary>
    Pending = 0,

    /// <summary>Allowed: the key is there.</summary>
    Granted = 1,

    /// <summary>Refused in MatDo.</summary>
    Denied = 2,

    /// <summary>The code is no longer valid.</summary>
    Expired = 3,
}

/// <summary>The answer to a question about a sign-in.</summary>
/// <param name="Result">What came of it.</param>
/// <param name="Token">The key, only with <see cref="TaskSignInResult.Granted"/>.</param>
public sealed record TaskSignInAnswer(TaskSignInResult Result, string? Token = null)
{
    /// <summary>Keeps the key out of logs.</summary>
    public override string ToString() => Result.ToString();
}

/// <summary>The account a key belongs to.</summary>
/// <param name="Id">Its id in MatDo.</param>
/// <param name="Name">What to show: the name, else the address.</param>
public sealed record TaskAccount(string Id, string Name);

/// <summary>A task as MatDo answers it.</summary>
/// <param name="Id">Its id in MatDo.</param>
/// <param name="IsNew">Whether this call made it (201); false when it was there already (200).</param>
/// <param name="IsCompleted">Whether it is ticked off.</param>
public sealed record TaskAnswer(string Id, bool IsNew, bool IsCompleted)
{
    /// <summary>Its text, with what people wrote there; never kept and never logged.</summary>
    public string? Description { get; init; }

    /// <summary>When it was ticked off last, by the clock of MatDo; null for never.</summary>
    public DateTimeOffset? LastTick { get; init; }

    /// <summary>Keeps the words of people out of logs.</summary>
    public override string ToString() => Id;
}

/// <summary>Which fields of a task change: only those MatBiz changed itself, so that what a person did in MatDo stays.</summary>
/// <param name="Task">The task as it should be.</param>
/// <param name="Title">Whether the title goes along.</param>
/// <param name="Link">Whether the text goes along (<see cref="Description"/>).</param>
/// <param name="DueDate">Whether the date goes along.</param>
/// <param name="Priority">Whether the priority goes along.</param>
/// <param name="Project">Whether the project goes along.</param>
public sealed record TaskChange(TaskPush Task, bool Title, bool Link, bool DueDate, bool Priority, bool Project)
{
    /// <summary>The whole text of the task: MatDo replaces it, so for a task that is there it carries what people wrote (<see cref="TaskNotes"/>).</summary>
    public string? Description { get; init; } = Task.Link;

    /// <summary>Whether anything goes along.</summary>
    public bool Any => Title || Link || DueDate || Priority || Project;

    /// <summary>Every field.</summary>
    public static TaskChange All(TaskPush task) => new(task, true, true, true, true, true);
}

/// <summary>Why MatDo did not do it.</summary>
public enum TaskBoardProblem
{
    /// <summary>No answer.</summary>
    Unreachable = 0,

    /// <summary>The certificate is not accepted.</summary>
    Certificate = 1,

    /// <summary>Something else answers there.</summary>
    NoMatDo = 2,

    /// <summary>MatDo has trouble itself (5xx).</summary>
    Busy = 3,

    /// <summary>Too many calls (429).</summary>
    TooMany = 4,

    /// <summary>MatDo does not take the key (401): only a new sign-in helps.</summary>
    Unauthorized = 5,

    /// <summary>What was asked for is not there (404 of MatDo itself).</summary>
    NotThere = 6,

    /// <summary>MatDo says no, with a sentence.</summary>
    Refused = 7,
}

/// <summary>MatDo said no or did not answer. Its message is only the kind; <see cref="Words"/> are cleaned words of MatDo.</summary>
public sealed class TaskBoardException : BizException
{
    /// <summary>The key is not taken.</summary>
    public const string UnauthorizedCode = "tasks_unauthorized";

    /// <summary>Too many calls.</summary>
    public const string RateLimitedCode = "tasks_rate_limited";

    /// <summary>Everything else.</summary>
    public const string RefusedCode = "tasks_refused";

    /// <summary>A problem.</summary>
    public TaskBoardException(TaskBoardProblem problem, string? words = null)
        : base(CodeOf(problem), KeyOf(problem), problem == TaskBoardProblem.Refused ? [words ?? string.Empty] : [])
    {
        Problem = problem;
        Words = words;
    }

    /// <summary>What went wrong.</summary>
    public TaskBoardProblem Problem { get; }

    /// <summary>MatDo's own sentence, cleaned; null for none.</summary>
    public string? Words { get; }

    /// <summary>The field of the call MatDo names (<c>projectId</c>).</summary>
    public string? Wrong { get; init; }

    /// <summary>How long MatDo asks to wait; null when it does not say.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>Whether MatDo may have done it all the same: the answer is missing, not the call.</summary>
    public bool MayHaveArrived { get; init; }

    /// <summary>The sentence of a problem.</summary>
    internal static string KeyOf(TaskBoardProblem problem) => "tasks.Problem." + problem;

    private static string CodeOf(TaskBoardProblem problem) => problem switch
    {
        TaskBoardProblem.Unauthorized => UnauthorizedCode,
        TaskBoardProblem.TooMany => RateLimitedCode,
        _ => RefusedCode,
    };
}
