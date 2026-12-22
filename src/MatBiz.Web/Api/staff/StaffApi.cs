using System.Globalization;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Staff;
using MatBiz.Kernel.Texts;
using MatBiz.Staff;
using MatBiz.Staff.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Staff;

/// <summary>
/// The API of the module "Personal" under <c>/api/apps/v1/staff</c> (E-13): the same services as the pages. What one may see is decided by the
/// services (one's own with <c>staff.self</c>, everybody's with <c>staff.read</c>): somebody else's data answer <c>403</c>. Clocking needs a
/// person: a key of another program gets <c>422 no_person</c>. A change with an old <c>revision</c> is <c>409 conflict</c> with <c>current</c>.
/// </summary>
public sealed class StaffApi : IModuleApi
{
    public string ModuleId => ModuleIds.Staff;

    /// <summary>
    /// Maps <c>GET me</c>, <c>GET clock</c>, <c>POST clock/in</c>, <c>POST clock/out</c> (<c>{"breakMinutes": n}</c>), <c>GET</c>/<c>POST employees</c>,
    /// <c>GET</c>/<c>PUT</c>/<c>DELETE employees/{id}</c>, <c>GET employees/{id}/years/{year}</c>, <c>GET years/{year}</c>,
    /// <c>GET</c>/<c>POST employees/{id}/sessions</c> (<c>?from=&amp;to=</c>), <c>POST sessions</c> (one's own), <c>GET</c>/<c>PUT</c>/<c>DELETE sessions/{id}</c>,
    /// <c>GET</c>/<c>POST absences</c>, <c>GET absences/{id}</c>, <c>POST absences/{id}/decide</c>, <c>POST absences/{id}/withdraw</c>,
    /// <c>GET calendar/{year}/{month}</c>, <c>GET</c>/<c>POST holidays</c> (<c>?year=</c>), <c>DELETE holidays/{id}</c>, <c>POST holidays/copy</c>.
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);

        // ------------------------------------------------------------------------------------------------- me and the clock
        module.MapGet("/me", async (EmployeeService employees, WorkTimeService times, CancellationToken ct) =>
        {
            var today = await employees.TodayAsync(ct);
            var me = await employees.MeAsync(ct);
            var state = await times.StateAsync(ct);
            var year = me is null ? null : await employees.YearAsync(me.Id, today.Year, ct);
            return Results.Ok(new StaffMeDto(me, state, year));
        }).RequireRight(StaffModule.Self).Produces<StaffMeDto>();

        module.MapGet("/clock", async (WorkTimeService times, CancellationToken ct) => Results.Ok(await times.StateAsync(ct)))
            .RequireRight(StaffModule.Self).Produces<ClockStateDto>();

        module.MapPost("/clock/in", async (WorkTimeService times, CancellationToken ct) => Results.Ok(await times.ClockInAsync(ct)))
            .RequireRight(StaffModule.Self).Produces<ClockStateDto>();

        module.MapPost("/clock/out", async ([FromBody] ClockOutInput? input, WorkTimeService times, CancellationToken ct) =>
            Results.Ok(await times.ClockOutAsync(input?.BreakMinutes, ct)))
            .RequireRight(StaffModule.Self).Produces<WorkSessionDto>();

        // ------------------------------------------------------------------------------------------------- employees
        module.MapGet("/employees", async (HttpRequest request, EmployeeService employees, CancellationToken ct) =>
        {
            var definition = await employees.ListDefinitionAsync(ct);
            return Results.Ok(await employees.ListAsync(ListRequests.Read(request, definition, pageSize: true), ct));
        }).RequireRight(StaffModule.Read);

        module.MapGet("/employees/{id:guid}", async (Guid id, EmployeeService employees, CancellationToken ct) =>
            await employees.FindAsync(id, ct) is { } employee ? Results.Ok(employee) : EmployeeNotFound())
            .Produces<EmployeeDto>();

        module.MapPost("/employees", (EmployeeInput input, EmployeeService employees, CancellationToken ct) =>
            ApiRevision.CreateAsync(
                input.Id,
                existing => employees.FindAsync(existing, ct),
                () => employees.CreateAsync(input, ct: ct),
                e => $"staff/employees/{e.Id}"))
            .RequireRight(StaffModule.Manage).Produces<EmployeeDto>(StatusCodes.Status201Created);

        module.MapPut("/employees/{id:guid}", (Guid id, EmployeeInput input, EmployeeService employees, CancellationToken ct) =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await employees.SaveAsync(id, input, input.Revision, ct: ct)), () => employees.FindAsync(id, ct)))
            .RequireRight(StaffModule.Manage).Produces<EmployeeDto>();

        module.MapDelete("/employees/{id:guid}", (Guid id, [FromBody] StaffRevisionInput? input, EmployeeService employees, CancellationToken ct) =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await employees.DeleteAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => employees.FindAsync(id, ct)))
            .RequireRight(StaffModule.Manage);

        module.MapGet("/employees/{id:guid}/years/{year:int}", async (Guid id, int year, EmployeeService employees, CancellationToken ct) =>
            Results.Ok(await employees.YearAsync(id, year, ct)))
            .Produces<YearSummaryDto>();

        module.MapGet("/years/{year:int}", async (int year, EmployeeService employees, CancellationToken ct) => Results.Ok(await employees.YearsAsync(year, ct)))
            .RequireRight(StaffModule.Read).Produces<IReadOnlyList<YearSummaryDto>>();

        // ------------------------------------------------------------------------------------------------- working time
        module.MapGet("/employees/{id:guid}/sessions", async (Guid id, DateOnly? from, DateOnly? to, WorkTimeService times, EmployeeService employees, CancellationToken ct) =>
        {
            var last = to ?? await employees.TodayAsync(ct);
            return Results.Ok(await times.SessionsAsync(id, from ?? last.AddDays(-30), last, ct));
        }).Produces<IReadOnlyList<WorkSessionDto>>();

        module.MapPost("/employees/{id:guid}/sessions", (Guid id, WorkSessionInput input, WorkTimeService times, CancellationToken ct) =>
            ApiRevision.CreateAsync(
                input.Id,
                existing => times.GetAsync(existing, ct),
                () => times.AddSessionAsync(input with { EmployeeId = id }, ct),
                s => $"staff/sessions/{s.Id}"))
            .Produces<WorkSessionDto>(StatusCodes.Status201Created);

        module.MapPost("/sessions", (WorkSessionInput input, WorkTimeService times, CancellationToken ct) =>
            ApiRevision.CreateAsync(
                input.Id,
                existing => times.GetAsync(existing, ct),
                () => times.AddSessionAsync(input, ct),
                s => $"staff/sessions/{s.Id}"))
            .RequireRight(StaffModule.Self).Produces<WorkSessionDto>(StatusCodes.Status201Created);

        module.MapGet("/sessions/{id:guid}", async (Guid id, WorkTimeService times, CancellationToken ct) =>
            await times.GetAsync(id, ct) is { } session ? Results.Ok(session) : SessionNotFound())
            .Produces<WorkSessionDto>();

        module.MapPut("/sessions/{id:guid}", (Guid id, WorkSessionInput input, WorkTimeService times, CancellationToken ct) =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await times.UpdateSessionAsync(id, input, input.Revision, ct)), () => times.GetAsync(id, ct)))
            .Produces<WorkSessionDto>();

        module.MapDelete("/sessions/{id:guid}", (Guid id, [FromBody] StaffRevisionInput? input, WorkTimeService times, CancellationToken ct) =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await times.RemoveSessionAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => times.GetAsync(id, ct)));

        // ------------------------------------------------------------------------------------------------- absences
        module.MapGet("/absences", async (HttpRequest request, AbsenceService absences, CancellationToken ct) =>
        {
            var definition = await absences.ListDefinitionAsync(ct);
            return Results.Ok(await absences.ListAsync(ListRequests.Read(request, definition, pageSize: true), ct));
        });

        module.MapGet("/absences/{id:guid}", async (Guid id, AbsenceService absences, CancellationToken ct) =>
            await absences.GetAsync(id, ct) is { } absence ? Results.Ok(absence) : AbsenceNotFound())
            .Produces<AbsenceDto>();

        module.MapPost("/absences", (AbsenceInput input, AbsenceService absences, CancellationToken ct) =>
            ApiRevision.CreateAsync(
                input.Id,
                existing => absences.GetAsync(existing, ct),
                () => absences.RequestAsync(input.EmployeeId, input, ct),
                a => $"staff/absences/{a.Id}"))
            .Produces<AbsenceDto>(StatusCodes.Status201Created);

        module.MapPost("/absences/{id:guid}/decide", async (Guid id, AbsenceDecisionInput input, AbsenceService absences, CancellationToken ct) =>
            Results.Ok(await absences.DecideAsync(id, input.Approve, input.Note, ct)))
            .RequireRight(StaffModule.Approve).Produces<AbsenceDto>();

        module.MapPost("/absences/{id:guid}/withdraw", async (Guid id, AbsenceService absences, CancellationToken ct) =>
            Results.Ok(await absences.WithdrawAsync(id, ct)))
            .Produces<AbsenceDto>();

        module.MapGet("/calendar/{year:int}/{month:int}", async (int year, int month, AbsenceService absences, CancellationToken ct) =>
            Results.Ok(await absences.CalendarAsync(year, month, ct)))
            .RequireRight(StaffModule.Read).Produces<AbsenceCalendarDto>();

        // ------------------------------------------------------------------------------------------------- holidays
        module.MapGet("/holidays", async (int? year, HolidayService holidays, EmployeeService employees, CancellationToken ct) =>
            Results.Ok(await holidays.ListAsync(year ?? (await employees.TodayAsync(ct)).Year, ct)))
            .Produces<IReadOnlyList<HolidayDto>>();

        module.MapPost("/holidays", async (HolidayInput input, HolidayService holidays, CancellationToken ct) =>
        {
            var existing = input.Id is { } id ? await holidays.GetAsync(id, ct) : null;
            var saved = await holidays.SaveAsync(input, ct);
            return existing is null ? Results.Created($"staff/holidays/{saved.Id}", saved) : Results.Ok(saved);
        }).RequireRight(StaffModule.Manage).Produces<HolidayDto>(StatusCodes.Status201Created);

        module.MapDelete("/holidays/{id:guid}", async (Guid id, HolidayService holidays, CancellationToken ct) =>
        {
            await holidays.RemoveAsync(id, ct);
            return Results.NoContent();
        }).RequireRight(StaffModule.Manage);

        module.MapPost("/holidays/copy", async (HolidayCopyInput input, HolidayService holidays, CancellationToken ct) =>
            Results.Ok(new HolidayCopyResultDto(await holidays.CopyYearAsync(input.From, input.To, ct))))
            .RequireRight(StaffModule.Manage).Produces<HolidayCopyResultDto>();
    }

    private static IResult EmployeeNotFound() => ApiProblems.Result(ApiCodes.NotFound, Text.T("staff.Error.EmployeeNotFound"));

    private static IResult SessionNotFound() => ApiProblems.Result(ApiCodes.NotFound, Text.T("staff.Error.SessionNotFound"));

    private static IResult AbsenceNotFound() => ApiProblems.Result(ApiCodes.NotFound, Text.T("staff.Error.AbsenceNotFound"));
}
