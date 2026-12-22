using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Notifications;
using MatBiz.Contracts.Shell;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Todos;
using MatBiz.Sample;
using MatBiz.Sample.Business;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Notifications;

/// <summary>The pages and the API of the notifications and of "Aufgaben" (K-17): the two counters of the frame, the four pages, the calls of a client.</summary>
[Collection(AppCollection.Name)]
public sealed class NotificationPageTests(BizFactory app)
{
    [DatabaseFact]
    public async Task The_bell_counts_the_unread_notifications_and_the_menu_the_open_due_points()
    {
        var company = await app.CreateCompanyAsync("Glocke " + NotificationKit.Tag());
        var bertaAccount = await app.CreatePersonAsync(company.Id, "staff");
        var berta = await app.ActorAsync(bertaAccount, company);
        var carl = await app.ActorAsync(await app.CreatePersonAsync(company.Id, "staff"), company);
        await app.NotificationsAsync(berta, n => n.SetSubscriptionsAsync([SampleService.SavedEvent]));
        var firstNote = await app.SaveNoteAsync(carl, "Erste Notiz");
        await app.SaveNoteAsync(carl, "Zweite Notiz");
        await app.DispatchAsync();

        // two points due (today and earlier), one later, one done: the entry counts two
        var today = DateOnly.FromDateTime(app.Clock.GetUtcNow().UtcDateTime);
        await app.AsAsync(Support.TestActors.System(company.Id), async sp =>
        {
            var sink = sp.GetRequiredService<ITodoSink>();
            await sink.RaiseAsync(new TodoSignal("sample.page.a", "sample", "page.test", "sample.Todo.Empty") { Args = ["A"], DueDate = today.AddDays(-3) });
            await sink.RaiseAsync(new TodoSignal("sample.page.b", "sample", "page.test", "sample.Todo.Empty") { Args = ["B"], DueDate = today });
            await sink.RaiseAsync(new TodoSignal("sample.page.c", "sample", "page.test", "sample.Todo.Empty") { Args = ["C"], DueDate = today.AddDays(5) });
            await sink.RaiseAsync(new TodoSignal("sample.page.d", "sample", "page.test", "sample.Todo.Empty") { Args = ["D"], DueDate = today.AddDays(-1) });
            await sink.ResolveAsync("sample.page.d");
        });
        app.Services.GetRequiredService<MenuBadgeCache>().Clear();

        var browser = await app.LoginAsync(bertaAccount.Email);
        var html = await browser.AssertPageAsync("/Todos", "Aufgaben");
        Assert.Contains("id=\"notification-bell\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Benachrichtigungen, 2 ungelesen\"", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"mat-topbar__badge\" aria-hidden=\"true\" data-unread=\"2\">2</span>", html, StringComparison.Ordinal);
        Assert.Contains("data-menu-key=\"todos\"", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"mat-nav__badge mat-nav__badge--warn\">2<span class=\"mat-sr-only\"> fällig</span></span>", html, StringComparison.Ordinal);
        Assert.Contains("Notiz „A“ hat noch keinen Text", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Notiz „D“", html, StringComparison.Ordinal);

        // open one: it is read, and the page of its record opens (K-13's links)
        var list = await browser.AssertPageAsync("/Notifications", "Benachrichtigungen");
        Assert.Contains("Erste Notiz", list, StringComparison.Ordinal);
        var first = (await app.NotificationsAsync(berta, n => n.ListAsync(new NotificationQuery()))).Items.First(n => n.Body == "Erste Notiz");
        using var open = await browser.PostFormAsync("/Notifications", new Dictionary<string, string> { ["Id"] = first.Id.ToString() }, "/Notifications?handler=Open");
        Assert.Equal(HttpStatusCode.Redirect, open.StatusCode);
        Assert.Equal("/sample/Edit?id=" + firstNote.Id, open.Headers.Location?.OriginalString);
        Assert.Contains("data-unread=\"1\"", await browser.TextAsync("/Notifications"), StringComparison.Ordinal);

        // all read: the bell has no count any more
        using var all = await browser.PostFormAsync("/Notifications", new Dictionary<string, string>(), "/Notifications?handler=ReadAll");
        Assert.Equal(HttpStatusCode.Redirect, all.StatusCode);
        var after = await browser.TextAsync("/Notifications");
        Assert.Contains("aria-label=\"Benachrichtigungen\"", after, StringComparison.Ordinal);
        Assert.DoesNotContain("mat-topbar__badge", after, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_pages_subscribe_create_tick_off_and_delete()
    {
        var company = await app.CreateCompanyAsync("Seiten " + NotificationKit.Tag());
        var account = await app.CreatePersonAsync(company.Id, "staff");
        var berta = await app.ActorAsync(account, company);
        var browser = await app.LoginAsync(account.Email);

        // subscriptions: one switch per event of the modules the person may read
        var settings = await browser.AssertPageAsync("/Notifications/Settings", "Abonnements");
        Assert.Contains("value=\"sample.note.saved\"", settings, StringComparison.Ordinal);
        using (var saved = await browser.PostFormAsync("/Notifications/Settings", new Dictionary<string, string> { ["Types"] = SampleService.SavedEvent }))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        Assert.Equal([SampleService.SavedEvent], (await app.NotificationsAsync(berta, n => n.SubscribableAsync())).Where(e => e.Subscribed).Select(e => e.Type));
        Assert.Contains("id=\"sub-sample-note-saved\" name=\"Types\" value=\"sample.note.saved\" checked", await browser.TextAsync("/Notifications/Settings"), StringComparison.Ordinal);

        // an own point: written, shown, ticked off, opened again, deleted
        await browser.AssertPageAsync("/Todos/Edit", "Neue Aufgabe");
        using (var missing = await browser.PostFormAsync("/Todos/Edit", new Dictionary<string, string> { ["Title"] = " " }))
        {
            Assert.Equal(HttpStatusCode.OK, missing.StatusCode);
            Assert.Contains("Bitte einen Titel eingeben.", WebUtility.HtmlDecode(await missing.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var created = await browser.PostFormAsync("/Todos/Edit", new Dictionary<string, string>
        {
            ["Title"] = "Angebot nachfassen",
            ["DueDate"] = "2026-06-20",
            ["Note"] = "Café Elbblick anrufen",
            ["Assignee"] = account.PersonId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        }))
        {
            Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        }

        var todo = Assert.Single((await app.AsAsync(berta, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items, t => t.Title == "Angebot nachfassen");
        Assert.Equal((new DateOnly(2026, 6, 20), account.PersonId, "Café Elbblick anrufen"), (todo.DueDate!.Value, todo.AssigneePersonId!.Value, todo.Note!));
        var list = await browser.AssertPageAsync("/Todos?who=mine", "Aufgaben");
        Assert.Contains("Angebot nachfassen", list, StringComparison.Ordinal);
        await browser.AssertPageAsync("/Todos/Edit?id=" + todo.Id, "Angebot nachfassen");

        using (var close = await browser.PostFormAsync("/Todos", new Dictionary<string, string> { ["Id"] = todo.Id.ToString() }, "/Todos?handler=Close"))
        {
            Assert.Equal("/Todos", close.Headers.Location?.OriginalString);
        }

        Assert.DoesNotContain($"data-todo=\"{todo.Id}\"", await browser.TextAsync("/Todos"), StringComparison.Ordinal);
        Assert.Contains($"data-todo=\"{todo.Id}\"", await browser.TextAsync("/Todos?state=done"), StringComparison.Ordinal);
        using (var reopen = await browser.PostFormAsync("/Todos", new Dictionary<string, string> { ["Id"] = todo.Id.ToString(), ["ReturnUrl"] = "//evil.test" }, "/Todos?handler=Reopen"))
        {
            Assert.Equal("/Todos", reopen.Headers.Location?.OriginalString);
        }

        var current = await app.AsAsync(berta, sp => sp.GetRequiredService<ITodos>().GetAsync(todo.Id));
        using (var deleted = await browser.PostFormAsync("/Todos/Edit?id=" + todo.Id, new Dictionary<string, string> { ["Id"] = todo.Id.ToString(), ["Revision"] = current!.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture) }, "/Todos/Edit?handler=Delete"))
        {
            Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        }

        Assert.Null(await app.AsAsync(berta, sp => sp.GetRequiredService<ITodos>().GetAsync(todo.Id)));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(new Uri("/Todos/Edit?id=" + todo.Id, UriKind.Relative))).StatusCode);

        // a point of a module is shown, not edited
        await app.AsAsync(Support.TestActors.System(company.Id), sp => sp.GetRequiredService<ITodoSink>().RaiseAsync(
            new TodoSignal("sample.page.module", "sample", "page.test", "sample.Todo.Empty") { Args = ["Modul"], ActionKey = "sample.Todo.Fill", ActionHref = "/sample" }));
        var item = Assert.Single((await app.AsAsync(berta, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items, t => t.Key == "sample.page.module");
        var shown = await browser.AssertPageAsync("/Todos/Edit?id=" + item.Id, "Notiz „Modul“ hat noch keinen Text");
        Assert.Contains("id=\"todo-module\"", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"todo-form\"", shown, StringComparison.Ordinal);
        Assert.Contains("href=\"/sample\"", shown, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_client_reads_and_changes_through_the_api()
    {
        var company = await app.CreateCompanyAsync("Schnittstelle " + NotificationKit.Tag());
        var account = await app.CreatePersonAsync(company.Id, "staff");
        var carl = await app.ActorAsync(await app.CreatePersonAsync(company.Id, "staff"), company);
        var client = app.Bearer(await app.DeviceTokenAsync(account), company.AppId);

        using (var put = await client.PutAsync(new Uri(ClientKit.Api + "notifications/subscriptions", UriKind.Relative), Json(new { types = new[] { SampleService.SavedEvent, "gibt.es.nicht" } })))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        var subscriptions = await client.JsonAsync(ClientKit.Api + "notifications/subscriptions");
        Assert.Contains(subscriptions.EnumerateArray(), e => e.GetProperty("type").GetString() == SampleService.SavedEvent && e.GetProperty("subscribed").GetBoolean());

        await app.SaveNoteAsync(carl, "Über die Schnittstelle");
        await app.DispatchAsync();
        var unread = await client.JsonAsync(ClientKit.Api + "notifications?unread=true");
        var one = Assert.Single(unread.GetProperty("items").EnumerateArray());
        Assert.Equal("Über die Schnittstelle", one.GetProperty("body").GetString());
        using (var read = await client.PostAsync(new Uri(ClientKit.Api + "notifications/" + one.GetProperty("id").GetString() + "/read", UriKind.Relative), null))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }

        Assert.Equal(0, (await client.JsonAsync(ClientKit.Api + "notifications?unread=true")).GetProperty("matching").GetInt32());
        using (var none = await client.PostAsync(new Uri(ClientKit.Api + "notifications/" + Guid.NewGuid() + "/read", UriKind.Relative), null))
        {
            Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        }

        // own points: create (again with the same id: the same point), change with the revision (a stale one: 409 with the current), close, reopen, delete
        var id = Guid.CreateVersion7();
        JsonElement created;
        using (var post = await client.PostAsync(new Uri(ClientKit.Api + "todos", UriKind.Relative), Json(new { id, title = "Rückruf", dueDate = "2026-06-30" })))
        {
            Assert.Equal(HttpStatusCode.Created, post.StatusCode);
            created = await post.Content.ReadFromJsonAsync<JsonElement>();
        }

        using (var again = await client.PostAsync(new Uri(ClientKit.Api + "todos", UriKind.Relative), Json(new { id, title = "Rückruf" })))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        var revision = created.GetProperty("revision").GetInt64();
        using (var put = await client.PutAsync(new Uri(ClientKit.Api + "todos/" + id, UriKind.Relative), Json(new { title = "Rückruf heute", revision })))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        using (var stale = await client.PutAsync(new Uri(ClientKit.Api + "todos/" + id, UriKind.Relative), Json(new { title = "Zu spät", revision })))
        {
            var problem = await stale.ProblemAsync(HttpStatusCode.Conflict, "conflict");
            Assert.Equal("Rückruf heute", problem.GetProperty("current").GetProperty("title").GetString());
        }

        var open = await client.JsonAsync(ClientKit.Api + "todos?mine=true");
        Assert.Contains(open.GetProperty("items").EnumerateArray(), t => t.GetProperty("id").GetGuid() == id && t.GetProperty("state").GetString() == "Open");
        using (var close = await client.PostAsync(new Uri(ClientKit.Api + "todos/" + id + "/close", UriKind.Relative), null))
        {
            Assert.Equal("Done", (await close.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("state").GetString());
        }

        Assert.Contains((await client.JsonAsync(ClientKit.Api + "todos?state=done")).GetProperty("items").EnumerateArray(), t => t.GetProperty("id").GetGuid() == id);
        using (var bad = await client.GetAsync(new Uri(ClientKit.Api + "todos?state=later", UriKind.Relative)))
        {
            await bad.ProblemAsync(HttpStatusCode.UnprocessableEntity, "invalid");
        }

        using (var reopen = await client.PostAsync(new Uri(ClientKit.Api + "todos/" + id + "/reopen", UriKind.Relative), null))
        {
            Assert.Equal("Open", (await reopen.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("state").GetString());
        }

        using (var delete = await client.DeleteAsync(new Uri(ClientKit.Api + "todos/" + id, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        }

        using (var gone = await client.GetAsync(new Uri(ClientKit.Api + "todos/" + id, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        }

        // the point travels in the client's stream of changes as GET todos/{id} answers it
        var stream = await client.JsonAsync(ClientKit.Api + "changes");
        Assert.Contains(stream.GetProperty("changes").EnumerateArray(), c => c.GetProperty("type").GetString() == TodoService.RecordType && c.GetProperty("id").GetGuid() == id && c.GetProperty("deleted").GetBoolean());
    }

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");
}
