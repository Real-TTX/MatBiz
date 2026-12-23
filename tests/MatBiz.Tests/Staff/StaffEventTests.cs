using MatBiz.Contracts.Events;
using MatBiz.Contracts.Staff;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Notifications;
using MatBiz.Kernel.Todos;
using MatBiz.Staff;
using MatBiz.Staff.Business;
using MatBiz.Tests.Notifications;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Personnel.StaffKit;

namespace MatBiz.Tests.Personnel;

/// <summary>
/// The events of absences carry who, when, how many days and the status – never the kind or the note; a request becomes a point of "Zu erledigen"
/// for the approvers, the decision a notification of the person (K-17).
/// </summary>
[Collection(AppCollection.Name)]
public sealed class StaffEventTests(BizFactory app)
{
    [DatabaseFact]
    public async Task Events_carry_no_reason()
    {
        var company = await app.CompanyAsync("Personal Ereignisse");
        var (person, actor) = await app.PersonAsync(company);
        var employee = await app.EmployeeAsync(company, "Ereignis", person.PersonId);
        var monday = new DateOnly(2026, 11, 2);

        var vacation = await app.AsAsync(actor, sp => sp.GetRequiredService<AbsenceService>().RequestAsync(
            null, new AbsenceInput { Kind = AbsenceKind.Vacation, FromDate = monday, ToDate = monday.AddDays(1), Note = "Hochzeit" }));
        var sick = await app.AsAsync(actor, sp => sp.GetRequiredService<AbsenceService>().RequestAsync(
            null, new AbsenceInput { Kind = AbsenceKind.Sick, FromDate = monday.AddDays(7), ToDate = monday.AddDays(7), Note = "Migraene" }));
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<AbsenceService>().DecideAsync(vacation.Id, approve: false, "Inventur"));

        var events = (await EventsAsync(app, company.Id)).Where(e => e.Type.StartsWith("staff.absence.", StringComparison.Ordinal)).ToList();
        Assert.Equal([StaffModule.AbsenceRequestedEvent, StaffModule.AbsenceDecidedEvent, StaffModule.AbsenceDecidedEvent], events.Select(e => e.Type));
        foreach (var (_, payload) in events)
        {
            var names = payload.EnumerateObject().Select(p => p.Name).ToHashSet();
            Assert.Equal(["id", "employeeId", "name", "personId", "fromDate", "toDate", "days", "status"], names);
            Assert.Equal(employee.Id, payload.GetProperty("employeeId").GetGuid());
            Assert.Equal(person.PersonId, payload.GetProperty("personId").GetInt64());
            var raw = payload.GetRawText();
            Assert.DoesNotContain("Sick", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("Vacation", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("Hochzeit", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("Migraene", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("Inventur", raw, StringComparison.Ordinal);
        }

        Assert.Equal(("2026-11-02", "2026-11-03", 2m, "Requested"), (events[0].Payload.GetProperty("fromDate").GetString(), events[0].Payload.GetProperty("toDate").GetString(), events[0].Payload.GetProperty("days").GetDecimal(), events[0].Payload.GetProperty("status").GetString()));
        Assert.Equal((sick.Id, "Approved"), (events[1].Payload.GetProperty("id").GetGuid(), events[1].Payload.GetProperty("status").GetString()));
        Assert.Equal((vacation.Id, "Rejected"), (events[2].Payload.GetProperty("id").GetGuid(), events[2].Payload.GetProperty("status").GetString()));
    }

    [DatabaseFact]
    public async Task A_request_waits_with_the_approvers_and_the_decision_reaches_the_person()
    {
        var company = await app.CompanyAsync("Personal Hinweise");
        var (person, actor) = await app.PersonAsync(company);
        var (boss, bossActor) = await app.PersonAsync(company, "manager");
        await app.EmployeeAsync(company, "Hinweis", person.PersonId);
        var monday = new DateOnly(2026, 11, 2);

        var request = await app.AsAsync(actor, sp => sp.GetRequiredService<AbsenceService>().RequestAsync(
            null, new AbsenceInput { Kind = AbsenceKind.Vacation, FromDate = monday, ToDate = monday }));
        await app.DispatchAsync();

        var key = StaffAbsenceHandler.RequestKey(request.Id);
        var waiting = await app.AsAsync(bossActor, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery(TodoState.Open)));
        var point = Assert.Single(waiting.Items, t => t.Key == key);
        Assert.DoesNotContain("Urlaub", point.Title, StringComparison.Ordinal);

        // who only decides requests gets it too, without the right to read absences: the point is their way to the request
        var approver = TestActors.Person(company.Id, StaffModule.Approve) with { PersonId = 999_021 };
        var decides = await app.AsAsync(approver, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery(TodoState.Open)));
        Assert.Single(decides.Items, t => t.Key == key);
        var theirs = await app.AsAsync(actor, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery(TodoState.Open)));
        Assert.DoesNotContain(theirs.Items, t => t.Key == key);

        await app.AsAsync(bossActor, sp => sp.GetRequiredService<AbsenceService>().DecideAsync(request.Id, approve: true));
        await app.DispatchAsync();

        var after = await app.AsAsync(bossActor, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery(TodoState.Open)));
        Assert.DoesNotContain(after.Items, t => t.Key == key);
        var told = await app.NotificationsAsync(actor, n => n.ListAsync(new Contracts.Notifications.NotificationQuery()));
        var notification = Assert.Single(told.Items);
        Assert.Contains("02.11.2026", notification.Body ?? notification.Title, StringComparison.Ordinal);
        Assert.Empty((await app.NotificationsAsync(bossActor, n => n.ListAsync(new Contracts.Notifications.NotificationQuery()))).Items);
        _ = boss;
    }

    [DatabaseFact]
    public async Task A_late_request_event_raises_no_point()
    {
        var company = await app.CompanyAsync("Personal Reihenfolge");
        var (person, actor) = await app.PersonAsync(company);
        await app.EmployeeAsync(company, "Reihenfolge", person.PersonId);
        var monday = new DateOnly(2026, 11, 2);
        var request = await app.AsAsync(actor, sp => sp.GetRequiredService<AbsenceService>().RequestAsync(
            null, new AbsenceInput { Kind = AbsenceKind.Vacation, FromDate = monday, ToDate = monday }));
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<AbsenceService>().DecideAsync(request.Id, approve: true));

        // the delivery of the request failed and is tried again after the one of the decision
        var events = (await EventsAsync(app, company.Id)).Where(e => e.Type.StartsWith("staff.absence.", StringComparison.Ordinal)).ToList();
        Assert.Equal([StaffModule.AbsenceRequestedEvent, StaffModule.AbsenceDecidedEvent], events.Select(e => e.Type));
        foreach (var (type, payload) in Enumerable.Reverse(events))
        {
            await app.AsAsync(TestActors.System(company.Id), async sp =>
            {
                var handler = new StaffAbsenceHandler(sp.GetRequiredService<ITodoSink>(), sp.GetRequiredService<AbsenceService>());
                await handler.HandleAsync(new EventEnvelope(Guid.CreateVersion7(), type, 1, app.Clock.GetUtcNow().UtcDateTime, null, null, "staff", null, payload), default);
                return true;
            });
        }

        var open = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery(TodoState.Open)));
        Assert.DoesNotContain(open.Items, t => t.Key == StaffAbsenceHandler.RequestKey(request.Id));
    }
}
