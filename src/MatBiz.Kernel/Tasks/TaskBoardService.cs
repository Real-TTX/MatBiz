using MatBiz.Contracts;
using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Tasks;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Ai;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Tasks;

/// <summary>
/// The connection of the company with MatDo (<c>/Settings/Connections/MatDo</c>, C-08): sign in like a device, check, choose the project, disconnect. The key comes from MatDo
/// itself, nobody types it, and it never leaves again; it only ever goes to the address it came from. The points themselves go out through <see cref="TaskSync"/>.
/// <para>
/// The right is enough to see the state, to check, to switch the sending and to disconnect. Two things belong to one person, for what goes out is their view, their own points
/// included: the code goes only to the one who started, and only the one who connected sees and chooses the projects of their account.
/// </para>
/// </summary>
public sealed class TaskBoardService
{
    /// <summary>The id of the connection (its card, its last check).</summary>
    public const string ConnectionId = "matdo";

    /// <summary>The page of the connection.</summary>
    public const string Page = "/Settings/Connections/MatDo";

    /// <summary>Somebody else's sign-in waits.</summary>
    internal const string SomebodyConnectsCode = "sign_in_running";

    /// <summary>The longest name of a device MatDo keeps.</summary>
    private const int DeviceLength = 120;

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly TaskStore _store;
    private readonly TaskSync _sync;
    private readonly TaskSignIns _signIns;
    private readonly ITaskBoard _board;
    private readonly ConnectionChecks _checks;
    private readonly IAccounts _accounts;
    private readonly IAuditLog _audit;

    /// <summary>What MatDo listed in this scope: one request never waits twice for the list.</summary>
    private (long KeyRevision, IReadOnlyList<TaskBoardProjectDto> Projects)? _listed;

    // the context is internal, so the constructor is too: the kernel registers a factory
    internal TaskBoardService(
        IBizHost host, KernelDbContext db, TaskStore store, TaskSync sync, TaskSignIns signIns, ITaskBoard board, ConnectionChecks checks, IAccounts accounts, IAuditLog audit)
    {
        _host = host;
        _db = db;
        _store = store;
        _sync = sync;
        _signIns = signIns;
        _board = board;
        _checks = checks;
        _accounts = accounts;
        _audit = audit;
    }

    /// <summary>What the page and the card show. Asks nobody outside.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    public async Task<TaskBoardStatusDto> StatusAsync(CancellationToken ct = default)
    {
        var companyId = Demand();
        var binding = await _store.BindingAsync(ct);
        var waiting = _signIns.Of(companyId);
        if (waiting is { End: null })
        {
            if (waiting.Actor.PersonId != _host.Actor.PersonId)
            {
                return new TaskBoardStatusDto(TaskBoardState.Pending, waiting.Address) { StartedBy = await NameAsync(waiting.Actor.PersonId, ct) };
            }

            return new TaskBoardStatusDto(TaskBoardState.Pending, waiting.Address)
            {
                Code = waiting.SignIn.UserCode,
                VerificationUrl = waiting.SignIn.VerificationUrl,
                ExpiresAt = waiting.ExpiresAt,
                DeviceName = waiting.Device,
            };
        }

        var ended = waiting?.End is { } end ? Text.T("tasks.SignIn." + end) : null;
        if (binding is null)
        {
            return new TaskBoardStatusDto(TaskBoardState.NotConnected, waiting?.Address) { Problem = ended };
        }

        var isHere = await _sync.SeerAsync(binding, ct) is not null;
        var links = _db.Set<TaskLink>().AsNoTracking();
        var counts = await links.GroupBy(_ => 1).Select(g => new
        {
            Open = g.Count(l => l.RemoteTaskId != null && !l.IsDoneThere && l.Status != TaskLinkStatus.Gone),
            Waiting = g.Count(l => l.Status == TaskLinkStatus.Pending),
            Failed = g.Count(l => l.Status == TaskLinkStatus.Failed),
        }).FirstOrDefaultAsync(ct);
        var trouble = !binding.Push ? null : await links.Where(l => l.Error != null).OrderByDescending(l => l.UpdateDate).Select(l => new { l.Error, l.ErrorDetail }).FirstOrDefaultAsync(ct);
        var check = await _checks.LastAsync(ConnectionId, ct);
        var state = binding.IsRefused || !isHere ? TaskBoardState.Reconnect : TaskBoardState.Connected;
        var isMine = binding.Person == _host.Actor.PersonId;
        var connectedBy = await NameAsync(binding.Person, ct);
        return new TaskBoardStatusDto(state, binding.Target.Address)
        {
            DeviceName = binding.Device,
            Account = binding.AccountName,
            Project = binding.ProjectId is null ? null : binding.Project,
            Team = binding.Team,
            NeedsProject = state == TaskBoardState.Connected && binding.ProjectProblem is not null,
            ConnectedBy = connectedBy,
            IsMine = isMine,
            Push = binding.Push,
            Open = counts?.Open ?? 0,
            Waiting = counts?.Waiting ?? 0,
            Failed = counts?.Failed ?? 0,
            PausedUntil = binding.PausedUntil,
            LastCheck = check,

            // a sign-in that ended without a key says nothing about a connection that works
            Problem = (state == TaskBoardState.Connected ? null : ended) ?? (binding.IsRefused ? Text.T(TaskBoardException.KeyOf(TaskBoardProblem.Unauthorized))
                : !isHere ? Text.T("tasks.Problem.PersonGone")
                : binding.ProjectProblem is { } project ? ProjectProblem(project, binding.Project, isMine ? null : connectedBy)
                : check?.MessageKey is { } message ? Text.T(message)
                : trouble is not null ? Text.T(trouble.Error!, trouble.ErrorDetail ?? string.Empty) : null),
        };
    }

    private static string ProjectProblem(string problem, string project, string? other) => (problem == TaskSettings.ProjectTaken, other) switch
    {
        (true, null) => Text.T("tasks.Problem.ProjectTaken", project),
        (true, _) => Text.T("tasks.Problem.ProjectTaken.Other", project, other),
        (false, null) => Text.T("tasks.Problem.ProjectGone", project),
        _ => Text.T("tasks.Problem.ProjectGone.Other", project, other),
    };

    /// <summary>
    /// "Verbinden" and "Neu verbinden": asks MatDo for a code and waits in the background until somebody confirms it there. While the company is connected the stored address
    /// counts, not <paramref name="address"/>: another MatDo needs "Trennen" first.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>no_company</c>, <c>forbidden</c>, <c>sign_in_running</c> (somebody else's code waits); at the field <see cref="TaskSettings.Address"/>: <c>invalid</c> or what MatDo said.
    /// </exception>
    public async Task StartConnectAsync(string? address, CancellationToken ct = default)
    {
        var companyId = Demand();
        if (_host.Actor.PersonId is null)
        {
            // what goes out is what this person sees: MatBiz itself is nobody
            throw new BizException(BizActor.ForbiddenCode, "kernel.Error.Forbidden");
        }

        await DemandNobodyConnectsAsync(companyId, ct);
        var server = (await _store.BindingAsync(ct))?.Target.Address ?? AiSettings.AddressOf(address)
            ?? throw new BizException("invalid", "tasks.Error.Address") { Field = TaskSettings.Address };
        try
        {
            if (!await _signIns.StartAsync(_host.Actor, companyId, server, await DeviceAsync(companyId, ct), ct))
            {
                // both pressed at the same moment
                await DemandNobodyConnectsAsync(companyId, ct);
            }
        }
        catch (TaskBoardException ex)
        {
            var key = ex.Problem is TaskBoardProblem.NotThere or TaskBoardProblem.NoMatDo ? "tasks.Problem.NoInterface" : ex.TextKey;
            throw new BizException(ex.Code, key, [.. ex.Args]) { Field = TaskSettings.Address };
        }
    }

    /// <summary>"Jetzt prüfen" while waiting: asks MatDo once whether somebody decided.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>, or what MatDo said.</exception>
    public async Task<TaskBoardStatusDto> PollAsync(CancellationToken ct = default)
    {
        await _signIns.AskAsync(Demand(), ct);
        return await StatusAsync(ct);
    }

    /// <summary>"Abbrechen" while waiting; an earlier connection stays as it was.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    public void CancelConnect() => _signIns.Forget(Demand());

    /// <summary>Whether the one who started a sign-in may still connect: rights, membership and account as they are now, not as they were when it began.</summary>
    internal async Task<bool> MayStillConnectAsync() =>
        _host.Actor.PersonId is { } person && await _sync.SeerAsync(person, CancellationToken.None) is { } seer && (seer.IsAdmin || seer.Rights.Contains(KernelRights.ConnectionsManage));

    /// <summary>Keeps the key of a confirmed sign-in together with its address, in one save. Not cancelled by anybody: MatDo gives the key out once.</summary>
    internal async Task KeepKeyAsync(string address, string device, string token)
    {
        Demand();
        await _store.WriteAsync(
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                [TaskSettings.Address] = address,
                [TaskSettings.Key] = token,
                [TaskSettings.Device] = device,
                [TaskSettings.Person] = _host.Actor.PersonId?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                [TaskSettings.AccountId] = null,
                [TaskSettings.AccountName] = null,
                [TaskSettings.Refused] = null,
                [TaskSettings.PausedUntil] = null,
            },
            onlyFor: null, CancellationToken.None);
    }

    /// <summary>What comes after the key: the entry in the audit log, the account, the project, the points. It may fail, the worker catches up on it.</summary>
    internal async Task SettleAsync()
    {
        await NoteAsync(CancellationToken.None, TaskSettings.Address, TaskSettings.Key);
        await _checks.ClearAsync(ConnectionId, CancellationToken.None);
        await CheckAsync(CancellationToken.None);
    }

    /// <summary>"Prüfen": whose key it is and whether the project is there; then what waits goes at the next pass. The text key of what went wrong, null for nothing.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    public async Task<string?> CheckAsync(CancellationToken ct = default)
    {
        var companyId = Demand();
        if (await _store.BindingAsync(ct) is not { } binding)
        {
            return "tasks.Problem.NotConnected";
        }

        string? problem = null;
        try
        {
            await _sync.PrepareAsync(check: true, ct);
            await _sync.WakeAsync(ct);
            await _sync.PlanAsync(null, retry: true, ct);

            // else its sentence would come back once the key is refused, in place of the true reason
            _signIns.ForgetEnded(companyId);
        }
        catch (TaskBoardException ex)
        {
            await _sync.StopAsync(binding, ex, ct);

            // a sentence without the words of MatDo: they are not kept
            problem = ex.Problem is TaskBoardProblem.Refused or TaskBoardProblem.NotThere ? "tasks.Problem.CheckRefused" : ex.TextKey;
        }

        if (await _store.BindingAsync(ct) is { } now && now.KeyRevision == binding.KeyRevision)
        {
            await _checks.SaveAsync(ConnectionId, problem is null ? nameof(ConnectionState.Connected) : nameof(ConnectionState.Problem), problem, ct);
        }

        return problem;
    }

    /// <summary>
    /// "Trennen": address and key are gone, nothing goes out any more. The tasks stay in MatDo, and MatBiz remembers which ones they are: the same account connected again
    /// gets none twice. MatDo has no call to end a key; the person removes MatBiz there under "Verbundene Apps".
    /// </summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        _signIns.Forget(Demand());
        if (await _store.BindingAsync(ct) is null)
        {
            return;
        }

        await _store.WriteAsync(TaskSettings.OfKey.ToDictionary(k => k, _ => (string?)null, StringComparer.Ordinal), onlyFor: null, ct);
        await NoteAsync(ct, TaskSettings.Address, TaskSettings.Key);
        await _checks.ClearAsync(ConnectionId, ct);
    }

    /// <summary>The projects of MatDo the tasks can go to, for a page that is drawn: asks MatDo, but not for long. Only for the one who connected.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>, <c>not_connected</c>, or what MatDo said.</exception>
    public async Task<IReadOnlyList<TaskBoardProjectDto>> ProjectsAsync(CancellationToken ct = default)
    {
        await DemandMineAsync(ct);
        return await ListAsync(isDrawing: true, ct);
    }

    private async Task<IReadOnlyList<TaskBoardProjectDto>> ListAsync(bool isDrawing, CancellationToken ct)
    {
        if (_listed is { } known && (await _store.BindingAsync(ct))?.KeyRevision == known.KeyRevision)
        {
            return known.Projects;
        }

        var (revision, projects) = await WithAsync(async (binding, stop) => (binding.KeyRevision, await _board.ProjectsAsync(binding.Target, isDrawing, stop)), ct);
        _listed = (revision, projects);
        return projects;
    }

    /// <summary>Takes a project of MatDo; the open tasks move there. Only for the one who connected: whoever is in its team reads what they see.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>, <c>not_connected</c>, <c>not_found</c> at the field <see cref="TaskSettings.ProjectId"/>, or what MatDo said.</exception>
    public async Task SetProjectAsync(string? projectId, CancellationToken ct = default)
    {
        await DemandMineAsync(ct);
        await KnowAccountAsync(ct);
        var chosen = (await ListAsync(isDrawing: false, ct)).FirstOrDefault(p => p.Id == projectId)
            ?? throw new BizException("not_found", "tasks.Error.Project") { Field = TaskSettings.ProjectId };
        await KeepProjectAsync(chosen, ct);
    }

    /// <summary>Makes a project of this name in MatDo and takes it. Only for the one who connected.</summary>
    /// <exception cref="BizException">
    /// <c>no_company</c>, <c>forbidden</c>; at the field <see cref="TaskSettings.Project"/>: <c>required</c>, <c>too_long</c>, <c>taken</c>; or what MatDo said.
    /// </exception>
    public async Task CreateProjectAsync(string? name, CancellationToken ct = default)
    {
        await DemandMineAsync(ct);
        var wanted = TaskWords.Clean(name, TaskSettings.NameLength + 1) ?? throw new BizException("required", "tasks.Error.ProjectName") { Field = TaskSettings.Project };
        if (SettingRules.Validate(TaskSettings.All, new Dictionary<string, string?>(StringComparer.Ordinal) { [TaskSettings.Project] = wanted }, companyLevel: true).FirstOrDefault() is { Value: { } error })
        {
            throw new BizException("too_long", error.TextKey, [.. error.Args]) { Field = TaskSettings.Project };
        }

        await KnowAccountAsync(ct);
        var id = await WithAsync((binding, stop) => _board.EnsureProjectAsync(binding.Target, wanted, stop), ct)
            ?? throw new BizException("taken", "tasks.Error.ProjectTaken", wanted) { Field = TaskSettings.Project };
        await KeepProjectAsync(new TaskBoardProjectDto(id, wanted, null), ct);
    }

    /// <summary>Switches the tasks on or off. Off: what lies in MatDo stays as it is. On: what happened meanwhile is caught up on.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    public async Task SetPushAsync(bool push, CancellationToken ct = default)
    {
        Demand();
        await _store.WriteAsync(new Dictionary<string, string?>(StringComparer.Ordinal) { [TaskSettings.Push] = push ? "true" : "false" }, onlyFor: null, ct);
        await NoteAsync(ct, TaskSettings.Push);
        await PushOpenAsync(ct);
    }

    /// <summary>Looks through all points and notes what has to go to MatDo; the worker sends it.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    public Task<int> PushOpenAsync(CancellationToken ct = default)
    {
        Demand();
        return _sync.PlanAsync(null, retry: false, ct);
    }

    /// <summary>Sends what is due for the company (the worker does it every minute); how many points it tried.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    public Task<int> RunDueAsync(CancellationToken ct = default)
    {
        Demand();
        return _sync.RunDueAsync(TaskSync.BatchSize, ct);
    }

    /// <summary>The account comes before the choice: another one than before starts from nothing, and would take the choice along.</summary>
    private async Task KnowAccountAsync(CancellationToken ct)
    {
        if (await _store.BindingAsync(ct) is { } binding && (binding.OwnerNow is null || binding.OwnerNow != binding.Owner))
        {
            await WithAsync(
                async (_, stop) =>
                {
                    await _sync.KnowAccountAsync(stop);
                    return true;
                }, ct);
        }
    }

    private async Task KeepProjectAsync(TaskBoardProjectDto project, CancellationToken ct)
    {
        await _store.WriteAsync(
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                [TaskSettings.ProjectId] = project.Id,
                [TaskSettings.Project] = project.Name,
                [TaskSettings.Team] = project.Team,
                [TaskSettings.ProjectProblem] = null,
            },
            await _store.BindingAsync(ct), ct);
        await NoteAsync(ct, TaskSettings.Project);
        await PushOpenAsync(ct);
    }

    private async Task<T> WithAsync<T>(Func<TaskBinding, CancellationToken, Task<T>> ask, CancellationToken ct)
    {
        var binding = await _store.BindingAsync(ct) ?? throw new BizException("not_connected", "tasks.Problem.NotConnected");
        try
        {
            var answer = await ask(binding, ct);
            if ((await _checks.LastAsync(ConnectionId, ct))?.MessageKey is not null)
            {
                // MatDo has just answered: what the last check found is over
                await _checks.SaveAsync(ConnectionId, nameof(ConnectionState.Connected), ct: ct);
            }

            return answer;
        }
        catch (TaskBoardException ex)
        {
            await _sync.StopAsync(binding, ex, ct);
            throw;
        }
    }

    /// <summary>The name in MatDo. A new sign-in with the same name ends the key of the earlier one there, so every company has a name of its own.</summary>
    private async Task<string> DeviceAsync(long companyId, CancellationToken ct)
    {
        var company = await _db.Set<Companies.Company>().AsNoTracking().Where(c => c.Id == companyId).Select(c => new { c.AppId, c.Name }).FirstAsync(ct);
        const string App = "MatBiz";
        var mark = company.AppId.ToString("N")[^4..];
        var room = DeviceLength - App.Length - mark.Length - 6;
        return string.Join(" · ", new[] { App, TaskWords.Clean(company.Name, room), mark }.OfType<string>());
    }

    private Task NoteAsync(CancellationToken ct, params string[] names) => _audit.WriteAsync(
        SettingsService.ChangedAction, summary: $"{KernelManifest.ModuleId} ({SettingsService.LevelName(SettingScope.Company)}): {string.Join(", ", names)}", ct: ct);

    private async Task<string> NameAsync(long? personId, CancellationToken ct) =>
        (personId is { } id ? (await _accounts.FindAsync([id], ct)).FirstOrDefault()?.Name : null) is { Length: > 0 } name ? name : Text.T("tasks.Somebody");

    private async Task DemandNobodyConnectsAsync(long companyId, CancellationToken ct)
    {
        if (_signIns.Of(companyId) is { End: null } waiting && waiting.Actor.PersonId != _host.Actor.PersonId)
        {
            throw new BizException(SomebodyConnectsCode, "tasks.SomebodyConnects", await NameAsync(waiting.Actor.PersonId, ct));
        }
    }

    /// <summary>The projects are those of the account of one person, and what goes there is what this person sees: nobody else lists or chooses them.</summary>
    private async Task DemandMineAsync(CancellationToken ct)
    {
        Demand();
        var binding = await _store.BindingAsync(ct) ?? throw new BizException("not_connected", "tasks.Problem.NotConnected");
        if (binding.Person != _host.Actor.PersonId)
        {
            throw new BizException(BizActor.ForbiddenCode, "tasks.Error.NotYours", await NameAsync(binding.Person, ct));
        }
    }

    private long Demand()
    {
        var companyId = _host.Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");
        _host.Actor.Demand(KernelRights.ConnectionsManage);
        return companyId;
    }
}
