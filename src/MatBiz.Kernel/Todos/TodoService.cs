using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Todos;

/// <summary>
/// <see cref="ITodos"/> and <see cref="ITodoSink"/> on <c>kernel.Todo</c> (K-17). The four events <c>kernel.todo.*</c> go into the outbox in
/// the save of the change; their title is in the language of the company.
/// </summary>
internal sealed class TodoService(IBizHost host, KernelDbContext db, IModules modules, IAccounts accounts, IPeopleReader people, ICompanyClock clock) : ITodos, ITodoSink
{
    /// <summary>The record type of a point (the change log, the client's stream, the links of K-13).</summary>
    public const string RecordType = "kernel.todo";

    private const string Kernel = KernelManifest.ModuleId;

    // ------------------------------------------------------------------------------------------------------------- ITodos

    public async Task<PageResult<TodoDto>> ListAsync(TodoQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var actor = RequireCompany();
        var page = new PageQuery(query.Page, query.PageSize).Normalized();
        var visible = Visible(actor);
        var total = await visible.CountAsync(ct);
        var rows = visible;
        if (query.State is { } state)
        {
            rows = rows.Where(t => t.State == state);
        }

        if (query.Mine)
        {
            var me = actor.PersonId ?? -1;
            rows = rows.Where(t => t.AssigneeAccountId == me || (t.AssigneeAccountId == null && t.Key == null && t.CreateUserId == me));
        }

        var matching = await rows.CountAsync(ct);
        var ordered = query.State == TodoState.Done
            ? rows.OrderByDescending(t => t.ClosedAt).ThenByDescending(t => t.Id)
            : rows.OrderBy(t => t.State == TodoState.Done).ThenBy(t => t.DueDate == null).ThenBy(t => t.DueDate).ThenBy(t => t.Id);
        var items = await ordered.AsNoTracking().Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        return new PageResult<TodoDto>(await ToDtosAsync(items, ct), total, matching, page.Page, page.PageSize);
    }

    public async Task<TodoDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var actor = host.Actor;
        if (actor.CompanyId is null)
        {
            return null;
        }

        var todo = await Visible(actor).AsNoTracking().FirstOrDefaultAsync(t => t.AppId == id, ct);
        return todo is null ? null : (await ToDtosAsync([todo], ct))[0];
    }

    public async Task<int> OpenCountAsync(CancellationToken ct = default)
    {
        var actor = host.Actor;
        return actor.CompanyId is null ? 0 : await Visible(actor).CountAsync(t => t.State == TodoState.Open, ct);
    }

    public async Task<int> DueCountAsync(CancellationToken ct = default)
    {
        var actor = host.Actor;
        if (actor.CompanyId is null)
        {
            return 0;
        }

        var today = await clock.TodayAsync(ct);
        return await Visible(actor).CountAsync(t => t.State == TodoState.Open && t.DueDate != null && t.DueDate <= today, ct);
    }

    public async Task<TodoDto> CreateAsync(TodoInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        RequirePerson();
        var (title, note) = await ValidateAsync(input, ct);
        var todo = new Todo
        {
            Title = title,
            Note = note,
            DueDate = input.DueDate,
            AssigneeAccountId = input.AssigneePersonId,
            State = TodoState.Open,
        };
        if (input.Id is { } id && id != Guid.Empty)
        {
            todo.AppId = id;
        }

        db.Add(todo);
        await PublishAsync(TodoEvents.Created, todo, ct);
        await db.SaveChangesAsync(ct);
        return await RequireDtoAsync(todo.AppId, ct);
    }

    public async Task<TodoDto> UpdateAsync(Guid id, TodoInput input, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        RequirePerson();
        var todo = await FindOwnAsync(id, ct);
        db.ExpectRevision(todo, revision);
        var (title, note) = await ValidateAsync(input, ct);
        var changed = todo.Title != title || todo.DueDate != input.DueDate || todo.AssigneeAccountId != input.AssigneePersonId;
        todo.Title = title;
        todo.Note = note;
        todo.DueDate = input.DueDate;
        todo.AssigneeAccountId = input.AssigneePersonId;
        if (changed)
        {
            await PublishAsync(TodoEvents.Changed, todo, ct);
        }

        await db.SaveChangesAsync(ct);
        return await RequireDtoAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        RequirePerson();
        var todo = await FindOwnAsync(id, ct);
        db.ExpectRevision(todo, revision);
        await PublishAsync(TodoEvents.Removed, todo, ct);
        db.Remove(todo);
        await db.SaveChangesAsync(ct);
    }

    public async Task<TodoDto> CloseAsync(Guid id, CancellationToken ct = default)
    {
        var actor = RequireCompany();
        var todo = await Visible(actor).FirstOrDefaultAsync(t => t.AppId == id, ct) ?? throw NotFound();
        if (todo.State == TodoState.Open)
        {
            Close(todo, TodoClosedBy.Person);
            await PublishAsync(TodoEvents.Done, todo, ct);
            await db.SaveChangesAsync(ct);
        }

        return await RequireDtoAsync(id, ct);
    }

    public async Task<TodoDto> ReopenAsync(Guid id, CancellationToken ct = default)
    {
        var actor = RequireCompany();
        var todo = await Visible(actor).FirstOrDefaultAsync(t => t.AppId == id, ct) ?? throw NotFound();
        if (todo.State == TodoState.Done)
        {
            Open(todo);
            await PublishAsync(TodoEvents.Changed, todo, ct);
            await db.SaveChangesAsync(ct);
        }

        return await RequireDtoAsync(id, ct);
    }

    // ------------------------------------------------------------------------------------------------------------- ITodoSink

    public async Task RaiseAsync(TodoSignal signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        RequireCompany();
        Check(signal);
        var todo = await db.Set<Todo>().FirstOrDefaultAsync(t => t.Key == signal.Key, ct);
        if (todo is null)
        {
            todo = new Todo { Key = signal.Key, State = TodoState.Open };
            Apply(todo, signal);
            db.Add(todo);
            await PublishAsync(TodoEvents.Created, todo, ct);
            await db.SaveChangesAsync(ct);
            return;
        }

        // ticked off by a person: closed until the module resolves it
        if (todo.State == TodoState.Done && todo.ClosedBy == TodoClosedBy.Person)
        {
            return;
        }

        var before = (Title: TitleOf(todo, BizLanguages.Default), todo.DueDate, todo.AssigneeAccountId);
        var reopen = todo.State == TodoState.Done;
        Apply(todo, signal);
        if (reopen)
        {
            Open(todo);
        }

        if (reopen || before != (TitleOf(todo, BizLanguages.Default), todo.DueDate, todo.AssigneeAccountId))
        {
            await PublishAsync(TodoEvents.Changed, todo, ct);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task ResolveAsync(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        RequireCompany();
        var todo = await db.Set<Todo>().FirstOrDefaultAsync(t => t.Key == key, ct);
        if (todo is not null && await ResolveAsync(todo, ct))
        {
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task CloseAsync(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        RequireCompany();
        var todo = await db.Set<Todo>().FirstOrDefaultAsync(t => t.Key == key, ct);
        if (todo is not { State: TodoState.Open })
        {
            return;
        }

        Close(todo, TodoClosedBy.Person);
        await PublishAsync(TodoEvents.Done, todo, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task ResolveMissingAsync(string module, string kind, IReadOnlyCollection<string> liveKeys, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(module);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentNullException.ThrowIfNull(liveKeys);
        RequireCompany();
        var live = liveKeys.ToHashSet(StringComparer.Ordinal);
        var rows = await db.Set<Todo>()
            .Where(t => t.Module == module && t.Kind == kind && t.Key != null && !(t.State == TodoState.Done && t.ClosedBy == TodoClosedBy.Module))
            .ToListAsync(ct);
        var any = false;
        foreach (var todo in rows.Where(t => !live.Contains(t.Key!)))
        {
            any |= await ResolveAsync(todo, ct);
        }

        if (any)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    // ------------------------------------------------------------------------------------------------------------- the client's stream

    /// <summary>The visible points of <paramref name="ids"/> as <c>GET todos/{id}</c> answers them (K-16's <c>IChangeRecords</c>).</summary>
    internal async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var actor = host.Actor;
        if (actor.CompanyId is null || ids.Count == 0)
        {
            return new Dictionary<Guid, object>();
        }

        var rows = await Visible(actor).AsNoTracking().Where(t => ids.Contains(t.AppId)).ToListAsync(ct);
        return (await ToDtosAsync(rows, ct)).ToDictionary(d => d.Id, d => (object)d);
    }

    /// <summary>
    /// Whether the person <paramref name="personId"/> with <paramref name="rights"/> sees the point <paramref name="id"/> in the actor's company
    /// (the notifications ask it before they tell a subscriber about a point).
    /// </summary>
    internal Task<bool> SeesAsync(Guid id, long personId, IReadOnlySet<string> rights, bool isAdmin, CancellationToken ct) =>
        SeenBy(personId, rights, isAdmin).AnyAsync(t => t.AppId == id, ct);

    /// <summary>The points the person <paramref name="personId"/> with <paramref name="rights"/> sees in the actor's company (C-08 sends no other ones to MatDo).</summary>
    internal IQueryable<Todo> SeenBy(long personId, IReadOnlySet<string> rights, bool isAdmin) =>
        Visible(host.Actor with { PersonId = personId, Rights = rights, IsAdmin = isAdmin });

    // ------------------------------------------------------------------------------------------------------------- rules

    /// <summary>The text of <paramref name="key"/> with <paramref name="args"/>; the text without them when they do not fit its placeholders.</summary>
    internal static string Format(string language, string key, IReadOnlyList<string> args)
    {
        try
        {
            return Text.In(language, key, [.. args]);
        }
        catch (FormatException)
        {
            return Text.In(language, key);
        }
    }

    private static void Check(TodoSignal signal)
    {
        if (string.IsNullOrWhiteSpace(signal.Module) || string.IsNullOrWhiteSpace(signal.Kind) || string.IsNullOrWhiteSpace(signal.TitleKey)
            || string.IsNullOrWhiteSpace(signal.Key) || signal.Key.Length > Todo.KeyLength
            || !signal.Key.StartsWith(signal.Module + ".", StringComparison.Ordinal))
        {
            throw new BizException("invalid", "todos.Error.SignalInvalid", signal.Key) { Field = nameof(TodoSignal.Key) };
        }

        if (signal.ActionHref is not null && !TodoRules.IsLocalPath(signal.ActionHref))
        {
            throw new BizException("invalid", "todos.Error.HrefNotLocal") { Field = nameof(TodoSignal.ActionHref) };
        }
    }

    private static void Apply(Todo todo, TodoSignal signal)
    {
        todo.Module = signal.Module;
        todo.Kind = signal.Kind;
        todo.TitleKey = signal.TitleKey;
        todo.Args = JsonSerializer.Serialize(signal.Args ?? []);
        todo.RecordType = signal.Record?.Type;
        todo.RecordId = signal.Record?.Id;
        todo.ActionKey = signal.ActionKey;
        todo.ActionHref = signal.ActionHref;
        todo.Icon = string.IsNullOrWhiteSpace(signal.Icon) ? "list-checks" : signal.Icon;
        todo.Severity = signal.Severity;
        todo.DueDate = signal.DueDate;
        todo.Permission = signal.Permission;
        todo.AssigneeAccountId = signal.AssigneePersonId;
    }

    /// <summary>Resolves a point as its module: an open one is done (and published), one a person ticked off may open again at the next report.</summary>
    private async Task<bool> ResolveAsync(Todo todo, CancellationToken ct)
    {
        if (todo.State == TodoState.Open)
        {
            Close(todo, TodoClosedBy.Module);
            await PublishAsync(TodoEvents.Done, todo, ct);
            return true;
        }

        if (todo.ClosedBy != TodoClosedBy.Module)
        {
            todo.ClosedBy = TodoClosedBy.Module;
            return true;
        }

        return false;
    }

    private void Close(Todo todo, TodoClosedBy by)
    {
        todo.State = TodoState.Done;
        todo.ClosedBy = by;
        todo.ClosedAt = host.Clock.GetUtcNow().UtcDateTime;
    }

    private static void Open(Todo todo)
    {
        todo.State = TodoState.Open;
        todo.ClosedBy = null;
        todo.ClosedAt = null;
    }

    private async Task<(string Title, string? Note)> ValidateAsync(TodoInput input, CancellationToken ct)
    {
        var title = input.Title?.Trim() ?? string.Empty;
        if (title.Length == 0)
        {
            throw new BizException("required", "todos.Error.TitleRequired") { Field = nameof(TodoInput.Title) };
        }

        if (title.Length > Todo.TitleLength)
        {
            throw new BizException("too_long", "todos.Error.TitleTooLong", Todo.TitleLength) { Field = nameof(TodoInput.Title) };
        }

        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        if (note is { Length: > Todo.NoteLength })
        {
            throw new BizException("too_long", "todos.Error.NoteTooLong", Todo.NoteLength) { Field = nameof(TodoInput.Note) };
        }

        if (input.AssigneePersonId is { } assignee && (await people.FindAsync([assignee], ct)).Count == 0)
        {
            throw new BizException("invalid", "todos.Error.AssigneeUnknown") { Field = nameof(TodoInput.AssigneePersonId) };
        }

        return (title, note);
    }

    /// <summary>
    /// The points the actor sees: of the kernel and of the modules that are on; a module's point with its right (or without one) and the right to
    /// read its record, as the notifications ask for it (K-17), one given to the actor, and an own point the actor wrote.
    /// </summary>
    private IQueryable<Todo> Visible(BizActor actor)
    {
        var me = actor.PersonId ?? -1;
        var on = modules.On(actor.CompanyId).Select(m => m.Id).Append(Kernel).ToList();
        var admin = actor.IsAdmin;
        var rights = actor.Rights.ToList();

        // a point names its record (number, contact): who may not read that kind does not learn it here
        var unread = modules.AllContributions<RecordTypeDefinition>()
            .Where(d => d.Right is { } right && !actor.Has(right) && !(d.DecideRight is { } decide && actor.Has(decide)))
            .Select(d => d.Type).ToList();
        return db.Set<Todo>()
            .Where(t => t.Module == null || on.Contains(t.Module))
            .Where(t => t.AssigneeAccountId == me
                || (t.Key == null && t.CreateUserId == me)
                || (t.Key != null && (admin || ((t.Permission == null || rights.Contains(t.Permission)) && (t.RecordType == null || !unread.Contains(t.RecordType))))));
    }

    private async Task<Todo> FindOwnAsync(Guid id, CancellationToken ct)
    {
        var todo = await Visible(host.Actor).FirstOrDefaultAsync(t => t.AppId == id, ct) ?? throw NotFound();
        return todo.Key is null ? todo : throw new BizException("not_own", "todos.Error.NotOwn");
    }

    private async Task PublishAsync(string type, Todo todo, CancellationToken ct)
    {
        var companyId = host.Actor.CompanyId;
        var language = await db.Set<Company>().AsNoTracking().Where(c => c.Id == companyId).Select(c => c.Language).FirstOrDefaultAsync(ct)
                       ?? BizLanguages.Default;
        if (todo.AppId == Guid.Empty)
        {
            todo.AppId = Guid.CreateVersion7();
        }

        db.Publish(type, TodoEvents.Version, new TodoEvent(
            todo.AppId,
            todo.Key,
            todo.Kind,
            TitleOf(todo, BizLanguages.Normalize(language)),
            todo.DueDate,
            RecordOf(todo),
            todo.AssigneeAccountId,
            type == TodoEvents.Done ? todo.ClosedBy : null));
    }

    private async Task<TodoDto> RequireDtoAsync(Guid id, CancellationToken ct) =>
        await GetAsync(id, ct) ?? throw NotFound();

    private async Task<IReadOnlyList<TodoDto>> ToDtosAsync(IReadOnlyList<Todo> rows, CancellationToken ct)
    {
        var language = host.Actor.Language;
        var today = await clock.TodayAsync(ct);
        var ids = rows.Select(t => t.AssigneeAccountId).OfType<long>().Distinct().ToList();
        var names = ids.Count == 0 ? new Dictionary<long, string>() : (await accounts.FindAsync(ids, ct)).ToDictionary(p => p.Id, p => p.Name);
        return [.. rows.Select(t => new TodoDto(
            t.AppId,
            t.Key,
            t.Module,
            t.Kind,
            TitleOf(t, language),
            LineOf(t, language),
            t.Note,
            RecordOf(t),
            t.ActionKey is { } action ? Text.In(language, action) : null,
            t.ActionHref,
            t.Icon,
            t.Severity,
            t.DueDate,
            t.AssigneeAccountId,
            t.AssigneeAccountId is { } a ? names.GetValueOrDefault(a) : null,
            t.State,
            t.ClosedBy,
            t.ClosedAt is { } closed ? new DateTimeOffset(DateTime.SpecifyKind(closed, DateTimeKind.Utc)) : null,
            t.Key is null,
            t.State == TodoState.Open && t.DueDate is { } due && due <= today,
            new DateTimeOffset(DateTime.SpecifyKind(t.CreateDate, DateTimeKind.Utc)),
            t.Revision))];
    }

    /// <summary>The title of a point in <paramref name="language"/>.</summary>
    internal static string TitleOf(Todo todo, string language) =>
        todo.TitleKey is { } key ? Format(language, key, ArgsOf(todo)) : todo.Title ?? string.Empty;

    private static string? LineOf(Todo todo, string language) =>
        todo.TitleKey is { } key && TextCatalog.Find(key + ".Line", language) is not null ? Format(language, key + ".Line", ArgsOf(todo)) : null;

    private static IReadOnlyList<string> ArgsOf(Todo todo)
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(todo.Args) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static RecordRef? RecordOf(Todo todo) =>
        todo.RecordType is { } type && todo.RecordId is { } id ? new RecordRef(type, id) : null;

    private BizActor RequireCompany()
    {
        var actor = host.Actor;
        return actor.CompanyId is null ? throw new BizException("no_company", "kernel.Error.NoCompany") : actor;
    }

    private void RequirePerson()
    {
        if (RequireCompany().PersonId is null)
        {
            throw new BizException(BizActor.ForbiddenCode, "todos.Error.NoPerson");
        }
    }

    private static BizException NotFound() => new("not_found", "todos.Error.NotFound");
}
