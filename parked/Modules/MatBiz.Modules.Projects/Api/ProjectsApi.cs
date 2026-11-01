using MatBiz.Modules.Projects.Data;
using MatBiz.Modules.Projects.Services;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Projects.Api;

public sealed record ProjectDto(long Id, string Number, string Name, ProjectStatus Status, long? CustomerId, string? CustomerName, long? ManagerUserId,
    DateOnly? StartDate, DateOnly? EndDate, decimal? BudgetHours, decimal? BudgetAmount, decimal? HourlyRate, decimal BookedHours, decimal? UsedPercent,
    System.Text.Json.JsonElement? CustomFields = null)
{
    public static ProjectDto Of(Project p)
    {
        var progress = ProjectService.ProgressOf(p);
        return new(p.Id, p.Number, p.Name, p.Status, p.CustomerId, p.CustomerName, p.ManagerUserId, p.StartDate, p.EndDate, p.BudgetHours, p.BudgetAmount, p.HourlyRate,
            progress.BookedHours, progress.Used, MatBiz.Sdk.Contracts.CustomFieldPost.Element(p.CustomValues));
    }
}

/// <summary>The REST API of projects (below <c>/api/v1/projects</c>): projects and booking hours.</summary>
public static class ProjectsApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/projects", async (ProjectService s, ProjectStatus? status, CancellationToken ct) =>
            {
                var query = s.Query().Include(p => p.TimeEntries).Include(p => p.Milestones).AsQueryable();
                if (status is { } st)
                {
                    query = query.Where(p => p.Status == st);
                }

                return TypedResults.Ok((await query.OrderBy(p => p.Number).ToListAsync(ct)).Select(ProjectDto.Of).ToList());
            })
            .RequirePermission(ProjectsModule.Permissions.Read).WithName("projects.projects.list").WithSummary("Die Projekte mit gebuchten Stunden (status).");

        api.MapPost("/projects", async Task<Results<Created<ProjectDto>, ValidationProblem>> (ProjectInput input, ProjectService s, CancellationToken ct) =>
            {
                var result = await s.SaveAsync(null, input, ct);
                return result.Succeeded ? TypedResults.Created($"/api/v1/projects/projects/{result.Value!.Id}", ProjectDto.Of(result.Value)) : Invalid(result.Errors);
            })
            .RequirePermission(ProjectsModule.Permissions.Write).WithName("projects.projects.create").WithSummary("Ein Projekt anlegen.");

        api.MapPut("/projects/{id:long}", async Task<Results<Ok<ProjectDto>, ValidationProblem>> (long id, ProjectInput input, ProjectService s, CancellationToken ct) =>
            {
                var result = await s.SaveAsync(id, input, ct);
                return result.Succeeded ? TypedResults.Ok(ProjectDto.Of((await s.FindAsync(id, ct))!)) : Invalid(result.Errors);
            })
            .RequirePermission(ProjectsModule.Permissions.Write).WithName("projects.projects.update").WithSummary("Ein Projekt ändern (alle Felder).");

        api.MapPost("/times", async Task<Results<Ok<ProjectDto>, ValidationProblem>> (TimeInput input, ProjectService s, CancellationToken ct) =>
            {
                var result = await s.BookAsync(input, ct);
                return result.Succeeded ? TypedResults.Ok(ProjectDto.Of((await s.FindAsync(input.ProjectId, ct))!)) : Invalid(result.Errors);
            })
            .RequirePermission(ProjectsModule.Permissions.Book).WithName("projects.times.create").WithSummary("Eigene Stunden auf ein Projekt buchen.");
    }

    private static ValidationProblem Invalid(IReadOnlyDictionary<string, string> errors)
        => TypedResults.ValidationProblem(errors.ToDictionary(e => e.Key.Length == 0 ? e.Key : char.ToLowerInvariant(e.Key[0]) + e.Key[1..], e => new[] { e.Value }),
            title: "Die Eingaben sind nicht gültig.");
}
