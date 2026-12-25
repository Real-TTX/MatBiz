using MatBiz.Contracts.Client;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Projects;
using MatBiz.Domain.Projects;
using MatBiz.Kernel.Texts;
using MatBiz.Projects;
using MatBiz.Projects.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Projects;

/// <summary>
/// The API of the module "Projekte und Zeiten" under <c>/api/apps/v1/projects</c> (E-05): the same services as the pages. A change with an old <c>revision</c> is
/// <c>409 conflict</c> with <c>current</c>. Money is <c>null</c> for who may neither write nor bill projects, and hours of others are not found without
/// <c>projects.write</c>.
/// </summary>
public sealed class ProjectsApi : IModuleApi
{
    public string ModuleId => ModuleIds.Projects;

    /// <summary>
    /// Maps <c>GET</c>/<c>POST projects</c>, <c>GET</c>/<c>PUT</c>/<c>DELETE projects/{id}</c>, the milestones and the billing of a project, <c>GET</c>/<c>POST times</c>,
    /// <c>GET</c>/<c>PUT</c>/<c>DELETE times/{id}</c>, <c>GET times/week</c>, <c>GET times/projects</c> (those hours can be booked on) and the stopwatch <c>timer</c>.
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        MapProjects(module.MapGroup("/projects"));
        MapBilling(module.MapGroup("/projects/{id:guid}"));
        MapTimes(module.MapGroup("/times"));
        MapTimer(module.MapGroup("/timer"));
    }

    private static void MapProjects(RouteGroupBuilder group)
    {
        group.MapGet("/", async (HttpRequest request, ProjectService projects, CancellationToken ct) =>
            Results.Ok(await projects.ListAsync(ListRequests.Read(request, await projects.ListDefinitionAsync(null, ct), pageSize: true), ct)))
            .RequireRight(ProjectsModule.Read).Produces<PageResult<ProjectDto>>();

        group.MapGet("/{id:guid}", async (Guid id, ProjectService projects, CancellationToken ct) =>
            await projects.GetAsync(id, ct) is { } found ? Results.Ok(found) : NotFound("projects.Error.NotFound"))
            .RequireRight(ProjectsModule.Read).Produces<ProjectDto>();

        group.MapPost("/", (ProjectInput input, ProjectService projects, CancellationToken ct) => ApiRevision.CreateAsync(
                input.Id, existing => projects.GetAsync(existing, ct), () => projects.SaveAsync(input, ct: ct), p => $"projects/projects/{p.Id}"))
            .RequireRight(ProjectsModule.Write).Produces<ProjectDto>(StatusCodes.Status201Created);

        group.MapPut("/{id:guid}", (Guid id, ProjectInput input, ProjectService projects, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await projects.SaveAsync(input, id, ct: ct)), () => projects.GetAsync(id, ct)))
            .RequireRight(ProjectsModule.Write).Produces<ProjectDto>();

        group.MapDelete("/{id:guid}", (Guid id, [FromBody] ProjectRevisionInput? input, ProjectService projects, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () =>
                {
                    await projects.DeleteAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => projects.GetAsync(id, ct)))
            .RequireRight(ProjectsModule.Write);

        group.MapPost("/{id:guid}/milestones", async (Guid id, MilestoneInput input, ProjectService projects, CancellationToken ct) =>
            Results.Ok(await projects.AddMilestoneAsync(id, input, ct)))
            .RequireRight(ProjectsModule.Write).Produces<ProjectDto>();

        group.MapPost("/{id:guid}/milestones/{milestoneId:guid}/toggle", async (Guid id, Guid milestoneId, ProjectService projects, CancellationToken ct) =>
            Results.Ok(await projects.ToggleMilestoneAsync(id, milestoneId, ct)))
            .RequireRight(ProjectsModule.Write).Produces<ProjectDto>();

        group.MapDelete("/{id:guid}/milestones/{milestoneId:guid}", async (Guid id, Guid milestoneId, ProjectService projects, CancellationToken ct) =>
            Results.Ok(await projects.RemoveMilestoneAsync(id, milestoneId, ct)))
            .RequireRight(ProjectsModule.Write).Produces<ProjectDto>();
    }

    private static void MapBilling(RouteGroupBuilder group)
    {
        group.MapGet("/billing/preview", async (Guid id, DateOnly? from, DateOnly? to, TimeGrouping? grouping, ProjectBillingService billing, CancellationToken ct) =>
            Results.Ok(await billing.PreviewAsync(id, new BillingInput(from, to, grouping), ct)))
            .RequireRight(ProjectsModule.Bill).Produces<BillingPreviewDto>();

        group.MapPost("/bill", async (Guid id, [FromBody] BillingInput? input, ProjectBillingService billing, CancellationToken ct) =>
            Results.Ok(await billing.BillAsync(id, input ?? new BillingInput(), ct)))
            .RequireRight(ProjectsModule.Bill).Produces<BillingResultDto>();

        group.MapGet("/billing/runs", async (Guid id, ProjectBillingService billing, CancellationToken ct) => Results.Ok(await billing.RunsAsync(id, ct)))
            .RequireRight(ProjectsModule.Read).Produces<IReadOnlyList<BillingRunDto>>();
    }

    private static void MapTimes(RouteGroupBuilder group)
    {
        group.MapGet("/", async (HttpRequest request, TimeService times, CancellationToken ct) =>
            Results.Ok(await times.ListAsync(ListRequests.Read(request, await times.ListDefinitionAsync(null, ct), pageSize: true), ct)))
            .RequireRight(ProjectsModule.Read).Produces<PageResult<TimeEntryDto>>();

        group.MapGet("/week", async (DateOnly? day, long? person, TimeService times, CancellationToken ct) =>
            Results.Ok(await times.WeekAsync(day ?? await times.TodayAsync(ct), person, ct)))
            .RequireRight(ProjectsModule.Read, ProjectsModule.Book).Produces<TimeWeekDto>();

        group.MapGet("/projects", async (TimeService times, CancellationToken ct) => Results.Ok(await times.ChoicesAsync(ct)))
            .RequireRight(ProjectsModule.Read, ProjectsModule.Book).Produces<IReadOnlyList<ProjectChoiceDto>>();

        group.MapGet("/{id:guid}", async (Guid id, TimeService times, CancellationToken ct) =>
            await times.GetAsync(id, ct) is { } found ? Results.Ok(found) : NotFound("projects.Error.TimeNotFound"))
            .RequireRight(ProjectsModule.Read, ProjectsModule.Book).Produces<TimeEntryDto>();

        group.MapPost("/", (TimeInput input, TimeService times, CancellationToken ct) => ApiRevision.CreateAsync(
                input.Id, existing => times.GetAsync(existing, ct), () => times.BookAsync(input, ct), t => $"projects/times/{t.Id}"))
            .RequireRight(ProjectsModule.Book, ProjectsModule.Write).Produces<TimeEntryDto>(StatusCodes.Status201Created);

        group.MapPut("/{id:guid}", (Guid id, TimeInput input, TimeService times, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await times.UpdateAsync(id, input, ct)), () => times.GetAsync(id, ct)))
            .RequireRight(ProjectsModule.Book, ProjectsModule.Write).Produces<TimeEntryDto>();

        group.MapDelete("/{id:guid}", (Guid id, [FromBody] ProjectRevisionInput? input, TimeService times, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () =>
                {
                    await times.DeleteAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => times.GetAsync(id, ct)))
            .RequireRight(ProjectsModule.Book, ProjectsModule.Write);
    }

    private static void MapTimer(RouteGroupBuilder group)
    {
        group.MapGet("/", async (TimerService timer, CancellationToken ct) => await timer.GetAsync(ct) is { } running ? Results.Ok(running) : Results.NoContent())
            .RequireRight(ProjectsModule.Book).Produces<TimerDto>().Produces(StatusCodes.Status204NoContent);

        group.MapPost("/start", async (TimerInput input, TimerService timer, CancellationToken ct) => Results.Ok(await timer.StartAsync(input, ct)))
            .RequireRight(ProjectsModule.Book).Produces<TimerDto>();

        group.MapPost("/stop", async (TimerService timer, CancellationToken ct) => Results.Ok(await timer.StopAsync(ct)))
            .RequireRight(ProjectsModule.Book).Produces<IReadOnlyList<TimeEntryDto>>();

        group.MapPost("/discard", async (TimerService timer, CancellationToken ct) =>
        {
            await timer.DiscardAsync(ct);
            return Results.NoContent();
        }).RequireRight(ProjectsModule.Book);
    }

    private static IResult NotFound(string textKey) => ApiProblems.Result(ApiCodes.NotFound, Text.T(textKey));
}
