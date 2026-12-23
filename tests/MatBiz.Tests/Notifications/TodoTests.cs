using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Platform;
using MatBiz.Kernel.Todos;
using MatBiz.Sample;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Notifications;

/// <summary>"Zu erledigen" against a real PostgreSQL (K-17): what a module reports, resolves and a person ticks off, who sees what, in which company.</summary>
[Collection(AppCollection.Name)]
public sealed class TodoTests(BizFactory app)
{
    private const string Kind = "note.check";

    private static TodoSignal Signal(string key, params string[] args) => new(key, ModuleIds.Sample, Kind, "sample.Todo.Empty")
    {
        Args = args,
        Record = new RecordRef("sample.note", Guid.CreateVersion7()),
        ActionKey = "sample.Todo.Fill",
        ActionHref = "/sample",
        Permission = SampleModule.NotesWrite,
        Severity = TodoSeverity.Warn,
    };

    private static string Key() => "sample.note.check:" + Guid.NewGuid().ToString("N");

    private Task Sink(TestCompany company, Func<ITodoSink, Task> action) =>
        app.AsAsync(TestActors.System(company.Id), sp => action(sp.GetRequiredService<ITodoSink>()));

    private Task<T> Todos<T>(BizActor actor, Func<ITodos, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<ITodos>()));

    private Task<TodoDto?> FindAsync(BizActor actor, string key) => Todos(actor, async t =>
        (await t.ListAsync(new TodoQuery(State: null, PageSize: 500))).Items.FirstOrDefault(i => i.Key == key));

    /// <summary>The events <c>kernel.todo.*</c> in the kernel's outbox about <paramref name="id"/>, oldest first.</summary>
    private Task<List<(string Type, JsonElement Payload)>> EventsOfAsync(Guid id) => app.AsAsync(TestActors.System(null), async sp =>
    {
        var rows = await sp.GetRequiredService<KernelDbContext>().OutboxMessage.AsNoTracking()
            .Where(m => m.Type.StartsWith("kernel.todo."))
            .OrderBy(m => m.Id)
            .Select(m => new { m.Type, m.Payload })
            .ToListAsync();
        return rows.Select(r => (r.Type, JsonDocument.Parse(r.Payload).RootElement.Clone()))
            .Where(r => r.Item2.GetProperty("id").GetGuid() == id)
            .ToList();
    });

    [DatabaseFact]
    public async Task Raising_the_same_key_twice_keeps_one_item_and_updates_it()
    {
        var company = await app.CreateCompanyAsync("Aufgaben A " + NotificationKit.Tag());
        var admin = TestActors.Admin(company.Id);
        var key = Key();
        await Sink(company, s => s.RaiseAsync(Signal(key, "Erste")));
        await Sink(company, s => s.RaiseAsync(Signal(key, "Zweite") with { DueDate = new DateOnly(2026, 6, 10) }));
        await Sink(company, s => s.RaiseAsync(Signal(key, "Zweite") with { DueDate = new DateOnly(2026, 6, 10) }));

        var items = (await Todos(admin, t => t.ListAsync(new TodoQuery(State: null, PageSize: 500)))).Items.Where(i => i.Key == key).ToList();
        var item = Assert.Single(items);
        Assert.Equal("Notiz „Zweite“ hat noch keinen Text", item.Title);
        Assert.Equal("Beispielmodul · Text ergänzen", item.Line);
        Assert.Equal(("Ausfüllen", "/sample", TodoSeverity.Warn, TodoState.Open), (item.ActionTitle, item.ActionHref, item.Severity, item.State));
        Assert.True(item.IsDue);
        Assert.False(item.IsOwn);

        // created once, changed once (the third report changed nothing); the title in the language of the company
        var events = await EventsOfAsync(item.Id);
        Assert.Equal([TodoEvents.Created, TodoEvents.Changed], events.Select(e => e.Type));
        Assert.Equal("Notiz „Zweite“ hat noch keinen Text", events[1].Payload.GetProperty("title").GetString());
        Assert.Equal(key, events[1].Payload.GetProperty("key").GetString());
        Assert.Equal("2026-06-10", events[1].Payload.GetProperty("dueDate").GetString());

        // in English for a person who reads English
        Assert.Equal("Note “Zweite” has no text yet", (await FindAsync(admin with { Language = "en" }, key))!.Title);

        // a key without its module and an address outside MatBiz are refused
        Assert.Equal("invalid", (await Assert.ThrowsAsync<BizException>(() => Sink(company, s => s.RaiseAsync(Signal("other.thing:1"))))).Code);
        Assert.Equal("invalid", (await Assert.ThrowsAsync<BizException>(() => Sink(company, s => s.RaiseAsync(Signal(Key()) with { ActionHref = "//evil.test/x" })))).Code);
        Assert.Equal("invalid", (await Assert.ThrowsAsync<BizException>(() => Sink(company, s => s.RaiseAsync(Signal(Key()) with { ActionHref = "https://evil.test" })))).Code);
    }

    [DatabaseFact]
    public async Task Resolving_closes_it_as_the_module()
    {
        var company = await app.CreateCompanyAsync("Aufgaben B " + NotificationKit.Tag());
        var admin = TestActors.Admin(company.Id);
        var key = Key();
        await Sink(company, s => s.RaiseAsync(Signal(key, "Offen")));
        await Sink(company, s => s.ResolveAsync(key));

        var done = (await FindAsync(admin, key))!;
        Assert.Equal((TodoState.Done, TodoClosedBy.Module), (done.State, done.ClosedBy));
        Assert.NotNull(done.ClosedUtc);
        var events = await EventsOfAsync(done.Id);
        Assert.Equal(TodoEvents.Done, events[^1].Type);
        Assert.Equal("Module", events[^1].Payload.GetProperty("closedBy").GetString());

        // reported again after it was resolved: a new occasion, it is open again
        await Sink(company, s => s.RaiseAsync(Signal(key, "Wieder")));
        var again = (await FindAsync(admin, key))!;
        Assert.Equal((TodoState.Open, (TodoClosedBy?)null), (again.State, again.ClosedBy));
        Assert.Equal(TodoEvents.Changed, (await EventsOfAsync(done.Id))[^1].Type);

        // resolving a key nobody reported does nothing
        await Sink(company, s => s.ResolveAsync(Key()));
    }

    [DatabaseFact]
    public async Task What_a_source_no_longer_names_is_closed()
    {
        var company = await app.CreateCompanyAsync("Aufgaben C " + NotificationKit.Tag());
        var admin = TestActors.Admin(company.Id);
        var (a, b) = (Key(), Key());
        var other = Key();
        await Sink(company, s => s.RaiseAsync(Signal(a, "A")));
        await Sink(company, s => s.RaiseAsync(Signal(b, "B")));
        await Sink(company, s => s.RaiseAsync(Signal(other, "Andere Art") with { Kind = "note.other" }));

        await Sink(company, s => s.ResolveMissingAsync(ModuleIds.Sample, Kind, [a]));

        Assert.Equal(TodoState.Open, (await FindAsync(admin, a))!.State);
        Assert.Equal((TodoState.Done, TodoClosedBy.Module), ((await FindAsync(admin, b))!.State, (await FindAsync(admin, b))!.ClosedBy));
        Assert.Equal(TodoState.Open, (await FindAsync(admin, other))!.State);
        Assert.Equal(1, (await Todos(admin, t => t.ListAsync(new TodoQuery(TodoState.Done, PageSize: 500)))).Items.Count(i => i.Key == b));
    }

    [DatabaseFact]
    public async Task An_item_a_person_closed_is_not_reopened_by_the_next_refresh()
    {
        var company = await app.CreateCompanyAsync("Aufgaben D " + NotificationKit.Tag());
        var person = TestActors.Person(company.Id, SampleModule.NotesRead, SampleModule.NotesWrite);
        var key = Key();
        await Sink(company, s => s.RaiseAsync(Signal(key, "Abhaken")));
        var item = (await FindAsync(person, key))!;
        var closed = await Todos(person, t => t.CloseAsync(item.Id));
        Assert.Equal((TodoState.Done, TodoClosedBy.Person), (closed.State, closed.ClosedBy));
        Assert.Equal("Person", (await EventsOfAsync(item.Id))[^1].Payload.GetProperty("closedBy").GetString());

        // the next refresh names it again: it stays closed
        await Sink(company, s => s.RaiseAsync(Signal(key, "Abhaken")));
        await Sink(company, s => s.ResolveMissingAsync(ModuleIds.Sample, Kind, [key]));
        Assert.Equal((TodoState.Done, TodoClosedBy.Person), ((await FindAsync(person, key))!.State, (await FindAsync(person, key))!.ClosedBy));

        // the module resolves it, and a later report is a new occasion
        await Sink(company, s => s.ResolveAsync(key));
        Assert.Equal(TodoState.Done, (await FindAsync(person, key))!.State);
        await Sink(company, s => s.RaiseAsync(Signal(key, "Neu")));
        Assert.Equal(TodoState.Open, (await FindAsync(person, key))!.State);

        // a person may open a done point again and tick it off once more
        await Todos(person, t => t.CloseAsync(item.Id));
        Assert.Equal(TodoState.Open, (await Todos(person, t => t.ReopenAsync(item.Id))).State);
    }

    [DatabaseFact]
    public async Task A_person_without_the_right_does_not_see_the_item()
    {
        var company = await app.CreateCompanyAsync("Aufgaben E " + NotificationKit.Tag());
        var reader = TestActors.Person(company.Id, SampleModule.NotesRead) with { PersonId = 902 };
        var writer = TestActors.Person(company.Id, SampleModule.NotesRead, SampleModule.NotesWrite);
        var blind = TestActors.Person(company.Id, SampleModule.NotesWrite) with { PersonId = 903 };
        var key = Key();
        await Sink(company, s => s.RaiseAsync(Signal(key, "Nur mit Recht") with { DueDate = new DateOnly(2026, 6, 1) }));
        var id = (await FindAsync(writer, key))!.Id;

        Assert.Null(await FindAsync(reader, key));
        Assert.Null(await Todos(reader, t => t.GetAsync(id)));

        // the right of the point is not enough: it names a note, so the one to read notes is asked for as well (as the notifications do)
        Assert.Null(await FindAsync(blind, key));
        Assert.Null(await Todos(blind, t => t.GetAsync(id)));
        Assert.Equal(0, await Todos(blind, t => t.DueCountAsync()));
        Assert.Equal("not_found", (await Assert.ThrowsAsync<BizException>(() => Todos(reader, t => t.CloseAsync(id)))).Code);
        Assert.Equal(0, await Todos(reader, t => t.DueCountAsync()));
        Assert.Equal(1, await Todos(writer, t => t.DueCountAsync()));

        // given to the reader, it is theirs to see; without a right it is everybody's
        await Sink(company, s => s.RaiseAsync(Signal(key, "Nur mit Recht") with { AssigneePersonId = reader.PersonId }));
        Assert.NotNull(await Todos(reader, t => t.GetAsync(id)));
        Assert.Contains((await Todos(reader, t => t.ListAsync(new TodoQuery(Mine: true)))).Items, i => i.Id == id);
        var open = Key();
        await Sink(company, s => s.RaiseAsync(Signal(open, "Für alle") with { Permission = null, Record = null }));
        Assert.NotNull(await FindAsync(TestActors.Person(company.Id), open));

        // an own point is seen by whom it was written for, and only an own point can be changed
        var own = await Todos(writer, t => t.CreateAsync(new TodoInput("Eigene Notiz", Note: "Nur für mich")));
        Assert.True(own.IsOwn);
        Assert.Null(await Todos(reader, t => t.GetAsync(own.Id)));
        Assert.Contains((await Todos(writer, t => t.ListAsync(new TodoQuery(Mine: true)))).Items, i => i.Id == own.Id);
        Assert.Equal("not_own", (await Assert.ThrowsAsync<BizException>(() => Todos(writer, t => t.UpdateAsync(id, new TodoInput("Anders"), null)))).Code);
        var changed = await Todos(writer, t => t.UpdateAsync(own.Id, new TodoInput("Eigene Notiz, geändert"), own.Revision));
        Assert.Equal("Eigene Notiz, geändert", changed.Title);
        Assert.Equal("conflict", (await Assert.ThrowsAsync<BizConflictException>(() => Todos(writer, t => t.UpdateAsync(own.Id, new TodoInput("Zu spät"), own.Revision)))).Code);
        Assert.Equal("required", (await Assert.ThrowsAsync<BizException>(() => Todos(writer, t => t.CreateAsync(new TodoInput(" "))))).Code);
        Assert.Equal("invalid", (await Assert.ThrowsAsync<BizException>(() => Todos(writer, t => t.CreateAsync(new TodoInput("Wem?", AssigneePersonId: 987654321))))).Code);
        await Todos(writer, async t =>
        {
            await t.DeleteAsync(own.Id);
            return true;
        });
        Assert.Null(await Todos(writer, t => t.GetAsync(own.Id)));
        Assert.Equal(TodoEvents.Removed, (await EventsOfAsync(own.Id))[^1].Type);
    }

    [DatabaseFact]
    public async Task Items_of_a_module_that_is_off_are_hidden_and_come_back()
    {
        var company = await app.CreateCompanyAsync("Aufgaben F " + NotificationKit.Tag());
        var admin = TestActors.Admin(company.Id);
        var key = Key();
        await Sink(company, s => s.RaiseAsync(Signal(key, "Schaltbar")));
        var own = await Todos(admin, t => t.CreateAsync(new TodoInput("Bleibt")));
        var openBefore = await Todos(admin, t => t.OpenCountAsync());

        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Sample));
        try
        {
            Assert.Null(await FindAsync(admin, key));
            Assert.NotNull(await Todos(admin, t => t.GetAsync(own.Id)));
            Assert.Equal(openBefore - 1, await Todos(admin, t => t.OpenCountAsync()));
        }
        finally
        {
            await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Sample, withRequirements: true));
        }

        Assert.NotNull(await FindAsync(admin, key));
        Assert.Equal(openBefore, await Todos(admin, t => t.OpenCountAsync()));
    }

    [DatabaseFact]
    public async Task Another_company_never_sees_the_item()
    {
        var first = await app.CreateCompanyAsync("Aufgaben G " + NotificationKit.Tag());
        var second = await app.CreateCompanyAsync("Aufgaben H " + NotificationKit.Tag());
        var key = Key();
        await Sink(first, s => s.RaiseAsync(Signal(key, "Nur in der ersten")));
        var id = (await FindAsync(TestActors.Admin(first.Id), key))!.Id;
        var own = await Todos(TestActors.Admin(first.Id), t => t.CreateAsync(new TodoInput("Auch nur dort")));

        var otherAdmin = TestActors.Admin(second.Id);
        Assert.Null(await FindAsync(otherAdmin, key));
        Assert.Null(await Todos(otherAdmin, t => t.GetAsync(id)));
        Assert.Null(await Todos(otherAdmin, t => t.GetAsync(own.Id)));
        Assert.Equal("not_found", (await Assert.ThrowsAsync<BizException>(() => Todos(otherAdmin, t => t.CloseAsync(id)))).Code);

        // the same key in the second company is a point of its own
        await Sink(second, s => s.RaiseAsync(Signal(key, "Eigener Punkt")));
        var theirs = (await FindAsync(otherAdmin, key))!;
        Assert.NotEqual(id, theirs.Id);
        Assert.Equal(TodoState.Open, (await FindAsync(TestActors.Admin(first.Id), key))!.State);
    }

    [DatabaseFact]
    public async Task The_platform_gets_counts_and_kinds_only()
    {
        var company = await app.CreateCompanyAsync("Aufgaben Plattform " + NotificationKit.Tag());
        await Sink(company, s => s.RaiseAsync(Signal(Key(), "Geheimer Kunde") with { DueDate = new DateOnly(2026, 1, 1) }));
        await Todos(TestActors.Admin(company.Id), t => t.CreateAsync(new TodoInput("Privater Titel")));

        var (values, rows) = await app.AsAsync(TestActors.System(null), async sp => (
            await sp.GetServices<IPlatformStateSource>().OfType<TodoPlatformValues>().Single().ReadAsync(),
            await sp.GetServices<IPlatformListSource>().Single(s => s.Id == TodoPlatformValues.Widget).ReadAsync()));

        var tile = Assert.Single(values);
        Assert.Equal((TodoPlatformValues.Tile, "warn"), (tile.Key, tile.Level));
        Assert.True((long)tile.Value! >= 2);
        var sample = Assert.Single(rows, r => r.SubtitleKey == "sample.Module.Name");
        Assert.Equal(("todos.Platform.Row", "warn"), (sample.TitleKey, sample.Level));
        Assert.Contains(rows, r => r.SubtitleKey == "todos.Platform.Own");
        Assert.All(rows, r => Assert.All(r.Args, a => Assert.IsType<int>(a)));
    }
}
