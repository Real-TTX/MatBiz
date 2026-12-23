using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Todos;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Todos;

/// <summary>
/// "Zu erledigen" for the one who acts (<c>IBizHost.Actor</c>, K-17): the points of the modules that are on and whose right the person has,
/// the points given to the person, and the person's own points. Own points can be written, changed and deleted; every visible point can be
/// ticked off and opened again.
/// </summary>
public interface ITodos
{
    /// <summary>A page of the visible points: open ones by due date (no date last), done ones newest first.</summary>
    /// <exception cref="Contracts.BizException"><c>no_company</c>, <c>forbidden</c> (nobody).</exception>
    Task<PageResult<TodoDto>> ListAsync(TodoQuery query, CancellationToken ct = default);

    /// <summary>One visible point; null when there is none (or the person may not see it).</summary>
    Task<TodoDto?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>How many visible points are open.</summary>
    Task<int> OpenCountAsync(CancellationToken ct = default);

    /// <summary>How many visible points are open and due today or earlier (in the person's time zone): the count at the menu entry.</summary>
    Task<int> DueCountAsync(CancellationToken ct = default);

    /// <summary>Writes an own point and publishes <see cref="TodoEvents.Created"/>.</summary>
    /// <exception cref="Contracts.BizException"><c>no_company</c>, <c>forbidden</c>, a rule at its field (<c>required</c>, <c>too_long</c>, <c>invalid</c>).</exception>
    Task<TodoDto> CreateAsync(TodoInput input, CancellationToken ct = default);

    /// <summary>Changes an own point (title, due date, note, assignee) and publishes <see cref="TodoEvents.Changed"/> when the title, the date or the assignee changed.</summary>
    /// <exception cref="Contracts.BizException"><c>not_found</c>, <c>not_own</c> (a module's point), <c>conflict</c>, a rule of the input.</exception>
    Task<TodoDto> UpdateAsync(Guid id, TodoInput input, long? revision, CancellationToken ct = default);

    /// <summary>Deletes an own point (softly) and publishes <see cref="TodoEvents.Removed"/>.</summary>
    /// <exception cref="Contracts.BizException"><c>not_found</c>, <c>not_own</c>, <c>conflict</c>.</exception>
    Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default);

    /// <summary>Ticks a point off (<see cref="TodoClosedBy.Person"/>) and publishes <see cref="TodoEvents.Done"/>; a done point stays as it is.</summary>
    /// <exception cref="Contracts.BizException"><c>not_found</c>.</exception>
    Task<TodoDto> CloseAsync(Guid id, CancellationToken ct = default);

    /// <summary>Opens a done point again and publishes <see cref="TodoEvents.Changed"/>; an open point stays as it is.</summary>
    /// <exception cref="Contracts.BizException"><c>not_found</c>.</exception>
    Task<TodoDto> ReopenAsync(Guid id, CancellationToken ct = default);
}

/// <summary>
/// What a module reports as a point of "Zu erledigen" (<see cref="ITodoSink.RaiseAsync"/>). The title is a text key with values, never a
/// finished sentence: every person reads it in their language, and an industry can swap terms (K-06).
/// </summary>
/// <param name="Key">The stable key, starting with the module and a dot (<c>invoicing.invoice.overdue:&lt;id&gt;</c>, at most 200 characters).</param>
/// <param name="Module">The module that reports it.</param>
/// <param name="Kind">The kind (<c>invoice.overdue</c>).</param>
/// <param name="TitleKey">The text key of the title; the key with <c>.Line</c> appended is the second line, when the catalogue has it.</param>
public sealed record TodoSignal(string Key, string Module, string Kind, string TitleKey)
{
    /// <summary>The values of the placeholders <c>{0}</c>, <c>{1}</c> … of title and second line.</summary>
    public IReadOnlyList<string> Args { get; init; } = [];

    /// <summary>The record it is about; null for none.</summary>
    public RecordRef? Record { get; init; }

    /// <summary>The text key of the button; null for none.</summary>
    public string? ActionKey { get; init; }

    /// <summary>Where the button leads: a local path (starts with <c>/</c>, not <c>//</c>).</summary>
    public string? ActionHref { get; init; }

    /// <summary>An icon of the MatUi sprite.</summary>
    public string Icon { get; init; } = "list-checks";

    /// <summary>How pressing it is.</summary>
    public TodoSeverity Severity { get; init; } = TodoSeverity.Info;

    /// <summary>When it is due; null for no date.</summary>
    public DateOnly? DueDate { get; init; }

    /// <summary>
    /// The right that makes it visible (<c>invoicing.read</c>); null for every member of the company. When the kind of <see cref="Record"/> declares a
    /// right, only who has that too sees the point (or its <see cref="Records.RecordTypeDefinition.DecideRight"/>).
    /// </summary>
    public string? Permission { get; init; }

    /// <summary>The person it is given to; null for nobody.</summary>
    public long? AssigneePersonId { get; init; }
}

/// <summary>
/// Where the modules put their points (in the company of the actor: a <see cref="ITodoSource"/> during a refresh, or a handler of an
/// event, both as the system of the company). A point a person ticked off stays closed until its module resolves it; only a report after
/// that opens it again, so nothing ticked off comes back every hour.
/// </summary>
public interface ITodoSink
{
    /// <summary>Creates the point of <see cref="TodoSignal.Key"/> or brings it up to date (<see cref="TodoEvents.Created"/>, <see cref="TodoEvents.Changed"/>).</summary>
    /// <exception cref="Contracts.BizException"><c>no_company</c>, <c>invalid</c> (a key without the module, an address that is not local).</exception>
    Task RaiseAsync(TodoSignal signal, CancellationToken ct = default);

    /// <summary>Resolves the point of <paramref name="key"/> (<see cref="TodoClosedBy.Module"/>); nothing when there is none.</summary>
    Task ResolveAsync(string key, CancellationToken ct = default);

    /// <summary>
    /// Ticks the point of <paramref name="key"/> off as a person would (<see cref="TodoClosedBy.Person"/>, E-14's action "Punkt schließen"):
    /// it stays closed until its module resolves it and reports it anew; a point that is done stays as it is; nothing when there is none.
    /// </summary>
    Task CloseAsync(string key, CancellationToken ct = default);

    /// <summary>Resolves every point of <paramref name="module"/> and <paramref name="kind"/> whose key is not in <paramref name="liveKeys"/>.</summary>
    Task ResolveMissingAsync(string module, string kind, IReadOnlyCollection<string> liveKeys, CancellationToken ct = default);
}

/// <summary>
/// A module's source of points: the kernel's <see cref="TodoRefresher"/> asks it once after the start and every hour, per company where its
/// module is on, as the system of that company. Registered with <see cref="TodoSources.AddTodoSource{T}"/>.
/// </summary>
public interface ITodoSource
{
    /// <summary>The module of the source: it is asked only where the module is on.</summary>
    string Module { get; }

    /// <summary>Reports the points of now (<see cref="ITodoSink.RaiseAsync"/>) and resolves the rest (<see cref="ITodoSink.ResolveMissingAsync"/>).</summary>
    Task RefreshAsync(ITodoSink sink, CancellationToken ct);
}

/// <summary>The rules of "Zu erledigen" the pages share.</summary>
public static class TodoRules
{
    /// <summary>Whether <paramref name="href"/> is a local path: it starts with one slash, not two, and has no backslash.</summary>
    public static bool IsLocalPath(string? href) =>
        href is { Length: > 0 } h && h[0] == '/' && (h.Length == 1 || h[1] != '/') && !h.Contains('\\', StringComparison.Ordinal);
}

/// <summary>Registering sources of points.</summary>
public static class TodoSources
{
    /// <summary>A source of points (scoped, in the module's <c>ConfigureServices</c>).</summary>
    public static IServiceCollection AddTodoSource<T>(this IServiceCollection services)
        where T : class, ITodoSource
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddScoped<ITodoSource, T>();
    }
}
