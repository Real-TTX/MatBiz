using MatBiz.Modules.Hr.Data;
using MatBiz.Modules.Hr.Services;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Hr.Api;

public sealed record EmployeeDto(long Id, string PersonnelNumber, string FirstName, string LastName, long? UserId, string? Email, string? Position, string? Department,
    DateOnly? EntryDate, DateOnly? ExitDate, decimal WeeklyHours, int VacationDays)
{
    public static EmployeeDto Of(Employee e) => new(e.Id, e.PersonnelNumber, e.FirstName, e.LastName, e.UserId, e.Email, e.Position, e.Department, e.EntryDate, e.ExitDate, e.WeeklyHours, e.VacationDays);
}

public sealed record AbsenceDto(long Id, long EmployeeId, string Employee, AbsenceKind Kind, DateOnly FromDate, DateOnly ToDate, decimal Days, AbsenceStatus Status, string? Note);

/// <summary>The REST API of HR (below <c>/api/v1/hr</c>): employees, their year, absences.</summary>
public static class HrApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/employees", async (HrService hr, CancellationToken ct) => TypedResults.Ok((await hr.Employees().OrderBy(e => e.LastName).ToListAsync(ct)).Select(EmployeeDto.Of).ToList()))
            .RequirePermission(HrModule.Permissions.Read).WithName("hr.employees.list").WithSummary("Die Mitarbeiter.");

        api.MapPost("/employees", async Task<Results<Created<EmployeeDto>, ValidationProblem>> (EmployeeInput input, HrService hr, CancellationToken ct) =>
            {
                var (employee, errors) = await hr.SaveAsync(null, input, ct);
                return employee is not null ? TypedResults.Created($"/api/v1/hr/employees/{employee.Id}", EmployeeDto.Of(employee)) : Invalid(errors);
            })
            .RequirePermission(HrModule.Permissions.Manage).WithName("hr.employees.create").WithSummary("Einen Mitarbeiter anlegen.");

        api.MapGet("/employees/{id:long}/years/{year:int}", async Task<Results<Ok<EmployeeYear>, ProblemHttpResult>> (long id, int year, HrService hr, CancellationToken ct)
                => await hr.FindAsync(id, ct) is { } e ? TypedResults.Ok(await hr.YearAsync(e, year, ct)) : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Den Mitarbeiter gibt es nicht."))
            .RequirePermission(HrModule.Permissions.Read).WithName("hr.years.get").WithSummary("Urlaub und Stunden eines Mitarbeiters in einem Jahr.");

        api.MapGet("/absences", async (HrService hr, AbsenceStatus? status, CancellationToken ct) =>
            {
                var query = hr.Absences();
                if (status is { } s)
                {
                    query = query.Where(a => a.Status == s);
                }

                return TypedResults.Ok((await query.OrderBy(a => a.FromDate).ToListAsync(ct))
                    .Select(a => new AbsenceDto(a.Id, a.EmployeeId, a.Employee!.FullName, a.Kind, a.FromDate, a.ToDate, a.Days, a.Status, a.Note)).ToList());
            })
            .RequirePermission(HrModule.Permissions.Read).WithName("hr.absences.list").WithSummary("Abwesenheiten (status).");
    }

    private static ValidationProblem Invalid(IReadOnlyDictionary<string, string> errors)
        => TypedResults.ValidationProblem(errors.ToDictionary(e => e.Key.Length == 0 ? e.Key : char.ToLowerInvariant(e.Key[0]) + e.Key[1..], e => new[] { e.Value }),
            title: "Die Eingaben sind nicht gültig.");
}
