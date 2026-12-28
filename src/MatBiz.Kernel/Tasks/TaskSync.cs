using MatBiz.Contracts;
using MatBiz.Contracts.Connections;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Tasks;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatBiz.Kernel.Tasks;

/// <summary>
/// Brings the tasks in MatDo to the state of "Zu erledigen" (C-08). Two steps: <see cref="PlanAsync"/> compares points and rows and notes what is missing (no call goes out),
/// <see cref="RunDueAsync"/> sends it. What has to happen is always worked out from the point as it is now (<see cref="TaskLink.Next"/>), so an event that comes twice, late
/// or not at all changes nothing about the result.
/// <para>
/// What goes out: only points the person who connected sees in "Zu erledigen" themself and that are not given to somebody else; of them the title, the day, the priority and
/// the link. A point about a person of the company goes without its title (<see cref="RecordTypeDefinition.IsPersonal"/>).
/// </para>
/// </summary>
internal sealed class TaskSync(
    IBizHost host, KernelDbContext db, TaskStore store, ITaskBoard board, TaskTurns turns, TodoService todos, IModules modules, IAccounts accounts, IPeopleReader people,
    IRightsResolver rights, IKernelSettings settings, ConnectionChecks checks, ILogger<TaskSync> logger)
{
    /// <summary>The most points a pass sends per company: MatDo takes 600 calls a minute.</summary>
    public const int BatchSize = 100;

    /// <summary>How often all points are looked through: for what no event tells (a severity, a right, the public address).</summary>
    public static readonly TimeSpan PlanEvery = TimeSpan.FromHours(1);

    /// <summary>How long a pass sends for one company: a MatDo that is slow but answers holds up nobody else for long, the rest goes with the next pass.</summary>
    internal static readonly TimeSpan Budget = TimeSpan.FromMinutes(2);

    /// <summary>How far the clocks of MatBiz and MatDo may differ when a tick is looked up.</summary>
    internal static readonly TimeSpan ClockDrift = TimeSpan.FromMinutes(5);

    /// <summary>How long a row belongs to the one who sends it: longer than its calls can take.</summary>
    internal static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan[] Pauses = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30)];

    private DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------------------------------------------------- setting up

    /// <summary>The rights of the person who connected; null when they do not work here any more: then nobody can say what may go out.</summary>
    public Task<TaskSeer?> SeerAsync(TaskBinding binding, CancellationToken ct) => SeerAsync(binding.Person, ct);

    /// <summary>The rights a person has in the company at this moment; null when they do not work here.</summary>
    public async Task<TaskSeer?> SeerAsync(long personId, CancellationToken ct)
    {
        if ((await accounts.FindAsync([personId], ct)).FirstOrDefault() is not { IsActive: true } person
            || (!person.IsAdmin && (await people.FindAsync([personId], ct)).Count == 0))
        {
            return null;
        }

        return new TaskSeer(person.Id, await rights.ResolveAsync(person.Id, host.Actor.CompanyId, person.IsAdmin, ct), person.IsAdmin);
    }

    /// <summary>
    /// Asks whose key it is (<see cref="OwnAsync"/>) and makes the project, both once. With <paramref name="check"/> it asks anew, also for the project.
    /// </summary>
    /// <exception cref="TaskBoardException">MatDo does not answer or says no.</exception>
    public Task<TaskBinding?> PrepareAsync(bool check, CancellationToken ct) =>
        turns.InTurnAsync(host.Actor.CompanyId ?? 0, async () =>
        {
            if (await OwnAsync(check, ct) is not { } binding)
            {
                return await store.BindingAsync(ct);
            }

            if (check && binding.ProjectId is { } project && !await board.HasProjectAsync(binding.Target, project, ct))
            {
                await LoseProjectAsync(binding, ct);
            }

            if (await SameAsync(binding, ct) is { ProjectId: null, ProjectProblem: null } without)
            {
                var id = await board.EnsureProjectAsync(without.Target, without.Project, ct);
                await store.WriteAsync(Values((TaskSettings.ProjectId, id), (TaskSettings.Team, null), (TaskSettings.ProjectProblem, id is null ? TaskSettings.ProjectTaken : null)), without, ct, sameProject: true);
                turns.PlanSoon(host.Actor.CompanyId ?? 0);
            }

            return await store.BindingAsync(ct);
        }, ct);

    /// <summary>Asks whose key it is when nobody knows yet, and nothing else: whoever chooses a project then chooses it for this account, and it stays.</summary>
    /// <exception cref="TaskBoardException">MatDo does not answer or says no.</exception>
    public Task KnowAccountAsync(CancellationToken ct) => turns.InTurnAsync(host.Actor.CompanyId ?? 0, () => OwnAsync(asks: false, ct), ct);

    /// <summary>
    /// The connection with its account; asks MatDo for it when it is not known, with <paramref name="asks"/> always. Another account than before starts from nothing: its MatDo
    /// has none of the tasks. The same one again (after "Trennen") goes on with the ones it has. Null when the connection ended or changed meanwhile.
    /// </summary>
    private async Task<TaskBinding?> OwnAsync(bool asks, CancellationToken ct)
    {
        if (await store.BindingAsync(ct) is not { } binding)
        {
            return null;
        }

        if (asks || binding.AccountId is null)
        {
            var account = await board.MeAsync(binding.Target, ct);
            await store.WriteAsync(Values((TaskSettings.AccountId, account.Id), (TaskSettings.AccountName, account.Name), (TaskSettings.Refused, null), (TaskSettings.PausedUntil, null)), binding, ct);
            if (await SameAsync(binding, ct) is not { } known)
            {
                return null;
            }

            binding = known;

            // what happened while nothing could go out told nobody: the points are looked through again
            turns.PlanSoon(host.Actor.CompanyId ?? 0);
        }

        if (binding.OwnerNow == binding.Owner)
        {
            return binding;
        }

        await db.Set<TaskLink>().IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).ExecuteDeleteAsync(ct);
        await store.WriteAsync(Values((TaskSettings.Owner, binding.OwnerNow), (TaskSettings.Project, null), (TaskSettings.ProjectId, null), (TaskSettings.Team, null), (TaskSettings.ProjectProblem, null)), binding, ct);
        return await SameAsync(binding, ct);
    }

    /// <summary>What waits or was refused is tried at the next pass, and what went wrong with it before is over. A row on its way keeps its lease, so nobody sends it twice.</summary>
    public async Task WakeAsync(CancellationToken ct)
    {
        var now = Now;
        await db.Set<TaskLink>().Where(l => (l.Status == TaskLinkStatus.Pending || l.Status == TaskLinkStatus.Failed) && (l.LeaseUntil == null || l.LeaseUntil <= now)).ExecuteUpdateAsync(
            set => set.SetProperty(l => l.Status, TaskLinkStatus.Pending).SetProperty(l => l.Attempts, 0).SetProperty(l => l.NextAttempt, now)
                .SetProperty(l => l.Error, (string?)null).SetProperty(l => l.ErrorDetail, (string?)null)
                .SetProperty(l => l.UpdateDate, now).SetProperty(l => l.Revision, l => l.Revision + 1),
            ct);
        turns.PlanSoon(host.Actor.CompanyId ?? 0);
    }

    // ------------------------------------------------------------------------------------------------------------- what is missing

    /// <summary>
    /// Compares points and rows and notes what has to go out; asks nobody outside. <paramref name="ids"/> null: all points. With <paramref name="retry"/> a refused one gets
    /// another try (its point changed).
    /// </summary>
    /// <returns>How many rows wait because of it.</returns>
    public async Task<int> PlanAsync(IReadOnlyCollection<Guid>? ids, bool retry, CancellationToken ct)
    {
        for (var round = 1; ; round++)
        {
            try
            {
                return await PlanOnceAsync(ids, retry, ct);
            }
            catch (Exception ex) when (round < 5 && ex is BizConflictException or DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } })
            {
                // somebody else noted something at the same moment: once more on what is there now
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task<int> PlanOnceAsync(IReadOnlyCollection<Guid>? ids, bool retry, CancellationToken ct)
    {
        if (await store.BindingAsync(ct) is not { Push: true, IsReady: true, IsRefused: false } binding || await SeerAsync(binding, ct) is not { } seer)
        {
            return 0;
        }

        var now = Now;
        var open = Outgoing(seer);
        var wanted = await (ids is null ? open : open.Where(t => ids.Contains(t.AppId))).AsNoTracking().ToDictionaryAsync(t => t.AppId, ct);
        var known = wanted.Keys.ToList();
        var links = await db.Set<TaskLink>().Where(l => ids == null ? l.Status != TaskLinkStatus.Completed || known.Contains(l.TodoId) : ids.Contains(l.TodoId)).ToDictionaryAsync(l => l.TodoId, ct);
        var others = links.Keys.Where(id => !wanted.ContainsKey(id)).ToList();
        var fates = others.Count == 0 ? [] : await FatesAsync(others, ct);
        var words = await WordsAsync(ct);
        var waiting = 0;
        foreach (var link in links.Values)
        {
            if (link.LeaseUntil > now)
            {
                // on its way: whoever sends it compares again afterwards
                continue;
            }

            var todo = wanted.GetValueOrDefault(link.TodoId);
            var fate = todo is null ? fates.GetValueOrDefault(link.TodoId, TodoFate.Closed) : TodoFate.Open;
            waiting += Note(link, fate, todo is null ? null : words.Of(todo, binding.ProjectId!), retry, now) ? 1 : 0;
        }

        foreach (var todo in wanted.Values.Where(t => !links.ContainsKey(t.AppId)).OrderBy(t => t.Id))
        {
            db.Add(new TaskLink { TodoId = todo.AppId, ClientId = todo.AppId, Status = TaskLinkStatus.Pending, PendingAction = TaskAction.Create, NextAttempt = now });
            waiting++;
        }

        await db.SaveChangesAsync(ct);
        return waiting;
    }

    /// <summary>Notes on the row what is missing; whether anything is.</summary>
    private static bool Note(TaskLink link, TodoFate fate, TaskPush? wish, bool retry, DateTime now)
    {
        if (link.Status == TaskLinkStatus.Gone && fate is TodoFate.Closed or TodoFate.Deleted)
        {
            // the occasion is over: a later one gets a task of its own
            link.Forget();
            link.Status = TaskLinkStatus.Completed;
            return false;
        }

        var action = link.Next(fate, wish);
        if (action == TaskAction.None)
        {
            if (link.Status != TaskLinkStatus.Gone)
            {
                link.Status = fate == TodoFate.Open ? TaskLinkStatus.Pushed : TaskLinkStatus.Completed;
                (link.PendingAction, link.NextAttempt, link.Attempts, link.Error, link.ErrorDetail) = (TaskAction.None, null, 0, null, null);
            }

            return false;
        }

        if (link.Status == TaskLinkStatus.Failed && !retry)
        {
            return false;
        }

        if (link.Status != TaskLinkStatus.Pending)
        {
            (link.Status, link.NextAttempt, link.Attempts, link.Error, link.ErrorDetail) = (TaskLinkStatus.Pending, now, 0, null, null);
        }

        link.PendingAction = action;
        return true;
    }

    /// <summary>The open points that may go out: what the person who connected sees themself, without what somebody else was given.</summary>
    private IQueryable<Todo> Outgoing(TaskSeer seer) =>
        todos.SeenBy(seer.PersonId, seer.Rights, seer.IsAdmin).Where(t => t.State == TodoState.Open && (t.AssigneeAccountId == null || t.AssigneeAccountId == seer.PersonId));

    /// <summary>What became of points that are not among the outgoing ones.</summary>
    private async Task<Dictionary<Guid, TodoFate>> FatesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        (await db.Set<Todo>().IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AsNoTracking().Where(t => ids.Contains(t.AppId)).Select(t => new { t.AppId, t.State, t.UpdateState }).ToListAsync(ct))
        .ToDictionary(t => t.AppId, t => t.UpdateState == UpdateState.Deleted ? TodoFate.Deleted : t.State == TodoState.Done ? TodoFate.Closed : TodoFate.Hidden);

    private async Task<TaskPhrases> WordsAsync(CancellationToken ct)
    {
        var companyId = host.Actor.CompanyId;
        var language = BizLanguages.Normalize(await db.Set<Company>().AsNoTracking().Where(c => c.Id == companyId).Select(c => c.Language).FirstOrDefaultAsync(ct) ?? BizLanguages.Default);
        return new TaskPhrases(language, KernelSettings.PublicUrlOf(settings), modules.AllContributions<RecordTypeDefinition>());
    }

    // ------------------------------------------------------------------------------------------------------------- sending

    /// <summary>
    /// Sends what is due, at most <paramref name="max"/> points; how many it tried. The first call MatDo does not answer ends the pass; the points wait with growing pauses, a
    /// refused key and too many calls stop all of them. After <see cref="Budget"/> it takes no further point. A check that failed is made again first: MatDo may be back. That
    /// happens also while sending is switched off; then nothing else does.
    /// </summary>
    public async Task<int> RunDueAsync(int max, CancellationToken ct)
    {
        var start = host.Clock.GetTimestamp();
        if (await store.BindingAsync(ct) is not { IsRefused: false, PausedUntil: null } binding || await SeerAsync(binding, ct) is null)
        {
            return 0;
        }

        try
        {
            var failed = (await checks.LastAsync(TaskBoardService.ConnectionId, ct))?.MessageKey is not null;
            if (failed || !binding.IsReady)
            {
                var now = await PrepareAsync(check: failed, ct);
                if (failed && now?.KeyRevision == binding.KeyRevision)
                {
                    await checks.SaveAsync(TaskBoardService.ConnectionId, nameof(ConnectionState.Connected), ct: ct);
                    db.ChangeTracker.Clear();
                }

                if (now is not { IsReady: true })
                {
                    return 0;
                }
            }
        }
        catch (TaskBoardException ex)
        {
            await StopAsync(binding, ex, ct);
            return 0;
        }

        if (!binding.Push)
        {
            return 0;
        }

        if (turns.IsPlanDue(host.Actor.CompanyId ?? 0, host.Clock.GetUtcNow(), PlanEvery))
        {
            await PlanAsync(null, retry: false, ct);
        }

        var due = Now;
        var ids = await db.Set<TaskLink>().AsNoTracking()
            .Where(l => l.Status == TaskLinkStatus.Pending && l.NextAttempt <= due && (l.LeaseUntil == null || l.LeaseUntil <= due))
            .OrderBy(l => l.NextAttempt).ThenBy(l => l.Id).Select(l => l.Id).Take(max).ToListAsync(ct);
        var tried = 0;
        foreach (var id in ids)
        {
            // before a row is taken, never in the middle of one
            if (host.Clock.GetElapsedTime(start) >= Budget)
            {
                break;
            }

            if (await ClaimAsync(id, ct) is not { } link)
            {
                continue;
            }

            tried++;
            var goesOn = await DeliverAsync(link, ct);
            var todo = link.TodoId;
            db.ChangeTracker.Clear();

            // the point may have changed while its task was on the way
            await PlanAsync([todo], retry: false, ct);
            if (!goesOn)
            {
                break;
            }
        }

        return tried;
    }

    /// <summary>The connection when something may go out now.</summary>
    private async Task<TaskBinding?> UsableAsync(CancellationToken ct) =>
        await store.BindingAsync(ct) is { Push: true, IsRefused: false, PausedUntil: null } binding ? binding : null;

    /// <summary>Takes a row for this worker alone and counts the attempt; null when another one was faster.</summary>
    private async Task<TaskLink?> ClaimAsync(long id, CancellationToken ct)
    {
        var now = Now;
        var until = now + Lease;
        var taken = await db.Set<TaskLink>()
            .Where(l => l.Id == id && l.Status == TaskLinkStatus.Pending && l.NextAttempt <= now && (l.LeaseUntil == null || l.LeaseUntil <= now))
            .ExecuteUpdateAsync(
                set => set.SetProperty(l => l.LeaseUntil, until).SetProperty(l => l.Attempts, l => l.Attempts + 1).SetProperty(l => l.UpdateDate, now)
                    .SetProperty(l => l.Revision, l => l.Revision + 1),
                ct);
        return taken == 1 ? await db.Set<TaskLink>().FirstAsync(l => l.Id == id, ct) : null;
    }

    /// <summary>Sends one row; whether the pass goes on.</summary>
    private async Task<bool> DeliverAsync(TaskLink link, CancellationToken ct)
    {
        // read anew for every row: the connection may have ended, changed or been switched off since the last one
        if (await UsableAsync(ct) is not { IsReady: true } binding || await SeerAsync(binding, ct) is not { } seer)
        {
            link.Attempts--;
            await ReleaseAsync(link, ct);
            return false;
        }

        var todo = await Outgoing(seer).AsNoTracking().FirstOrDefaultAsync(t => t.AppId == link.TodoId, ct);
        var fate = todo is null ? (await FatesAsync([link.TodoId], ct)).GetValueOrDefault(link.TodoId, TodoFate.Closed) : TodoFate.Open;
        var wish = todo is null ? null : (await WordsAsync(ct)).Of(todo, binding.ProjectId!);
        try
        {
            await (link.Next(fate, wish) switch
            {
                TaskAction.Create => CreateAsync(link, binding.Target, wish!, ct),
                TaskAction.Update => UpdateAsync(link, binding.Target, wish!, ct),
                TaskAction.Reopen => ReopenAsync(link, binding.Target, wish!, ct),
                TaskAction.Complete => EndAsync(link, binding.Target, delete: false, ct),
                TaskAction.Delete => EndAsync(link, binding.Target, delete: true, ct),
                _ => Task.CompletedTask,
            });
        }
        catch (TaskBoardException ex)
        {
            return await TroubleAsync(link, binding, ex, ct);
        }

        // the state goes with the lease: in between another worker would take the row again
        (link.Attempts, link.Error, link.ErrorDetail) = (0, null, null);
        Note(link, fate, wish, retry: false, Now);
        await ReleaseAsync(link, ct);
        return true;
    }

    private async Task CreateAsync(TaskLink link, TaskTarget target, TaskPush wish, CancellationToken ct)
    {
        // noted before the call: after a crash or a lost answer the same id is asked for again, and MatDo answers the same task
        var first = !link.MayExist;
        var (earlier, project) = (link.SentLink, link.SentProjectId);
        link.Send(wish);
        link.MayExist = true;
        if (!first)
        {
            // until MatDo answers, the task lies where the lost call put it: a "not there" is asked about for that project
            link.SentProjectId = project;
        }

        await db.SaveChangesAsync(ct);
        TaskAnswer answer;
        try
        {
            answer = await board.CreateTaskAsync(target, link.ClientId, wish, ct);
        }
        catch (TaskBoardException ex) when (first && ex.Problem == TaskBoardProblem.NotThere)
        {
            // this id had a task long ago, for another occasion. After a lost answer it is this one's: then its project decides (TroubleAsync)
            link.Forget();
            (link.Status, link.NextAttempt) = (TaskLinkStatus.Pending, Now);
            return;
        }
        catch (TaskBoardException ex) when (first && !ex.MayHaveArrived)
        {
            link.MayExist = false;
            throw;
        }

        (link.RemoteTaskId, link.IsDoneThere) = (answer.Id, false);
        if (answer.IsNew)
        {
            link.Send(wish);
            return;
        }

        // an earlier call made it: what it says may be old, so nothing counts as sent before it was shown
        (link.IsDoneThere, link.SentTitle, link.SentLink) = (answer.IsCompleted, null, earlier);
        await db.SaveChangesAsync(ct);
        await ShowAsync(target, answer.Id, WithNotes(TaskChange.All(wish), answer, earlier), ct);
        link.Send(wish);
        link.IsDoneThere = false;
    }

    private async Task UpdateAsync(TaskLink link, TaskTarget target, TaskPush wish, CancellationToken ct)
    {
        var change = await WithNotesAsync(target, link, wish, ct);
        if (change.Any)
        {
            await board.UpdateTaskAsync(target, link.RemoteTaskId!, change, ct);
        }

        link.Send(wish);
    }

    /// <summary>What changes about a task that is there. A new link goes into the text as it is now: people write into it.</summary>
    private async Task<TaskChange> WithNotesAsync(TaskTarget target, TaskLink link, TaskPush wish, CancellationToken ct) =>
        link.Changes(wish) is { Link: true } change ? WithNotes(change, await board.ReadTaskAsync(target, link.RemoteTaskId!, ct), link.SentLink) : link.Changes(wish);

    private static TaskChange WithNotes(TaskChange change, TaskAnswer there, string? earlier)
    {
        var text = TaskNotes.With(there.Description, earlier, change.Task.Link);
        return text == there.Description ? change with { Link = false } : change with { Description = text };
    }

    private async Task ReopenAsync(TaskLink link, TaskTarget target, TaskPush wish, CancellationToken ct)
    {
        try
        {
            await ShowAsync(target, link.RemoteTaskId!, await WithNotesAsync(target, link, wish, ct) with { Title = true }, ct);
        }
        catch (TaskBoardException ex) when (ex.Problem == TaskBoardProblem.NotThere)
        {
            // the old task was cleared away over there; this is a new occasion
            link.Forget();
            (link.Status, link.NextAttempt) = (TaskLinkStatus.Pending, Now);
            return;
        }

        link.Send(wish);
        (link.IsDoneThere, link.CompleteTriedAt) = (false, null);
    }

    /// <summary>Changes a task and opens it when it is ticked off. Only then: on an open repeating task "reopen" takes back a tick.</summary>
    private async Task ShowAsync(TaskTarget target, string id, TaskChange change, CancellationToken ct)
    {
        if ((await board.UpdateTaskAsync(target, id, change, ct)).IsCompleted)
        {
            await board.ReopenTaskAsync(target, id, ct);
        }
    }

    /// <summary>Ticks the task off or deletes it.</summary>
    private async Task EndAsync(TaskLink link, TaskTarget target, bool delete, CancellationToken ct)
    {
        try
        {
            if (link.RemoteTaskId is null)
            {
                // the answer to its creation was lost: the same id tells which task it is
                link.RemoteTaskId = (await board.CreateTaskAsync(target, link.ClientId, link.Sent!, ct)).Id;
                await db.SaveChangesAsync(ct);
            }

            await (delete ? board.DeleteTaskAsync(target, link.RemoteTaskId, ct) : TickAsync(link, target, ct));
        }
        catch (TaskBoardException ex) when (ex.Problem == TaskBoardProblem.NotThere || (link.RemoteTaskId is null && IsProject(ex)))
        {
            delete = true;
        }

        if (delete)
        {
            link.Forget();
        }
        else
        {
            (link.IsDoneThere, link.CompleteTriedAt) = (true, null);
        }
    }

    /// <summary>Ticks the task off, once: MatDo moves a repeating one to its next date with every tick, so one whose answer was lost is looked up there first.</summary>
    private async Task TickAsync(TaskLink link, TaskTarget target, CancellationToken ct)
    {
        if (link.CompleteTriedAt is { } tried)
        {
            var there = await board.ReadTaskAsync(target, link.RemoteTaskId!, ct);
            if (there.IsCompleted || there.LastTick?.UtcDateTime >= tried - ClockDrift)
            {
                return;
            }
        }

        // noted before the call: the process may end while it is on the way
        link.CompleteTriedAt = Now;
        await db.SaveChangesAsync(ct);
        try
        {
            await board.CompleteTaskAsync(target, link.RemoteTaskId!, ct);
        }
        catch (TaskBoardException ex) when (!ex.MayHaveArrived)
        {
            link.CompleteTriedAt = null;
            throw;
        }
    }

    /// <summary>MatDo did not do it: whose fault it is decides who waits. Whether the pass goes on.</summary>
    private async Task<bool> TroubleAsync(TaskLink link, TaskBinding binding, TaskBoardException ex, CancellationToken ct)
    {
        if (ex.Problem == TaskBoardProblem.NotThere)
        {
            try
            {
                var isThere = await board.HasProjectAsync(binding.Target, link.SentProjectId!, ct);
                if (isThere || link.SentProjectId != binding.ProjectId)
                {
                    // a person deleted the task: it does not come back. One that went with an earlier project does, in the one chosen since
                    link.Forget();
                    (link.Status, link.Attempts, link.NextAttempt, link.Error, link.ErrorDetail) = (isThere ? TaskLinkStatus.Gone : TaskLinkStatus.Pending, 0, Now, null, null);
                    await ReleaseAsync(link, ct);
                    return true;
                }

                Again(link);
                await LoseProjectAsync(binding, ct);
                return false;
            }
            catch (TaskBoardException other)
            {
                ex = other;
            }
        }

        if (IsProject(ex))
        {
            Again(link);
            await LoseProjectAsync(binding, ct);
            return false;
        }

        if (ex.Problem is TaskBoardProblem.Unauthorized or TaskBoardProblem.TooMany)
        {
            // it is not about this point: no attempt of its own
            link.Attempts--;
            await ReleaseAsync(link, ct);
            await StopAsync(binding, ex, ct);
            return false;
        }

        (link.Error, link.ErrorDetail) = (ex.TextKey, ex.Words);
        if (ex.Problem == TaskBoardProblem.Refused)
        {
            link.Status = TaskLinkStatus.Failed;
            await ReleaseAsync(link, ct);
            return true;
        }

        link.NextAttempt = Now + Pauses[Math.Clamp(link.Attempts, 1, Pauses.Length) - 1];
        await ReleaseAsync(link, ct);
        return false;
    }

    /// <summary>A refused key and too many calls stop the whole connection; everything else passes by itself.</summary>
    public async Task StopAsync(TaskBinding binding, TaskBoardException ex, CancellationToken ct)
    {
        if (ex.Problem == TaskBoardProblem.Unauthorized)
        {
            logger.LogWarning("MatDo does not take the key of the company {Company} any more; its tasks wait until somebody connects anew.", host.Actor.CompanyId);
            await store.RefuseAsync(binding, ct);
        }
        else if (ex.Problem == TaskBoardProblem.TooMany)
        {
            await store.PauseAsync(binding, ex.RetryAfter, ct);
        }
    }

    /// <summary>
    /// The project is gone: somebody chooses another one. Its tasks may live on, a person may have moved them before; so every row keeps which one is its own, and what became of
    /// it shows when it is moved to the new project (there: it moves; not there: <see cref="TroubleAsync"/>, a new one). What a person had deleted alone before stays deleted.
    /// </summary>
    private async Task LoseProjectAsync(TaskBinding binding, CancellationToken ct)
    {
        await store.WriteAsync(Values((TaskSettings.ProjectId, null), (TaskSettings.Team, null), (TaskSettings.ProjectProblem, TaskSettings.ProjectGone)), binding, ct, sameProject: true);
        var (lost, now) = (binding.ProjectId, Now);
        var links = await db.Set<TaskLink>()
            .Where(l => l.SentProjectId == lost && !l.IsDoneThere && l.Status != TaskLinkStatus.Gone && (l.LeaseUntil == null || l.LeaseUntil <= now)).ToListAsync(ct);
        foreach (var link in links)
        {
            Again(link);
        }

        await db.SaveChangesAsync(ct);
        turns.PlanSoon(host.Actor.CompanyId ?? 0);
    }

    /// <summary>The row waits for the next pass as if nothing had been tried; which task it has stays.</summary>
    private void Again(TaskLink link) =>
        (link.Status, link.Attempts, link.NextAttempt, link.LeaseUntil, link.Error, link.ErrorDetail) = (TaskLinkStatus.Pending, 0, Now, null, null, null);

    private static bool IsProject(TaskBoardException ex) => ex is { Problem: TaskBoardProblem.Refused, Wrong: "projectId" };

    private async Task ReleaseAsync(TaskLink link, CancellationToken ct)
    {
        link.LeaseUntil = null;
        await db.SaveChangesAsync(ct);
    }

    private async Task<TaskBinding?> SameAsync(TaskBinding binding, CancellationToken ct) =>
        await store.BindingAsync(ct) is { } now && now.KeyRevision == binding.KeyRevision ? now : null;

    private static Dictionary<string, string?> Values(params (string Key, string? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
}

/// <summary>The person whose view of "Zu erledigen" decides what goes out.</summary>
internal sealed record TaskSeer(long PersonId, IReadOnlySet<string> Rights, bool IsAdmin);

/// <summary>A point in the words that go to MatDo.</summary>
internal sealed class TaskPhrases(string language, string? publicUrl, IReadOnlyList<RecordTypeDefinition> kinds)
{
    public TaskPush Of(Todo todo, string projectId)
    {
        var path = todo.Key is null ? "/Todos/Edit?id=" + todo.AppId.ToString("D") : todo.ActionHref ?? TodoServices.MenuEntry.Href;
        var link = publicUrl is null ? null : publicUrl + path;
        return new TaskPush(TitleOf(todo), link is { Length: <= TaskLink.LinkLength } ? link : publicUrl, todo.DueDate, todo.Severity switch { TodoSeverity.Urgent => 1, TodoSeverity.Warn => 2, _ => 4 }, projectId);
    }

    /// <summary>The title. About a person of the company only the kind goes out, whoever wrote the title: who works there and who is ill nobody learns outside of MatBiz.</summary>
    private string TitleOf(Todo todo)
    {
        var kind = todo.RecordType is null ? null : kinds.FirstOrDefault(k => k.Type == todo.RecordType);
        var title = todo.RecordType is not null && kind is not { IsPersonal: false }
            ? kind is null ? Text.In(language, "tasks.Neutral.Unknown") : Text.In(language, "tasks.Neutral", Text.In(language, kind.LabelKey))
            : TaskWords.Clean(TodoService.TitleOf(todo, language), TaskLink.TitleLength);
        return title ?? "MatBiz";
    }
}
