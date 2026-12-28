using MatBiz.Contracts.Connections;

namespace MatBiz.Contracts.Tasks;

/// <summary>How the connection of a company with MatDo stands (C-08).</summary>
public enum TaskBoardState
{
    /// <summary>There is none.</summary>
    NotConnected = 0,

    /// <summary>A code is waiting to be confirmed in MatDo.</summary>
    Pending = 1,

    /// <summary>Connected.</summary>
    Connected = 2,

    /// <summary>Was connected; only "Neu verbinden" helps.</summary>
    Reconnect = 3,
}

/// <summary>What the page and the card of MatDo show. Never the key.</summary>
/// <param name="State">How it stands.</param>
/// <param name="Address">The address of MatDo; null for none.</param>
public sealed record TaskBoardStatusDto(TaskBoardState State, string? Address)
{
    /// <summary>Who signs in while <see cref="TaskBoardState.Pending"/>, for everybody else; null for the person itself, who gets the code.</summary>
    public string? StartedBy { get; init; }

    /// <summary>The code to compare in MatDo, while <see cref="TaskBoardState.Pending"/>; only for the person who started.</summary>
    public string? Code { get; init; }

    /// <summary>The page of MatDo that confirms it.</summary>
    public string? VerificationUrl { get; init; }

    /// <summary>Until when the code is valid.</summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>The name MatDo shows for this MatBiz under "Verbundene Apps".</summary>
    public string? DeviceName { get; init; }

    /// <summary>The account in MatDo that gets the tasks; null as long as nobody asked.</summary>
    public string? Account { get; init; }

    /// <summary>Who connected: what this person sees goes out; null as long as nobody did.</summary>
    public string? ConnectedBy { get; init; }

    /// <summary>Whether the reader is that person: only they see and choose the projects of their account.</summary>
    public bool IsMine { get; init; }

    /// <summary>The project in MatDo; null as long as there is none.</summary>
    public string? Project { get; init; }

    /// <summary>The team of the project: its members see the tasks; null for a personal one.</summary>
    public string? Team { get; init; }

    /// <summary>Whether somebody has to choose the project: MatDo has one of this name already, or the chosen one is gone.</summary>
    public bool NeedsProject { get; init; }

    /// <summary>Whether points of "Zu erledigen" go to MatDo.</summary>
    public bool Push { get; init; }

    /// <summary>How many open tasks lie in MatDo.</summary>
    public int Open { get; init; }

    /// <summary>How many points wait for their next attempt.</summary>
    public int Waiting { get; init; }

    /// <summary>How many points MatDo refused.</summary>
    public int Failed { get; init; }

    /// <summary>Until when MatBiz waits because MatDo had too many calls; null for no pause.</summary>
    public DateTimeOffset? PausedUntil { get; init; }

    /// <summary>What is wrong now, in the language of the reader; null for nothing.</summary>
    public string? Problem { get; init; }

    /// <summary>The last check; null for never.</summary>
    public ConnectionCheckDto? LastCheck { get; init; }
}

/// <summary>A project of MatDo the tasks can go to.</summary>
/// <param name="Id">Its id in MatDo.</param>
/// <param name="Name">Its name.</param>
/// <param name="Team">Its team; null for a personal one.</param>
public sealed record TaskBoardProjectDto(string Id, string Name, string? Team);

/// <summary>A point of "Zu erledigen" as it goes to MatDo: nothing else of it leaves MatBiz (no second line, no note).</summary>
/// <param name="Title">The title in the language of the company.</param>
/// <param name="Link">The address of the record in MatBiz; null as long as MatBiz knows no public address.</param>
/// <param name="DueDate">When it is due; null for no date.</param>
/// <param name="Priority">1 (urgent) to 4 (none), as MatDo counts.</param>
/// <param name="ProjectId">The project in MatDo.</param>
public sealed record TaskPush(string Title, string? Link, DateOnly? DueDate, int Priority, string ProjectId);
