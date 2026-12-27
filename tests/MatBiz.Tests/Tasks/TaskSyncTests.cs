using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Tasks;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Tasks;
using MatBiz.Staff;
using MatBiz.Tests.Notifications;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Tasks;

/// <summary>The points of "Zu erledigen" as tasks in MatDo (C-08): each once whatever happens on the way, only what may be seen there, and nothing a person did in MatDo undone.</summary>
[Collection(TaskCollection.Name)]
public sealed class TaskSyncTests(BizFactory app)
{
    [DatabaseFact]
    public async Task A_todo_becomes_a_task_once_with_due_date_and_a_link_back()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync();

        // one from before the connection, one after it
        var (early, late) = (TaskKit.Key(), TaskKit.Key());
        await office.RaiseAsync(TaskKit.Signal(early, "Früher"));
        await office.ConnectAsync(matDo);
        await office.RaiseAsync(TaskKit.Signal(late, "Später") with { Severity = TodoSeverity.Urgent, DueDate = null, ActionHref = null });
        Assert.Equal(2, await office.WorkAsync());

        var points = (await office.OpenAsync()).ToDictionary(t => t.Key!);
        var project = matDo.Projects.Single(p => p.Name == "MatBiz").Id;
        var body = matDo.Bodies("POST tasks").Single(b => b["clientId"]!.GetValue<string>() == points[early].Id.ToString());
        Assert.Equal(("Notiz „Früher“ hat noch keinen Text", TaskKit.PublicUrl + "/sample/Edit?id=4711", "2026-06-20", 2, project),
            (body["content"]!.GetValue<string>(), body["description"]!.GetValue<string>(), body["dueDate"]!.GetValue<string>(), body["priority"]!.GetValue<int>(), body["projectId"]!.GetValue<string>()));

        // a title, a day, a priority and a link; nothing else leaves
        Assert.Equal(["clientId", "content", "description", "dueDate", "priority", "projectId"], body.AsObject().Select(f => f.Key).Order());
        var second = matDo.Live.Single(t => t.ClientId == points[late].Id.ToString());
        Assert.Equal((1, null, TaskKit.PublicUrl + "/Todos"), (second.Priority, second.DueDate, second.Description));

        // the same report again, the same events again, another look through everything: nothing goes out
        var calls = matDo.Asked.Count;
        await office.RaiseAsync(TaskKit.Signal(early, "Früher"));
        await office.DispatchAsync();
        await app.AsAsync(TestActors.System(office.Company.Id), async sp =>
        {
            var sync = sp.GetRequiredService<TaskSync>();
            await sync.PlanAsync([points[early].Id], retry: true, CancellationToken.None);
            await sync.PlanAsync([points[early].Id], retry: true, CancellationToken.None);
        });
        app.Clock.Advance(TaskSync.PlanEvery + TimeSpan.FromMinutes(1));
        Assert.Equal(0, await office.WorkAsync());
        Assert.Equal(calls, matDo.Asked.Count);
        var status = await office.StatusAsync();
        Assert.Equal((2, 0, 0, null), (status.Open, status.Waiting, status.Failed, status.Problem));
    }

    [DatabaseFact]
    public async Task A_todo_that_changes_patches_its_task_and_one_that_is_closed_completes_it()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var key = TaskKit.Key();
        var signal = TaskKit.Signal(key, "Alt");
        await office.RaiseAsync(signal);
        await office.WorkAsync();
        var task = Assert.Single(matDo.Tasks);

        // a person sorts it over there; only what changes here goes out
        (task.Priority, task.Description) = (1, "Mein Hinweis");
        await office.RaiseAsync(signal with { DueDate = new DateOnly(2026, 6, 25) });
        await office.WorkAsync();
        Assert.Equal(["dueDate"], matDo.Bodies("PATCH tasks").Single().AsObject().Select(f => f.Key));
        Assert.Equal(("2026-06-25", 1, "Mein Hinweis"), (task.DueDate, task.Priority, task.Description));

        // the severity tells no event: the look through everything finds it
        await office.RaiseAsync(signal with { DueDate = new DateOnly(2026, 6, 25), Severity = TodoSeverity.Urgent });
        app.Clock.Advance(TaskSync.PlanEvery + TimeSpan.FromMinutes(1));
        await office.WorkAsync();
        Assert.Equal(["priority"], matDo.Bodies("PATCH tasks")[^1].AsObject().Select(f => f.Key));

        // done here: ticked off there, once
        await office.SinkAsync(s => s.ResolveAsync(key));
        await office.WorkAsync();
        await office.WorkAsync();
        Assert.True(task.IsCompleted);
        Assert.Equal(1, task.Ticks);

        // the same occasion again: the same task opens
        await office.RaiseAsync(signal with { Args = ["Neu"] });
        await office.WorkAsync();
        Assert.Equal((false, "Notiz „Neu“ hat noch keinen Text"), (task.IsCompleted, task.Content));
        Assert.Single(matDo.Tasks);
        Assert.Single(matDo.Calls("POST tasks"), c => c == "POST tasks");
    }

    [DatabaseFact]
    public async Task An_own_point_goes_out_and_its_task_goes_with_it()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var own = await office.TodosAsync(t => t.CreateAsync(new TodoInput("Steuerberater anrufen", new DateOnly(2026, 6, 18), "Wegen der Abfindung von Frau Kern")));
        await office.WorkAsync();
        var task = Assert.Single(matDo.Tasks);
        Assert.Equal(("Steuerberater anrufen", $"{TaskKit.PublicUrl}/Todos/Edit?id={own.Id}", 4), (task.Content, task.Description, task.Priority));

        // the note stays here
        Assert.DoesNotContain(matDo.Asked, a => a.Body.Contains("Abfindung", StringComparison.Ordinal));
        await office.TodosAsync(async t =>
        {
            await t.DeleteAsync(own.Id);
            return 0;
        });
        await office.WorkAsync();
        Assert.True(task.IsDeleted);
        await office.WorkAsync();
        Assert.Single(matDo.Calls("DELETE tasks"));

        // one that is made and deleted before anything was sent never goes out
        var gone = await office.TodosAsync(t => t.CreateAsync(new TodoInput("Doch nicht")));
        await office.DispatchAsync();
        await office.TodosAsync(async t =>
        {
            await t.DeleteAsync(gone.Id);
            return 0;
        });
        await office.WorkAsync();
        Assert.Single(matDo.Tasks);
    }

    [DatabaseFact]
    public async Task Only_what_the_one_who_connected_sees_goes_out_and_no_name_of_staff()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var other = await app.CreatePersonAsync(office.Company.Id, "manager");
        var colleague = await NotificationKit.ActorAsync(app, other, office.Company);

        // a colleague's own point, and points given to them, by a module or by the person who connected
        await office.TodosAsync(colleague, t => t.CreateAsync(new TodoInput("Bewerbung schreiben")));
        await office.TodosAsync(t => t.CreateAsync(new TodoInput("Für den Kollegen", AssigneePersonId: other.PersonId)));
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Kollege") with { AssigneePersonId = other.PersonId });

        // an absence: the kind, never who and why, also when a rule wrote the title
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Abwesenheit von Mara Kern") with { Record = new RecordRef(StaffModule.AbsenceType, Guid.CreateVersion7()) });
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Personalakte Jo Berg") with { Record = new RecordRef(StaffModule.EmployeeType, Guid.CreateVersion7()) });

        // a kind of record nobody declares is not guessed at
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Unbekannt") with { Record = new RecordRef("gone.thing", Guid.CreateVersion7()) });
        await office.WorkAsync();

        Assert.Equal(["Abwesenheit: in MatBiz ansehen", "In MatBiz ansehen", "Person: in MatBiz ansehen"], matDo.Tasks.Select(t => t.Content).Order(StringComparer.Ordinal));
        Assert.All(new[] { "Mara", "Jo Berg", "Bewerbung", "Kolleg", "Unbekannt" }, word => Assert.DoesNotContain(matDo.Asked, a => a.Body.Contains(word, StringComparison.Ordinal)));
    }

    [DatabaseFact]
    public async Task What_the_person_may_no_longer_see_is_ticked_off()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var other = await app.CreatePersonAsync(office.Company.Id);
        var key = TaskKit.Key();
        await office.RaiseAsync(TaskKit.Signal(key));
        await office.WorkAsync();
        await office.RaiseAsync(TaskKit.Signal(key, "Geheim") with { AssigneePersonId = other.PersonId });
        await office.WorkAsync();
        var task = Assert.Single(matDo.Tasks);
        Assert.Equal((true, "Notiz „Einkauf“ hat noch keinen Text"), (task.IsCompleted, task.Content));
    }

    [DatabaseFact]
    public async Task A_module_off_and_on_again_makes_no_second_task()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key()));
        await office.WorkAsync();
        var task = Assert.Single(matDo.Tasks);

        await app.AsAsync(office.Admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Sample));
        await office.WorkAsync();
        Assert.True(task.IsCompleted);
        await app.AsAsync(office.Admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Sample, false));
        await office.WorkAsync();
        Assert.False(task.IsCompleted);
        Assert.Single(matDo.Tasks);
    }

    [DatabaseFact]
    public async Task MatDo_down_keeps_the_todo_and_pushes_later()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        matDo.Answer = _ => Results.StatusCode(503);
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Erste"));
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Zweite"));

        // the first refusal ends the pass: nobody knocks a hundred times
        Assert.Equal(1, await office.WorkAsync());
        Assert.Equal(2, (await office.OpenAsync()).Count);
        var status = await office.StatusAsync();
        Assert.Equal((TaskBoardState.Connected, 0, 2, "MatDo hat gerade ein Problem."), (status.State, status.Open, status.Waiting, status.Problem));

        // the pauses grow: 1, 5, 15, 30 minutes
        Assert.Equal(1, await office.SendAsync());
        Assert.Equal(0, await office.SendAsync());
        foreach (var minutes in new[] { 1, 5, 15, 30, 30 })
        {
            app.Clock.Advance(TimeSpan.FromMinutes(minutes) - TimeSpan.FromSeconds(1));
            Assert.Equal(0, await office.SendAsync());
            app.Clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(1, await office.SendAsync());
            Assert.Equal(1, await office.SendAsync());
        }

        // back again: everything goes, nothing twice
        matDo.Answer = null;
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal(2, await office.SendAsync());
        Assert.Equal(2, matDo.Tasks.Count);
        status = await office.StatusAsync();
        Assert.Equal((2, 0, null), (status.Open, status.Waiting, status.Problem));
    }

    [DatabaseFact]
    public async Task A_lost_answer_never_makes_a_second_task()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var (stays, closes, deletes) = (TaskKit.Key(), TaskKit.Key(), 0);
        await office.RaiseAsync(TaskKit.Signal(stays, "Bleibt"));
        await office.RaiseAsync(TaskKit.Signal(closes, "Erledigt"));
        var own = await office.TodosAsync(t => t.CreateAsync(new TodoInput("Eigener")));

        // MatDo makes each task, but nobody hears of it
        matDo.After = _ => Results.StatusCode(502);
        await office.DispatchAsync();
        for (; deletes < 3; deletes++)
        {
            Assert.Equal(1, await office.SendAsync());
        }

        Assert.Equal(3, matDo.Tasks.Count);
        matDo.After = null;

        // meanwhile one point changes, one is done, one is deleted
        await office.RaiseAsync(TaskKit.Signal(stays, "Bleibt anders"));
        await office.SinkAsync(s => s.ResolveAsync(closes));
        await office.TodosAsync(async t =>
        {
            await t.DeleteAsync(own.Id);
            return 0;
        });
        await office.DispatchAsync();
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        await office.SendAsync();
        Assert.Equal(3, matDo.Tasks.Count);
        Assert.False(matDo.Tasks.Single(t => t.Content == "Notiz „Bleibt anders“ hat noch keinen Text").IsCompleted);
        Assert.True(matDo.Tasks.Single(t => t.Content.Contains("Erledigt", StringComparison.Ordinal)).IsCompleted);
        Assert.True(matDo.Tasks.Single(t => t.Content == "Eigener").IsDeleted);
    }

    [DatabaseFact]
    public async Task A_worker_that_died_gives_its_point_back()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key()));
        await office.DispatchAsync();

        // the process ends while MatDo has just made the task
        using (var stop = new CancellationTokenSource())
        {
            matDo.After = _ =>
            {
                stop.Cancel();
                return Results.StatusCode(502);
            };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.AsAsync(TestActors.System(office.Company.Id), sp => sp.GetRequiredService<TaskBoardService>().RunDueAsync(stop.Token)));
        }

        matDo.After = null;
        Assert.Single(matDo.Tasks);
        Assert.Equal(0, await office.SendAsync());
        app.Clock.Advance(TaskSync.Lease);
        Assert.Equal(1, await office.SendAsync());
        Assert.Single(matDo.Tasks);
        Assert.Equal((1, 0), await office.StatusAsync() is var s ? (s.Open, s.Waiting) : default);
    }

    [DatabaseFact]
    public async Task Two_workers_send_each_point_once()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        for (var i = 0; i < 8; i++)
        {
            await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Punkt " + i));
        }

        await office.DispatchAsync();
        var tried = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => office.SendAsync()));
        Assert.Equal(8, tried.Sum());
        Assert.Equal(8, matDo.Bodies("POST tasks").Count);
        Assert.Equal(8, matDo.Tasks.Count);
    }

    [DatabaseFact]
    public async Task A_point_that_changes_while_its_task_is_on_the_way_is_sent_again()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var key = TaskKit.Key();
        await office.RaiseAsync(TaskKit.Signal(key, "Vorher"));
        await office.DispatchAsync();
        matDo.After = _ =>
        {
            matDo.After = null;
            office.RaiseAsync(TaskKit.Signal(key, "Nachher")).GetAwaiter().GetResult();
            office.DispatchAsync().GetAwaiter().GetResult();
            return null;
        };
        await office.SendAsync();
        await office.SendAsync();
        Assert.Equal("Notiz „Nachher“ hat noch keinen Text", Assert.Single(matDo.Tasks).Content);
    }

    [DatabaseFact]
    public async Task A_revoked_token_pauses_the_binding_and_says_reconnect()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var key = TaskKit.Key();
        await office.RaiseAsync(TaskKit.Signal(key));
        await office.WorkAsync();
        matDo.Disconnect();
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Zweite"));
        await office.WorkAsync();
        var status = await office.StatusAsync();
        Assert.Equal((TaskBoardState.Reconnect, "MatDo nimmt den Zugang nicht mehr an. Verbinde neu."), (status.State, status.Problem));

        // it rests: nobody asks with a key that is refused, whatever happens here
        var calls = matDo.Asked.Count;
        await office.SinkAsync(s => s.ResolveAsync(key));
        app.Clock.Advance(TimeSpan.FromHours(3));
        Assert.Equal(0, await office.WorkAsync());
        Assert.Equal(calls, matDo.Asked.Count);
        using var client = app.ClientAs(office.Admin);
        Assert.Contains("id=\"tasks-reconnect\"", await client.AssertPageAsync(TaskKit.Page), StringComparison.Ordinal);
        Assert.Contains("Neu verbinden", await client.AssertPageAsync("/Settings/Connections"), StringComparison.Ordinal);

        // "Neu verbinden" with one press; what happened meanwhile is caught up on
        await client.PressAsync("Connect");
        matDo.Decide(allow: true);
        await client.PressAsync("Poll");
        await office.SendAsync();
        Assert.Equal(TaskBoardState.Connected, (await office.StatusAsync()).State);
        Assert.Equal(2, matDo.Tasks.Count);
        Assert.True(matDo.Tasks[0].IsCompleted);
    }

    [DatabaseFact]
    public async Task A_proxy_that_answers_for_MatDo_ends_no_connection_and_loses_no_task()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var signal = TaskKit.Signal(TaskKit.Key());
        await office.RaiseAsync(signal);
        await office.WorkAsync();
        foreach (var status in new[] { 401, 404 })
        {
            matDo.Answer = _ => Results.Text("<html>nobody home</html>", "text/html", statusCode: status);
            await office.RaiseAsync(signal with { Args = ["Stand " + status] });
            await office.WorkAsync();
            Assert.Equal((TaskBoardState.Connected, 1, 1), await office.StatusAsync() is var s ? (s.State, s.Open, s.Waiting) : default);
            matDo.Answer = null;
            app.Clock.Advance(TimeSpan.FromMinutes(1));
            await office.SendAsync();
            Assert.Equal($"Notiz „Stand {status}“ hat noch keinen Text", Assert.Single(matDo.Live).Content);
        }
    }

    [DatabaseFact]
    public async Task Too_many_calls_pause_all_of_them_as_long_as_MatDo_says()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Erste"));
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Zweite"));
        foreach (var (after, seconds) in new (string?, int)[] { ("120", 120), (null, 60), ("999999", 3600), ("0", 1) })
        {
            matDo.Answer = http =>
            {
                if (after is not null)
                {
                    http.Response.Headers.RetryAfter = after;
                }

                return FakeMatDo.Error(429, "rate_limited", "Zu viele Anfragen.");
            };
            Assert.Equal(1, await office.WorkAsync());
            Assert.Equal(app.Clock.GetUtcNow().AddSeconds(seconds), (await office.StatusAsync()).PausedUntil);

            // nobody asks before the time is over, for no point
            matDo.Answer = null;
            var calls = matDo.Asked.Count;
            app.Clock.Advance(TimeSpan.FromSeconds(seconds) - TimeSpan.FromMilliseconds(500));
            Assert.Equal(0, await office.SendAsync());
            Assert.Equal(calls, matDo.Asked.Count);
            app.Clock.Advance(TimeSpan.FromMilliseconds(500));
        }

        // no attempt was counted: both go at once
        Assert.Equal(2, await office.SendAsync());
        Assert.Equal(2, matDo.Tasks.Count);
    }

    [DatabaseFact]
    public async Task Without_a_binding_no_call_leaves_the_app_and_the_todo_list_works()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync();
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key()));
        await office.TodosAsync(t => t.CreateAsync(new TodoInput("Eigener")));
        Assert.Equal(0, await office.WorkAsync());
        Assert.Equal(2, (await office.OpenAsync()).Count);
        await office.TodosAsync(async t => await t.CloseAsync((await t.ListAsync(new TodoQuery())).Items[0].Id));
        Assert.Single(await office.OpenAsync());

        // the pages open and ask nobody
        using var client = app.ClientAs(office.Admin);
        foreach (var page in new[] { "/Todos", "/Settings/Connections", TaskKit.Page })
        {
            await client.AssertPageAsync(page);
        }

        Assert.Empty(matDo.Asked);
    }

    [DatabaseFact]
    public async Task Disconnected_nothing_goes_out_and_the_same_account_gets_nothing_twice()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var (stays, closes) = (TaskKit.Key(), TaskKit.Key());
        await office.RaiseAsync(TaskKit.Signal(stays, "Bleibt"));
        await office.RaiseAsync(TaskKit.Signal(closes, "Erledigt"));
        await office.WorkAsync();
        await office.TasksAsync(t => t.DisconnectAsync());

        var calls = matDo.Asked.Count;
        await office.SinkAsync(s => s.ResolveAsync(closes));
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Neu"));
        Assert.Equal(0, await office.WorkAsync());
        Assert.Equal(calls, matDo.Asked.Count);
        Assert.Equal(2, matDo.Live.Count(t => !t.IsCompleted));

        await office.ConnectAsync(matDo);
        await office.SendAsync();
        Assert.Equal(3, matDo.Tasks.Count);
        Assert.True(matDo.Tasks[1].IsCompleted);
        Assert.Single(matDo.Projects, p => p.Name == "MatBiz");

        // another account has none of them: it gets the open ones in a project of its own, not in one of the name chosen for the first account
        await office.TasksAsync(t => t.CreateProjectAsync("ERP"));
        await office.TasksAsync(t => t.DisconnectAsync());
        matDo.Account = "8";
        matDo.Projects.Single(p => p.Name == "MatBiz").IsDeleted = true;
        await office.ConnectAsync(matDo);
        Assert.Equal(("Anna 8", "MatBiz"), await office.StatusAsync() is var other ? (other.Account, other.Project) : default);
        Assert.Equal((0, 2), await office.StatusAsync() is var s ? (s.Open, s.Waiting) : default);
    }

    [DatabaseFact]
    public async Task Switched_off_while_a_pass_runs_nothing_more_goes_out()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        for (var i = 0; i < 4; i++)
        {
            await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Punkt " + i));
        }

        await office.DispatchAsync();
        matDo.After = _ =>
        {
            matDo.After = null;
            office.TasksAsync(t => t.SetPushAsync(false)).GetAwaiter().GetResult();
            return null;
        };
        await office.SendAsync();
        Assert.Single(matDo.Tasks);
        app.Clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(0, await office.WorkAsync());

        // on again: the rest goes, the first one not again
        await office.TasksAsync(t => t.SetPushAsync(true));
        await office.SendAsync();
        Assert.Equal(4, matDo.Tasks.Count);
    }

    [DatabaseFact]
    public async Task A_task_deleted_in_MatDo_does_not_come_back_before_the_next_occasion()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var key = TaskKit.Key();
        await office.RaiseAsync(TaskKit.Signal(key, "Eins"));
        await office.WorkAsync();
        matDo.Tasks[0].IsDeleted = true;
        await office.RaiseAsync(TaskKit.Signal(key, "Zwei"));
        await office.WorkAsync();
        await office.RaiseAsync(TaskKit.Signal(key, "Drei"));
        app.Clock.Advance(TimeSpan.FromHours(2));
        await office.WorkAsync();
        Assert.Single(matDo.Tasks);
        Assert.Equal((TaskBoardState.Connected, 0, 0, null), await office.StatusAsync() is var s ? (s.State, s.Open, s.Waiting, s.Problem) : default);

        // the occasion ends and comes again: a task of its own
        await office.SinkAsync(t => t.ResolveAsync(key));
        await office.DispatchAsync();
        await office.RaiseAsync(TaskKit.Signal(key, "Wieder"));
        await office.WorkAsync();
        Assert.Equal("Notiz „Wieder“ hat noch keinen Text", Assert.Single(matDo.Live).Content);
    }

    [DatabaseFact]
    public async Task A_deleted_project_asks_for_another_one_and_the_open_points_go_there()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var (first, closed) = (TaskKit.Key(), TaskKit.Key());
        await office.RaiseAsync(TaskKit.Signal(first, "Eins"));
        await office.RaiseAsync(TaskKit.Signal(closed, "Fertig"));
        await office.WorkAsync();
        await office.SinkAsync(s => s.ResolveAsync(closed));
        await office.WorkAsync();
        matDo.Delete(matDo.Projects.Single(p => p.Name == "MatBiz"));

        await office.RaiseAsync(TaskKit.Signal(first, "Eins neu"));
        await office.WorkAsync();
        var status = await office.StatusAsync();
        Assert.Equal((true, "Das Projekt „MatBiz“ gibt es in MatDo nicht mehr. Wähle ein anderes."), (status.NeedsProject, status.Problem));
        Assert.Empty(matDo.Live);

        await office.TasksAsync(t => t.CreateProjectAsync("MatBiz"));
        await office.SendAsync();
        Assert.Equal("Notiz „Eins neu“ hat noch keinen Text", Assert.Single(matDo.Live).Content);

        // "Prüfen" finds it too, before any point changes
        matDo.Delete(matDo.Projects.Single(p => p.Name == "MatBiz" && !p.IsDeleted));
        await office.TasksAsync(t => t.CheckAsync());
        Assert.True((await office.StatusAsync()).NeedsProject);
    }

    [DatabaseFact]
    public async Task A_task_made_repeating_in_MatDo_loses_no_tick()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var key = TaskKit.Key();
        await office.RaiseAsync(TaskKit.Signal(key));
        await office.WorkAsync();
        var task = Assert.Single(matDo.Tasks);
        task.Recurrence = "FREQ=WEEKLY";
        await office.SinkAsync(s => s.ResolveAsync(key));
        await office.WorkAsync();
        Assert.Equal((1, false), (task.Ticks, task.IsCompleted));

        // it is open already: "reopen" would take the tick back
        await office.RaiseAsync(TaskKit.Signal(key));
        await office.WorkAsync();
        Assert.Equal(1, task.Ticks);
        Assert.Empty(matDo.Calls("POST tasks/" + task.Id + "/reopen"));
    }

    [DatabaseFact]
    public async Task A_refused_point_waits_for_a_change_and_holds_up_nobody()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var key = TaskKit.Key();
        await office.RaiseAsync(TaskKit.Signal(key, "Schlecht"));
        await office.DispatchAsync();
        matDo.Answer = _ =>
        {
            matDo.Answer = null;
            return FakeMatDo.Error(422, "invalid", "Das nehme ich nicht.", "content");
        };
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Gut"));
        Assert.Equal(2, await office.WorkAsync());
        Assert.Single(matDo.Tasks);
        var status = await office.StatusAsync();
        Assert.Equal((1, 1, "MatDo hat abgelehnt: „Das nehme ich nicht.“"), (status.Open, status.Failed, status.Problem));

        // looking through everything does not try it again, a change of the point does
        app.Clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(0, await office.WorkAsync());
        await office.RaiseAsync(TaskKit.Signal(key, "Besser"));
        Assert.Equal(1, await office.WorkAsync());
        Assert.Equal(2, matDo.Tasks.Count);
        Assert.Equal(0, (await office.StatusAsync()).Failed);
    }

    [DatabaseFact]
    public async Task Without_a_public_address_a_task_has_no_link_and_the_page_says_why()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        await app.PublicUrlAsync(null);
        try
        {
            await office.RaiseAsync(TaskKit.Signal(TaskKit.Key()));
            await office.WorkAsync();
            Assert.Null(Assert.Single(matDo.Tasks).Description);
            using var client = app.ClientAs(office.Admin);
            Assert.Contains("id=\"tasks-no-links\"", await client.AssertPageAsync(TaskKit.Page), StringComparison.Ordinal);
        }
        finally
        {
            await app.PublicUrlAsync(TaskKit.PublicUrl);
        }

        app.Clock.Advance(TaskSync.PlanEvery + TimeSpan.FromMinutes(1));
        await office.WorkAsync();
        Assert.Equal(TaskKit.PublicUrl + "/sample/Edit?id=4711", Assert.Single(matDo.Tasks).Description);
    }
}
