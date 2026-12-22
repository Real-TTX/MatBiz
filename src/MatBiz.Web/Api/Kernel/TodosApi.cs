using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Todos;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// "Zu erledigen" in the client API (K-17), relative to the group <c>/api/apps/v1</c> that K-16 mounts: the same <see cref="ITodos"/> as the
/// page "Aufgaben", so a client sees exactly the points the web shows. Own points are written with <c>POST</c>, changed with <c>PUT</c>
/// (with the <c>revision</c> the client saw) and deleted; every visible point can be closed and opened again.
/// </summary>
public static class TodosApi
{
    /// <summary>
    /// Maps <c>GET todos?state=&amp;mine=</c> (<c>state</c>: <c>open</c> (the default), <c>done</c> or <c>all</c>), <c>GET todos/{id}</c>,
    /// <c>POST todos</c>, <c>PUT todos/{id}</c>, <c>DELETE todos/{id}</c>, <c>POST todos/{id}/close</c> and <c>POST todos/{id}/reopen</c>.
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/todos", (string? state, bool? mine, int? page, int? pageSize, ITodos todos, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            TodoState? wanted = state?.ToLowerInvariant() switch
            {
                null or "" or "open" => TodoState.Open,
                "done" => TodoState.Done,
                "all" => null,
                _ => throw new Contracts.BizException("invalid", "todos.Error.StateUnknown") { Field = "state" },
            };
            return Results.Ok(await todos.ListAsync(new TodoQuery(wanted, mine is true, page ?? 1, pageSize ?? 50), ct));
        }));

        api.MapGet("/todos/{id:guid}", (Guid id, ITodos todos, CancellationToken ct) => CompanyApi.Run(async () =>
            await todos.GetAsync(id, ct) is { } todo ? Results.Ok(todo) : Results.NotFound()));

        api.MapPost("/todos", (TodoInput input, ITodos todos, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.CreateAsync(input.Id, id => todos.GetAsync(id, ct), () => todos.CreateAsync(input, ct), created => $"todos/{created.Id}")));

        api.MapPut("/todos/{id:guid}", (Guid id, TodoInput input, long? revision, ITodos todos, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () => Results.Ok(await todos.UpdateAsync(id, input, revision ?? input.Revision, ct)),
                () => todos.GetAsync(id, ct))));

        api.MapDelete("/todos/{id:guid}", (Guid id, long? revision, ITodos todos, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await todos.DeleteAsync(id, revision, ct);
                    return Results.NoContent();
                },
                () => todos.GetAsync(id, ct))));

        api.MapPost("/todos/{id:guid}/close", (Guid id, ITodos todos, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await todos.CloseAsync(id, ct))));

        api.MapPost("/todos/{id:guid}/reopen", (Guid id, ITodos todos, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await todos.ReopenAsync(id, ct))));

        return api;
    }
}
