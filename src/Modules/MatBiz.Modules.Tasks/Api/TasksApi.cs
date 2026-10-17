using MatBiz.Modules.Tasks.Data;
using MatBiz.Modules.Tasks.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using TaskStatus = MatBiz.Modules.Tasks.Data.TaskStatus;

namespace MatBiz.Modules.Tasks.Api;

/// <summary>A task as the API shows it (version 1 of the contract: fields may be added, never renamed or removed).</summary>
public sealed record TaskDto(
    long Id,
    string Title,
    string? Description,
    TaskStatus Status,
    TaskPriority Priority,
    DateOnly? DueDate,
    bool IsOverdue,
    long? AssigneeUserId,
    string? ReferenceType,
    long? ReferenceId,
    string? ReferenceLabel,
    string? CancelReason,
    DateTime? CompletedDate,
    long? RuleId,
    IReadOnlyList<string> Tags,
    DateTime CreateDate,
    DateTime UpdateDate)
{
    public static TaskDto Of(TaskItem t, DateOnly today) => new(t.Id, t.Title, t.Description, t.Status, t.Priority, t.DueDate, TaskService.IsOverdue(t, today),
        t.AssigneeUserId, t.ReferenceType, t.ReferenceId, t.ReferenceLabel, t.CancelReason,
        t.CompletedDate is { } c ? DateTime.SpecifyKind(c, DateTimeKind.Utc) : null, t.RuleId, t.Tags,
        DateTime.SpecifyKind(t.CreateDate, DateTimeKind.Utc), DateTime.SpecifyKind(t.UpdateDate, DateTimeKind.Utc));
}

public sealed record TaskPage(IReadOnlyList<TaskDto> Items, int Page, int PageSize, int Total);

public sealed record CommentDto(long Id, string Text, long? CreateUserId, DateTime CreateDate)
{
    public static CommentDto Of(TaskComment c) => new(c.Id, c.Text, c.CreateUserId, DateTime.SpecifyKind(c.CreateDate, DateTimeKind.Utc));
}

public sealed record CommentInput(string Text);

/// <summary>The REST API of the tasks (below <c>/api/v1/tasks</c>). Filters: <c>status</c>, <c>assignee</c> (<c>me</c> or a user id), <c>overdue</c>, a reference.</summary>
public static class TasksApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/tasks", ListAsync)
            .RequirePermission(TasksModule.Permissions.Read)
            .WithName("tasks.tasks.list")
            .WithSummary("Aufgaben suchen und blättern (q, status, open, assignee=me|id, overdue, referenceType, referenceId, page, pageSize).");

        api.MapGet("/tasks/{id:long}", GetAsync)
            .RequirePermission(TasksModule.Permissions.Read)
            .WithName("tasks.tasks.get")
            .WithSummary("Eine Aufgabe lesen.");

        api.MapPost("/tasks", CreateAsync)
            .RequirePermission(TasksModule.Permissions.Write)
            .WithName("tasks.tasks.create")
            .WithSummary("Eine Aufgabe anlegen.");

        api.MapPut("/tasks/{id:long}", UpdateAsync)
            .RequirePermission(TasksModule.Permissions.Write)
            .WithName("tasks.tasks.update")
            .WithSummary("Eine Aufgabe ändern (alle Felder).");

        api.MapPost("/tasks/{id:long}/done", DoneAsync)
            .RequirePermission(TasksModule.Permissions.Write)
            .WithName("tasks.tasks.done")
            .WithSummary("Eine Aufgabe erledigen.");

        api.MapPost("/tasks/{id:long}/reopen", ReopenAsync)
            .RequirePermission(TasksModule.Permissions.Write)
            .WithName("tasks.tasks.reopen")
            .WithSummary("Eine erledigte Aufgabe wieder öffnen.");

        api.MapDelete("/tasks/{id:long}", DeleteAsync)
            .RequirePermission(TasksModule.Permissions.Delete)
            .WithName("tasks.tasks.delete")
            .WithSummary("Eine Aufgabe löschen.");

        api.MapGet("/tasks/{id:long}/comments", CommentsAsync)
            .RequirePermission(TasksModule.Permissions.Read)
            .WithName("tasks.comments.list")
            .WithSummary("Die Kommentare einer Aufgabe, älteste zuerst.");

        api.MapPost("/tasks/{id:long}/comments", AddCommentAsync)
            .RequirePermission(TasksModule.Permissions.Write)
            .WithName("tasks.comments.create")
            .WithSummary("Einen Kommentar schreiben.");
    }

    private static async Task<Results<Ok<TaskPage>, ProblemHttpResult>> ListAsync(TaskService tasks, IPlatformContext platform,
        string? q, TaskStatus? status, bool? open, string? assignee, bool? overdue, string? referenceType, long? referenceId, int? page, int? pageSize, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var number = Math.Max(1, page ?? 1);
        var today = tasks.Today;
        var query = tasks.Query();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = SqlLike.Contains(q);
            query = query.Where(t => EF.Functions.ILike(t.Title, pattern, "\\") || (t.ReferenceLabel != null && EF.Functions.ILike(t.ReferenceLabel, pattern, "\\")));
        }

        if (status is { } s)
        {
            query = query.Where(t => t.Status == s);
        }

        if (open is true || overdue is true)
        {
            query = query.Where(t => t.Status != TaskStatus.Done && t.Status != TaskStatus.Cancelled);
        }

        if (overdue is true)
        {
            query = query.Where(t => t.DueDate < today);
        }

        if (assignee is "me")
        {
            if (platform.UserId is not { } me)
            {
                return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "„me“ gibt es nur für eine angemeldete Person, nicht für einen API-Schlüssel.");
            }

            query = query.Where(t => t.AssigneeUserId == me);
        }
        else if (long.TryParse(assignee, out var userId))
        {
            query = query.Where(t => t.AssigneeUserId == userId);
        }

        if (!string.IsNullOrWhiteSpace(referenceType))
        {
            query = query.Where(t => t.ReferenceType == referenceType && (referenceId == null || t.ReferenceId == referenceId));
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(t => t.DueDate == null).ThenBy(t => t.DueDate).ThenByDescending(t => t.Priority).ThenBy(t => t.Id)
            .Skip((number - 1) * size).Take(size).ToListAsync(ct);
        return TypedResults.Ok(new TaskPage([.. items.Select(t => TaskDto.Of(t, today))], number, size, total));
    }

    private static async Task<Results<Ok<TaskDto>, ProblemHttpResult>> GetAsync(long id, TaskService tasks, CancellationToken ct)
        => await tasks.FindAsync(id, ct) is { } t ? TypedResults.Ok(TaskDto.Of(t, tasks.Today)) : NotFound("Die Aufgabe");

    private static async Task<Results<Created<TaskDto>, ValidationProblem>> CreateAsync(TaskInput input, TaskService tasks, CancellationToken ct)
    {
        var result = await tasks.CreateAsync(input, ct);
        return result.Succeeded
            ? TypedResults.Created($"/api/v1/tasks/tasks/{result.Value!.Id}", TaskDto.Of(result.Value, tasks.Today))
            : Invalid(result.Errors);
    }

    private static async Task<Results<Ok<TaskDto>, ValidationProblem, ProblemHttpResult>> UpdateAsync(long id, TaskInput input, TaskService tasks, CancellationToken ct)
    {
        var result = await tasks.UpdateAsync(id, input, ct);
        if (result.Succeeded)
        {
            return TypedResults.Ok(TaskDto.Of(result.Value!, tasks.Today));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound("Die Aufgabe") : Invalid(result.Errors);
    }

    private static async Task<Results<Ok<TaskDto>, ProblemHttpResult>> DoneAsync(long id, TaskService tasks, CancellationToken ct)
        => await tasks.SetDoneAsync(id, true, ct) is { } t ? TypedResults.Ok(TaskDto.Of(t, tasks.Today)) : NotFound("Die Aufgabe");

    private static async Task<Results<Ok<TaskDto>, ProblemHttpResult>> ReopenAsync(long id, TaskService tasks, CancellationToken ct)
        => await tasks.SetDoneAsync(id, false, ct) is { } t ? TypedResults.Ok(TaskDto.Of(t, tasks.Today)) : NotFound("Die Aufgabe");

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(long id, TaskService tasks, CancellationToken ct)
        => await tasks.DeleteAsync(id, ct) ? TypedResults.NoContent() : NotFound("Die Aufgabe");

    private static async Task<Results<Ok<List<CommentDto>>, ProblemHttpResult>> CommentsAsync(long id, TaskService tasks, CancellationToken ct)
        => await tasks.FindAsync(id, ct) is { } t ? TypedResults.Ok(t.Comments.Select(CommentDto.Of).ToList()) : NotFound("Die Aufgabe");

    private static async Task<Results<Created<CommentDto>, ValidationProblem, ProblemHttpResult>> AddCommentAsync(long id, CommentInput input, TaskService tasks, CancellationToken ct)
    {
        var result = await tasks.AddCommentAsync(id, input.Text, ct);
        if (result.Succeeded)
        {
            return TypedResults.Created($"/api/v1/tasks/tasks/{id}/comments", CommentDto.Of(result.Value!));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound("Die Aufgabe") : Invalid(result.Errors);
    }

    private static ProblemHttpResult NotFound(string what) => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: $"{what} wurde nicht gefunden.");

    private static ValidationProblem Invalid(IReadOnlyDictionary<string, string> errors)
        => TypedResults.ValidationProblem(errors.ToDictionary(e => Camel(e.Key), e => new[] { e.Value }), title: "Die Eingaben sind nicht gültig.");

    private static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
