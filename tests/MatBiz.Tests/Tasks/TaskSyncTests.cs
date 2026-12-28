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

        // the first call finds out that the task went with its project, the next one makes it anew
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

            // an administrator gets the way to the field, everybody else whom to ask
            const string Field = "href=\"/Settings/General?level=global\"";
            using var client = app.ClientAs(office.Admin);
            var html = await client.AssertPageAsync(TaskKit.Page);
            Assert.Contains("id=\"tasks-no-links\"", html, StringComparison.Ordinal);
            Assert.Contains(Field, html, StringComparison.Ordinal);
            using var other = app.ClientAs((await office.ColleagueAsync()).Admin);
            html = await other.AssertPageAsync(TaskKit.Page);
            Assert.Contains("Bitte einen Administrator, die öffentliche Adresse von MatBiz einzutragen.", html, StringComparison.Ordinal);
            Assert.DoesNotContain(Field, html, StringComparison.Ordinal);
        }
        finally
        {
            await app.PublicUrlAsync(TaskKit.PublicUrl);
        }

        app.Clock.Advance(TaskSync.PlanEvery + TimeSpan.FromMinutes(1));
        await office.WorkAsync();
        Assert.Equal(TaskKit.PublicUrl + "/sample/Edit?id=4711", Assert.Single(matDo.Tasks).Description);
    }

    [DatabaseFact]
    public async Task A_new_address_takes_no_word_away_that_somebody_wrote_in_MatDo()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        const string Path = "/sample/Edit?id=4711";
        async Task AddressAsync(string? url)
        {
            await app.PublicUrlAsync(url);
            app.Clock.Advance(TaskSync.PlanEvery + TimeSpan.FromMinutes(1));
            await office.WorkAsync();
        }

        try
        {
            await app.PublicUrlAsync(null);
            await office.RaiseAsync(TaskKit.Signal(TaskKit.Key()));
            await office.WorkAsync();
            var task = Assert.Single(matDo.Tasks);
            task.Description = "Rückruf am Montag";
            await AddressAsync(TaskKit.PublicUrl);
            Assert.Equal(TaskKit.PublicUrl + Path + "\nRückruf am Montag", task.Description);
            await AddressAsync("https://new.example.test");
            Assert.Equal("https://new.example.test" + Path + "\nRückruf am Montag", task.Description);
            await AddressAsync(null);
            Assert.Equal("Rückruf am Montag", task.Description);
        }
        finally
        {
            await app.PublicUrlAsync(TaskKit.PublicUrl);
        }

        // the answer to a creation was lost, and somebody writes before MatBiz asks again
        matDo.After = _ => Results.StatusCode(502);
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Verloren"));
        app.Clock.Advance(TaskSync.PlanEvery + TimeSpan.FromMinutes(1));
        await office.WorkAsync();
        await office.WorkAsync();
        matDo.After = null;
        var lost = matDo.Tasks.Single(t => t.Content.Contains("Verloren", StringComparison.Ordinal));
        lost.Description += "\nSchon bestellt";
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        await office.SendAsync();
        Assert.Equal(TaskKit.PublicUrl + Path + "\nSchon bestellt", lost.Description);
        Assert.Equal(0, (await office.StatusAsync()).Waiting);
    }

    [Fact]
    public void The_text_of_a_task_keeps_what_is_not_the_link()
    {
        foreach (var (text, old, link, expected) in new (string?, string?, string?, string?)[]
        {
            (null, null, "https://a/1", "https://a/1"),
            (" ", "https://a/1", null, null),
            ("https://a/1", "https://a/1", "https://b/1", "https://b/1"),
            ("https://a/1", "https://a/1", null, null),
            ("vor https://a/1 nach", "https://a/1", "https://b/1", "vor https://b/1 nach"),
            ("https://a/1\r\nWort", "https://a/1", null, "Wort"),

            // a longer link begins the same: it is another one
            ("https://a/12", "https://a/1", "https://b/1", "https://b/1\nhttps://a/12"),
            ("https://b/1\nWort", "https://a/1", "https://b/1", "https://b/1\nWort"),
            ("Wort", "https://a/1", null, "Wort"),
        })
        {
            Assert.Equal(expected, TaskNotes.With(text, old, link));
        }

        // MatDo would cut the end off: then the link stays away
        var full = new string('x', TaskNotes.MaxLength);
        Assert.Equal(full, TaskNotes.With(full, null, "https://b/1"));
    }

    [DatabaseFact]
    public async Task What_failed_after_a_lost_answer_is_shown_at_the_next_try()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var signal = TaskKit.Signal(TaskKit.Key(), "Alt");
        matDo.After = _ => Results.StatusCode(502);
        await office.RaiseAsync(signal);
        await office.WorkAsync();
        matDo.After = null;
        var task = Assert.Single(matDo.Tasks);
        task.IsCompleted = true;
        task.Completions.Add((app.Clock.GetUtcNow(), task.DueDate, null));

        // the point changed; MatDo says which task it is, and then fails
        await office.RaiseAsync(signal with { Args = ["Neu"], DueDate = new DateOnly(2026, 6, 25) });
        await office.DispatchAsync();
        matDo.Answer = http => http.Request.Method == "PATCH" ? Results.StatusCode(503) : null;
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        await office.SendAsync();
        Assert.Equal("Notiz „Alt“ hat noch keinen Text", task.Content);
        Assert.Equal(1, (await office.StatusAsync()).Waiting);

        matDo.Answer = null;
        app.Clock.Advance(TimeSpan.FromMinutes(5));
        await office.SendAsync();
        Assert.Equal(("Notiz „Neu“ hat noch keinen Text", "2026-06-25", false), (task.Content, task.DueDate, task.IsCompleted));
        Assert.Single(matDo.Tasks);
    }

    [DatabaseFact]
    public async Task A_project_chosen_while_a_call_was_on_its_way_stays()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var signal = TaskKit.Signal(TaskKit.Key(), "Eins");
        await office.RaiseAsync(signal);
        await office.WorkAsync();
        var next = matDo.AddProject("Danach");
        matDo.Delete(matDo.Projects.Single(p => p.Name == "MatBiz"));
        void ChooseDuring(string call) => matDo.Answer = http =>
        {
            if (http.Request.Method + " " + http.Request.Path.Value is var asked && asked.StartsWith(call, StringComparison.Ordinal))
            {
                matDo.Answer = null;
                office.TasksAsync(t => t.SetProjectAsync(next.Id)).GetAwaiter().GetResult();
            }

            return null;
        };

        // the worker finds out that the old one is gone, just when somebody has chosen
        ChooseDuring("GET /api/apps/v1/projects/");
        await office.RaiseAsync(signal with { Args = ["Zwei"] });
        await office.WorkAsync();
        Assert.Equal((false, "Danach"), await office.StatusAsync() is var s ? (s.NeedsProject, s.Project) : default);
        await office.SendAsync();
        await office.SendAsync();
        Assert.Equal((next.Id, "Notiz „Zwei“ hat noch keinen Text"), Assert.Single(matDo.Live) is var task ? (task.ProjectId, task.Content) : default);

        // the same while the first project is made: a name that is taken asks nobody any more
        matDo.AddProject("MatBiz");
        var other = await app.OfficeAsync();
        await other.TasksAsync(t => t.StartConnectAsync(matDo.Address));
        matDo.Answer = http =>
        {
            if (http.Request.Method == "POST" && http.Request.Path.Value!.EndsWith("/projects", StringComparison.Ordinal))
            {
                matDo.Answer = null;
                other.TasksAsync(t => t.SetProjectAsync(next.Id)).GetAwaiter().GetResult();
            }

            return null;
        };
        matDo.Decide(allow: true);
        await other.TasksAsync(t => t.PollAsync());
        Assert.Equal((false, "Danach"), await other.StatusAsync() is var o ? (o.NeedsProject, o.Project) : default);
    }

    [DatabaseFact]
    public async Task Connected_again_what_happened_meanwhile_goes_out_at_once_also_after_a_failed_check()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var key = TaskKit.Key();
        await office.RaiseAsync(TaskKit.Signal(key, "Erledigt"));
        await office.WorkAsync();
        await office.TasksAsync(t => t.DisconnectAsync());
        await office.SinkAsync(s => s.ResolveAsync(key));
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Neu"));
        await office.DispatchAsync();

        matDo.Answer = http =>
        {
            if (!http.Request.Path.Value!.EndsWith("/me", StringComparison.Ordinal))
            {
                return null;
            }

            matDo.Answer = null;
            return Results.StatusCode(503);
        };
        await office.ConnectAsync(matDo);
        Assert.Null(matDo.Answer);
        await office.SendAsync();
        Assert.Equal([true, false], matDo.Tasks.Select(t => t.IsCompleted));
    }

    [DatabaseFact]
    public async Task A_task_moved_before_its_project_was_deleted_goes_on()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var (stays, closes, lost) = (TaskKit.Key(), TaskKit.Key(), TaskKit.Key());
        await office.RaiseAsync(TaskKit.Signal(stays, "Bleibt"));
        await office.RaiseAsync(TaskKit.Signal(closes, "Erledigt"));
        await office.WorkAsync();

        // a third one is made, but nobody hears of it; it stays in the project
        matDo.After = _ => Results.StatusCode(502);
        await office.RaiseAsync(TaskKit.Signal(lost, "Verloren"));
        await office.WorkAsync();
        matDo.After = null;

        // tidying up: into a project of one's own, then the empty one goes
        var mine = matDo.AddProject("Büro");
        var moved = matDo.Tasks.Where(t => !t.Content.Contains("Verloren", StringComparison.Ordinal)).ToList();
        moved.ForEach(t => t.ProjectId = mine.Id);
        matDo.Delete(matDo.Projects.Single(p => p.Name == "MatBiz"));
        await office.TasksAsync(t => t.CheckAsync());
        Assert.True((await office.StatusAsync()).NeedsProject);

        // one is done before anybody chose
        await office.SinkAsync(s => s.ResolveAsync(closes));
        await office.WorkAsync();
        await office.TasksAsync(t => t.SetProjectAsync(mine.Id));
        await office.SendAsync();
        await office.SendAsync();
        Assert.Equal([false, true], moved.Select(t => t.IsCompleted));
        Assert.Equal(["Bleibt", "Erledigt", "Verloren"], matDo.Live.Select(t => t.Content.Split('„', '“')[1]).Order(StringComparer.Ordinal));
        Assert.All(matDo.Live, t => Assert.Equal(mine.Id, t.ProjectId));
    }

    [DatabaseFact]
    public async Task A_task_nobody_heard_of_comes_back_when_its_project_was_deleted()
    {
        foreach (var isLostTwice in new[] { false, true })
        {
            await using var matDo = await FakeMatDo.StartAsync();
            var office = await app.OfficeAsync(matDo);
            matDo.After = _ => Results.StatusCode(502);
            await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Verloren"));
            await office.WorkAsync();
            matDo.After = null;
            var next = matDo.AddProject("Danach");
            matDo.Delete(matDo.Projects.Single(p => p.Name == "MatBiz"));
            if (isLostTwice)
            {
                // chosen before the next try, and that one is not answered either
                await office.TasksAsync(t => t.SetProjectAsync(next.Id));
                matDo.Answer = _ => Results.StatusCode(503);
                app.Clock.Advance(TimeSpan.FromMinutes(1));
                await office.SendAsync();
                matDo.Answer = null;
            }
            else
            {
                // the worker comes first: nobody pressed "Prüfen"
                app.Clock.Advance(TimeSpan.FromMinutes(1));
                await office.SendAsync();
                Assert.True((await office.StatusAsync()).NeedsProject);
                await office.TasksAsync(t => t.SetProjectAsync(next.Id));
            }

            app.Clock.Advance(TimeSpan.FromMinutes(5));
            await office.SendAsync();
            await office.SendAsync();
            Assert.Equal((next.Id, "Notiz „Verloren“ hat noch keinen Text"), Assert.Single(matDo.Live) is var task ? (task.ProjectId, task.Content) : default);
        }
    }

    [DatabaseFact]
    public async Task A_task_nobody_heard_of_stays_deleted_when_only_it_was_deleted()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        matDo.After = _ => Results.StatusCode(502);
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Verloren"));
        await office.WorkAsync();
        matDo.After = null;
        Assert.Single(matDo.Tasks).IsDeleted = true;

        // another project chosen since changes nothing about it: the earlier one is still there
        await office.TasksAsync(t => t.SetProjectAsync(matDo.AddProject("Danach").Id));
        for (var i = 0; i < 3; i++)
        {
            app.Clock.Advance(TimeSpan.FromMinutes(5));
            await office.SendAsync();
        }

        Assert.Single(matDo.Tasks);
        Assert.Equal((0, null), await office.StatusAsync() is var s ? (s.Waiting, s.Problem) : default);
    }

    [DatabaseFact]
    public async Task A_tick_whose_answer_was_lost_does_not_move_a_repeating_task_twice()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var keys = Enumerable.Range(0, 4).Select(_ => TaskKit.Key()).ToList();
        foreach (var key in keys)
        {
            await office.RaiseAsync(TaskKit.Signal(key, key));
        }

        await office.WorkAsync();
        var tasks = keys.Select(key => matDo.Tasks.Single(t => t.Content.Contains(key, StringComparison.Ordinal))).ToList();
        tasks.ForEach(t => t.Recurrence = "FREQ=WEEKLY");

        // its clock is a little behind; the tick arrives, its answer does not
        matDo.Drift = TimeSpan.FromMinutes(-3);
        matDo.After = _ => Results.StatusCode(502);
        await office.SinkAsync(s => s.ResolveAsync(keys[0]));
        await office.WorkAsync();
        matDo.After = null;
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        await office.SendAsync();
        Assert.Equal((1, "2026-06-27"), (tasks[0].Ticks, tasks[0].DueDate));

        // the process ends while the tick is on its way
        await office.SinkAsync(s => s.ResolveAsync(keys[1]));
        await office.DispatchAsync();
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
        app.Clock.Advance(TaskSync.Lease);
        await office.SendAsync();
        Assert.Equal((1, "2026-06-27"), (tasks[1].Ticks, tasks[1].DueDate));

        // one that never arrived is sent again; nothing was asked about it as long as nothing went wrong
        Assert.Equal(2, matDo.Calls("PATCH tasks").Count);
        matDo.Answer = _ => Results.StatusCode(503);
        await office.SinkAsync(s => s.ResolveAsync(keys[2]));
        await office.WorkAsync();
        matDo.Answer = null;
        Assert.Equal(0, tasks[2].Ticks);
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        await office.SendAsync();
        Assert.Equal(1, tasks[2].Ticks);

        // one MatDo turned away did not arrive: what a person ticks there afterwards is not taken for it
        matDo.Answer = http => http.Request.Path.Value!.EndsWith("/complete", StringComparison.Ordinal) ? Results.StatusCode(429) : null;
        await office.SinkAsync(s => s.ResolveAsync(keys[3]));
        await office.WorkAsync();
        matDo.Answer = null;
        tasks[3].Completions.Add((app.Clock.GetUtcNow(), "2026-06-20", "2026-06-27"));
        tasks[3].DueDate = "2026-06-27";
        app.Clock.Advance(TimeSpan.FromMinutes(2));
        await office.SendAsync();
        Assert.Equal((2, "2026-07-04"), (tasks[3].Ticks, tasks[3].DueDate));
        Assert.Equal((0, null), await office.StatusAsync() is var s ? (s.Waiting, s.Problem) : default);
    }

    [DatabaseFact]
    public async Task A_point_that_comes_back_after_a_lost_tick_opens_its_task()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        var signal = TaskKit.Signal(TaskKit.Key());
        await office.RaiseAsync(signal);
        await office.WorkAsync();
        matDo.After = _ => Results.StatusCode(502);
        await office.SinkAsync(s => s.ResolveAsync(signal.Key));
        await office.WorkAsync();
        matDo.After = null;
        var task = Assert.Single(matDo.Tasks);
        Assert.True(task.IsCompleted);
        await office.RaiseAsync(signal);
        await office.DispatchAsync();
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        await office.SendAsync();
        Assert.False(task.IsCompleted);
        Assert.Single(matDo.Tasks);
    }

    [DatabaseFact]
    public async Task A_company_out_of_use_sends_nothing_and_catches_up_afterwards()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        await app.WithWorkerAsync([office], async worker =>
        {
            await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Wartet"));
            await office.DispatchAsync();
            await office.UseAsync(false);
            var calls = matDo.Asked.Count;
            app.Clock.Advance(TimeSpan.FromHours(2));
            Assert.Equal(0, await worker.RunOnceAsync());
            Assert.Equal(calls, matDo.Asked.Count);

            await office.UseAsync(true);
            Assert.Equal(1, await worker.RunOnceAsync());
            Assert.Single(matDo.Live);
        });
    }

    [DatabaseFact]
    public async Task A_MatDo_that_hangs_holds_up_no_other_company()
    {
        await using var silent = await FakeMatDo.StartAsync();
        await using var matDo = await FakeMatDo.StartAsync();
        var (hangs, office) = (await app.OfficeAsync(silent), await app.OfficeAsync(matDo));
        await hangs.RaiseAsync(TaskKit.Signal(TaskKit.Key()));
        await office.RaiseAsync(TaskKit.Signal(TaskKit.Key()));
        await office.DispatchAsync();
        await app.WithWorkerAsync([hangs, office], async worker =>
        {
            var end = new TaskCompletionSource();
            silent.Answer = _ => FakeMatDo.Silence(end.Task);
            var pass = worker.RunOnceAsync();
            try
            {
                await silent.ArrivedAsync("POST tasks");
                await matDo.ArrivedAsync("POST tasks");
                Assert.False(pass.IsCompleted);
            }
            finally
            {
                end.SetResult();
            }

            Assert.Equal(2, await pass);
        });
        Assert.Single(matDo.Live);
    }

    [DatabaseFact]
    public async Task A_pass_takes_no_further_point_when_its_time_is_over()
    {
        await using var matDo = await FakeMatDo.StartAsync();
        var office = await app.OfficeAsync(matDo);
        for (var i = 0; i < 5; i++)
        {
            await office.RaiseAsync(TaskKit.Signal(TaskKit.Key(), "Punkt " + i));
        }

        // slow, but it answers: no call fails
        await office.DispatchAsync();
        matDo.After = _ =>
        {
            app.Clock.Advance(TaskSync.Budget / 2);
            return null;
        };
        Assert.Equal(2, await office.SendAsync());
        Assert.Equal(2, matDo.Tasks.Count);
        matDo.After = null;
        Assert.Equal(3, await office.SendAsync());
        Assert.Equal(5, matDo.Tasks.Count);
    }
}
