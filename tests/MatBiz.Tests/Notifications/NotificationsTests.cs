using System.Net;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Notifications;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Notifications;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Todos;
using MatBiz.Sample.Business;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Notifications;

/// <summary>
/// The notifications against a real PostgreSQL (K-17, port of generation 2's <c>NotificationsTests</c>): subscriptions, points given to
/// somebody, no double message, no message to oneself, nothing from a module that is off or that the person may not read, the clean-up.
/// </summary>
[Collection(AppCollection.Name)]
public sealed class NotificationsTests(BizFactory app)
{
    private const string NoteSaved = SampleService.SavedEvent;

    [DatabaseFact]
    public async Task Subscribers_and_assignees_are_told_once_with_a_link_to_the_record()
    {
        var company = await app.CreateCompanyAsync("Benachrichtigungen A " + NotificationKit.Tag());
        var berta = await app.ActorAsync(await app.CreatePersonAsync(company.Id, "staff"), company);
        var carl = await app.ActorAsync(await app.CreatePersonAsync(company.Id, "staff"), company);

        var subscribed = await app.NotificationsAsync(berta, n => n.SetSubscriptionsAsync([NoteSaved, "gibt.es.nicht"]));
        Assert.Equal([NoteSaved], subscribed);

        var note = await app.SaveNoteAsync(carl, "Reederei Möwe");
        var todo = await app.AsAsync(carl, sp => sp.GetRequiredService<ITodos>().CreateAsync(new TodoInput("Vertrag prüfen", AssigneePersonId: berta.PersonId)));
        await app.DispatchAsync();

        // a change of the point later tells nobody again; a second round of the dispatcher neither
        await app.AsAsync(carl, sp => sp.GetRequiredService<ITodos>().UpdateAsync(todo.Id, new TodoInput("Vertrag prüfen (eilig)", AssigneePersonId: berta.PersonId), todo.Revision));
        await app.DispatchAsync();
        await app.DispatchAsync();

        var mine = (await app.NotificationsAsync(berta, n => n.ListAsync(new NotificationQuery()))).Items;
        Assert.Equal(2, mine.Count);
        var aboutNote = Assert.Single(mine, n => n.Reason == NotificationReasons.Subscription);
        Assert.Equal(new RecordRef(SampleService.RecordType, note.Id), aboutNote.Record);
        Assert.Equal("Reederei Möwe", aboutNote.Body);
        Assert.Equal("Eine Notiz wurde gespeichert", aboutNote.Title);
        Assert.Equal(ModuleIds.Sample, aboutNote.Module);
        var aboutTodo = Assert.Single(mine, n => n.Reason == NotificationReasons.Assigned);
        Assert.Equal("Dir wurde eine Aufgabe zugewiesen", aboutTodo.Title);
        Assert.Equal(new RecordRef(TodoService.RecordType, todo.Id), aboutTodo.Record);
        Assert.Equal("Vertrag prüfen", aboutTodo.Body);

        // in English for a person who reads English
        var english = (await app.NotificationsAsync(berta with { Language = "en" }, n => n.ListAsync(new NotificationQuery()))).Items;
        Assert.Contains(english, n => n.Title == "A note was saved");

        var unread = await app.NotificationsAsync(berta, async n =>
        {
            Assert.NotNull(await n.ReadAsync(aboutNote.Id));
            return await n.UnreadCountAsync();
        });
        Assert.Equal(1, unread);
        Assert.Equal(1, (await app.NotificationsAsync(berta, n => n.ListAsync(new NotificationQuery(UnreadOnly: true)))).Matching);
    }

    [DatabaseFact]
    public async Task Nobody_is_told_about_what_they_did_themselves_nor_about_another_persons_messages()
    {
        var company = await app.CreateCompanyAsync("Benachrichtigungen B " + NotificationKit.Tag());
        var carl = await app.ActorAsync(await app.CreatePersonAsync(company.Id, "staff"), company);
        var dora = await app.ActorAsync(await app.CreatePersonAsync(company.Id, "staff"), company);
        await app.NotificationsAsync(carl, n => n.SetSubscriptionsAsync([NoteSaved]));

        // Carl saves the note himself: no message for him
        await app.SaveNoteAsync(carl, "Selbst angelegt");
        await app.DispatchAsync();
        Assert.Equal(0, await app.NotificationsAsync(carl, n => n.UnreadCountAsync()));

        // a message of somebody else can neither be seen nor read
        var foreign = await app.AsAsync(TestActors.System(company.Id), async sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>();
            var n = new Notification { AccountId = dora.PersonId!.Value, TitleKey = "todos.Event.Created", Reason = NotificationReasons.Subscription, EventType = "x.y.z", Module = "kernel", EventId = Guid.NewGuid() };
            db.Add(n);
            await db.SaveChangesAsync();
            return n.AppId;
        });
        Assert.Null(await app.NotificationsAsync(carl, n => n.ReadAsync(foreign)));
        Assert.Empty((await app.NotificationsAsync(carl, n => n.ListAsync(new NotificationQuery()))).Items);
        Assert.Equal(1, await app.NotificationsAsync(dora, n => n.UnreadCountAsync()));
    }

    [DatabaseFact]
    public async Task A_key_belongs_to_no_person()
    {
        var company = await app.CreateCompanyAsync("Benachrichtigungen C " + NotificationKit.Tag());
        var created = await app.AsAsync(TestActors.Admin(company.Id), sp => MatBiz.Tests.Rights.RightsKit.Keys(sp).CreateAsync(new ApiKeyInput("Shop", [])));
        var program = app.Bearer(created.Secret);

        using var list = await program.GetAsync(new Uri(ClientKit.Api + "notifications", UriKind.Relative));
        await list.ProblemAsync(HttpStatusCode.UnprocessableEntity, "no_person");
        using var all = await program.PostAsync(new Uri(ClientKit.Api + "notifications/read-all", UriKind.Relative), null);
        await all.ProblemAsync(HttpStatusCode.UnprocessableEntity, "no_person");
        var subscriptions = await program.JsonAsync(ClientKit.Api + "notifications/subscriptions");
        Assert.Equal(0, subscriptions.GetArrayLength());
    }

    [DatabaseFact]
    public async Task An_event_delivered_twice_tells_nobody_twice()
    {
        var company = await app.CreateCompanyAsync("Benachrichtigungen D " + NotificationKit.Tag());
        var berta = await app.ActorAsync(await app.CreatePersonAsync(company.Id, "staff"), company);
        var carl = await app.ActorAsync(await app.CreatePersonAsync(company.Id, "staff"), company);
        await app.NotificationsAsync(berta, n => n.SetSubscriptionsAsync([NoteSaved]));

        // the same envelope twice, as a delivery that is retried after the handler ran (at least once)
        var note = Guid.CreateVersion7();
        var envelope = new EventEnvelope(
            Guid.CreateVersion7(), NoteSaved, 1, app.Clock.GetUtcNow().UtcDateTime, company.AppId, null, ModuleIds.Sample, null,
            JsonSerializer.SerializeToElement(new { id = note, title = "Zweimal" }));
        for (var i = 0; i < 2; i++)
        {
            await app.AsAsync(BizActor.System(company.Id) with { PersonId = carl.PersonId }, sp => sp.GetRequiredService<NotificationDispatcher>().HandleAsync(envelope, CancellationToken.None));
        }

        var mine = (await app.NotificationsAsync(berta, n => n.ListAsync(new NotificationQuery()))).Items;
        var told = Assert.Single(mine);
        Assert.Equal(envelope.Id, await app.AsAsync(TestActors.System(company.Id), sp =>
            sp.GetRequiredService<KernelDbContext>().Set<Notification>().Where(n => n.AppId == told.Id).Select(n => n.EventId).SingleAsync()));
    }

    [DatabaseFact]
    public async Task Events_of_a_module_that_is_off_tell_nobody()
    {
        var company = await app.CreateCompanyAsync("Benachrichtigungen E " + NotificationKit.Tag());
        var admin = TestActors.Admin(company.Id);
        var berta = await app.ActorAsync(await app.CreatePersonAsync(company.Id, "staff"), company);
        var carl = await app.ActorAsync(await app.CreatePersonAsync(company.Id, "staff"), company);
        await app.NotificationsAsync(berta, n => n.SetSubscriptionsAsync([NoteSaved]));

        await app.SaveNoteAsync(carl, "Vor dem Ausschalten");
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Sample));
        try
        {
            await app.DispatchAsync();
            Assert.Equal(0, await app.NotificationsAsync(berta, n => n.UnreadCountAsync()));

            // nor can it be subscribed while it is off
            Assert.DoesNotContain(await app.NotificationsAsync(berta, n => n.SubscribableAsync()), e => e.Module == ModuleIds.Sample);
        }
        finally
        {
            await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Sample, withRequirements: true));
        }

        // on again: the subscription holds
        await app.SaveNoteAsync(carl, "Nach dem Einschalten");
        await app.DispatchAsync();
        Assert.Equal(1, await app.NotificationsAsync(berta, n => n.UnreadCountAsync()));
    }

    [DatabaseFact]
    public async Task Only_events_of_modules_the_person_may_read_can_be_subscribed()
    {
        var company = await app.CreateCompanyAsync("Benachrichtigungen F " + NotificationKit.Tag());
        await app.CreateBareRoleAsync(company);
        var emil = await app.ActorAsync(await app.CreatePersonAsync(company.Id, NotificationKit.BareRole), company);
        var berta = await app.ActorAsync(await app.CreatePersonAsync(company.Id, "viewer"), company);
        var carl = await app.ActorAsync(await app.CreatePersonAsync(company.Id, "staff"), company);

        var forEmil = await app.NotificationsAsync(emil, n => n.SubscribableAsync());
        Assert.DoesNotContain(forEmil, e => e.Module == ModuleIds.Sample);
        Assert.DoesNotContain(forEmil, e => e.Module == "kernel");
        Assert.Empty(await app.NotificationsAsync(emil, n => n.SetSubscriptionsAsync([NoteSaved])));

        var forBerta = await app.NotificationsAsync(berta, n => n.SubscribableAsync());
        var saved = Assert.Single(forBerta, e => e.Type == NoteSaved);
        Assert.Equal(("Eine Notiz wurde gespeichert.", "Beispielmodul", false), (saved.Description, saved.ModuleName, saved.Subscribed));
        await app.NotificationsAsync(berta, n => n.SetSubscriptionsAsync([NoteSaved]));
        Assert.True(Assert.Single(await app.NotificationsAsync(berta, n => n.SubscribableAsync()), e => e.Type == NoteSaved).Subscribed);

        // a subscription that is there although the rights say no (the role lost them later) tells nobody
        await app.AsAsync(TestActors.System(company.Id), async sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>();
            db.Add(new NotificationSubscription { AccountId = emil.PersonId!.Value, EventType = NoteSaved });
            await db.SaveChangesAsync();
        });
        await app.SaveNoteAsync(carl, "Nur für Lesende");
        await app.DispatchAsync();
        Assert.Equal(0, await app.NotificationsAsync(emil, n => n.UnreadCountAsync()));
        Assert.Equal(1, await app.NotificationsAsync(berta, n => n.UnreadCountAsync()));
    }

    [DatabaseFact]
    public async Task Read_notifications_older_than_the_limit_are_removed()
    {
        // an app of its own: the test moves the clock by a month
        await using var own = new BizFactory();
        var company = await own.CreateCompanyAsync("Benachrichtigungen G " + NotificationKit.Tag());
        var berta = await own.ActorAsync(await own.CreatePersonAsync(company.Id, "staff"), company);
        var carl = await own.ActorAsync(await own.CreatePersonAsync(company.Id, "staff"), company);
        await own.NotificationsAsync(berta, n => n.SetSubscriptionsAsync([NoteSaved]));
        Assert.Equal(NotificationOptions.DefaultKeepDays, own.Services.GetRequiredService<NotificationOptions>().KeepDays);

        await own.SaveNoteAsync(carl, "Alt und gelesen");
        await own.SaveNoteAsync(carl, "Alt und ungelesen");
        await own.DispatchAsync();
        var first = (await own.NotificationsAsync(berta, n => n.ListAsync(new NotificationQuery()))).Items;
        await own.NotificationsAsync(berta, n => n.ReadAsync(Assert.Single(first, x => x.Body == "Alt und gelesen").Id));

        // 29 days later the read one is still there; 31 days later the next notification removes it, the unread one stays
        own.Clock.Advance(TimeSpan.FromDays(29));
        await own.SaveNoteAsync(carl, "Nach 29 Tagen");
        await own.DispatchAsync();
        Assert.Equal(3, (await own.NotificationsAsync(berta, n => n.ListAsync(new NotificationQuery()))).Total);

        own.Clock.Advance(TimeSpan.FromDays(2));
        await own.SaveNoteAsync(carl, "Nach 31 Tagen");
        await own.DispatchAsync();
        var bodies = (await own.NotificationsAsync(berta, n => n.ListAsync(new NotificationQuery()))).Items.Select(n => n.Body).Order().ToList();
        Assert.Equal(["Alt und ungelesen", "Nach 29 Tagen", "Nach 31 Tagen"], bodies);
    }

    [DatabaseFact]
    public async Task A_subscriber_is_told_only_about_tasks_they_see()
    {
        var company = await app.CreateCompanyAsync("Benachrichtigungen H " + NotificationKit.Tag());
        var maria = await app.ActorAsync(await app.CreatePersonAsync(company.Id, "manager"), company);
        var carl = await app.ActorAsync(await app.CreatePersonAsync(company.Id, "staff"), company);
        Assert.Equal([TodoEvents.Created], await app.NotificationsAsync(maria, n => n.SetSubscriptionsAsync([TodoEvents.Created])));

        // Carl's own task is his: Maria does not see it and is not told; one given to her she sees
        await app.AsAsync(carl, sp => sp.GetRequiredService<ITodos>().CreateAsync(new TodoInput("Nur für Carl")));
        var given = await app.AsAsync(carl, sp => sp.GetRequiredService<ITodos>().CreateAsync(new TodoInput("Für Maria", AssigneePersonId: maria.PersonId)));
        await app.DispatchAsync();

        var told = Assert.Single((await app.NotificationsAsync(maria, n => n.ListAsync(new NotificationQuery()))).Items);
        Assert.Equal((new RecordRef(TodoService.RecordType, given.Id), NotificationReasons.Assigned), (told.Record, told.Reason));
    }

    [Fact]
    public void The_options_read_their_section_and_stay_within_a_year()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Notifications:KeepDays"] = "400" })
            .Build();
        var options = NotificationOptions.From(configuration);
        Assert.Equal((400, 365), (options.KeepDays, options.KeepDaysClamped));
        Assert.Equal(30, NotificationOptions.From(new ConfigurationBuilder().Build()).KeepDays);
        Assert.Equal(1, new NotificationOptions { KeepDays = 0 }.KeepDaysClamped);
    }
}
