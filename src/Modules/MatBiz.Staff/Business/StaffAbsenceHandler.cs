using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Staff;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Todos;

namespace MatBiz.Staff.Business;

/// <summary>
/// The module's hints (K-17), from its own events as the system of the company: a new request becomes a point of "Zu erledigen" for everybody
/// with <see cref="StaffModule.Approve"/>; the decision resolves it and tells the person through a point given to them (the notification
/// <c>assigned</c> of K-17, the kernel's one way to tell one person), which is resolved at once. The texts name who and when, never the kind.
/// Delivered at least once and not always in order: a point has a stable key, a second delivery changes nothing, and a request that is decided by
/// the time its event comes raises none.
/// </summary>
internal sealed class StaffAbsenceHandler(ITodoSink todos, AbsenceService absences) : IEventHandler
{
    /// <summary>The kind of the point of a request.</summary>
    public const string RequestKind = "absence.request";

    /// <summary>The kind of the point of a decision.</summary>
    public const string DecisionKind = "absence.decided";

    /// <summary>The key of the point of a request.</summary>
    public static string RequestKey(Guid absence) => "staff.absence.request:" + absence.ToString("D");

    /// <summary>The key of the point that tells the person about a decision.</summary>
    public static string DecisionKey(Guid absence) => "staff.absence.decided:" + absence.ToString("D");

    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var payload = envelope.Data.Deserialize<AbsenceEvent>(BizJson.Options);
        if (payload is null)
        {
            return;
        }

        string[] args = [payload.Name, Day(payload.FromDate), Day(payload.ToDate), payload.Days.ToString("0.#", CultureInfo.GetCultureInfo("de-DE"))];
        var record = new RecordRef(StaffModule.AbsenceType, payload.Id);
        if (envelope.Type == StaffModule.AbsenceRequestedEvent)
        {
            if (payload.Status != AbsenceStatus.Requested || await absences.StatusOfAsync(payload.Id, ct) != AbsenceStatus.Requested)
            {
                return;
            }

            await todos.RaiseAsync(
                new TodoSignal(RequestKey(payload.Id), ModuleIds.Staff, RequestKind, "staff.Todo.Request")
                {
                    Args = args,
                    Record = record,
                    ActionKey = "staff.Todo.Decide",
                    ActionHref = "/staff/Absences/Edit?id=" + payload.Id.ToString("D"),
                    Icon = "calendar",
                    Severity = TodoSeverity.Warn,
                    DueDate = payload.FromDate,
                    Permission = StaffModule.Approve,
                },
                ct);
            return;
        }

        if (envelope.Type != StaffModule.AbsenceDecidedEvent)
        {
            return;
        }

        await todos.ResolveAsync(RequestKey(payload.Id), ct);

        // the person hears of a decision someone else made: not of sick leave they reported, not of a withdrawal
        if (payload.PersonId is not { } person || payload.Status is not (AbsenceStatus.Approved or AbsenceStatus.Rejected)
            || await absences.DecidedByAsync(payload.Id, ct) is not { } decider || decider == person)
        {
            return;
        }

        var key = DecisionKey(payload.Id);
        await todos.RaiseAsync(
            new TodoSignal(key, ModuleIds.Staff, DecisionKind, payload.Status == AbsenceStatus.Approved ? "staff.Todo.Approved" : "staff.Todo.Rejected")
            {
                Args = args,
                Record = record,
                ActionKey = "staff.Todo.Open",
                ActionHref = "/staff",
                Icon = "calendar",
                Permission = StaffModule.Read,
                AssigneePersonId = person,
            },
            ct);
        await todos.ResolveAsync(key, ct);
    }

    private static string Day(DateOnly day) => day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
}
