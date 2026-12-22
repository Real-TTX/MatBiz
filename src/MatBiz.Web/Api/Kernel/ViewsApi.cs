using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The saved views of lists in the client API (K-12), relative to the group <c>/api/apps/v1</c> that K-16 builds and mounts every file of
/// <c>Api/Kernel</c> on: the same <see cref="SavedViewService"/> as the pages <c>/Views</c>. A view belongs to the person who calls; there is no
/// right of its own.
/// </summary>
public static class ViewsApi
{
    /// <summary>
    /// Maps <c>GET views?list=</c> (the person's views of one list, without <c>list</c> all of them), <c>POST views</c>, <c>PUT views/{id}</c>
    /// and <c>DELETE views/{id}</c>. Problems: 404 <c>not_found</c>/<c>no_company</c>, 409 <c>name_taken</c>, else 400 with <c>code</c> and
    /// <c>field</c>.
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/views", (string? list, SavedViewService views, CancellationToken ct) => Run(async () =>
            Results.Ok(string.IsNullOrEmpty(list) ? await views.AllAsync(ct) : await views.ListAsync(list, ct))));

        api.MapPost("/views", (SavedViewInput input, SavedViewService views, CancellationToken ct) => Run(async () =>
        {
            var view = await views.SaveAsync(input with { Id = null }, ct);
            return Results.Created($"views/{view.Id}", view);
        }));

        api.MapPut("/views/{id:guid}", (Guid id, SavedViewInput input, SavedViewService views, CancellationToken ct) => Run(async () =>
            Results.Ok(await views.SaveAsync(input with { Id = id }, ct))));

        api.MapDelete("/views/{id:guid}", (Guid id, SavedViewService views, CancellationToken ct) => Run(async () =>
        {
            await views.DeleteAsync(id, ct);
            return Results.NoContent();
        }));

        return api;
    }

    // a taken name is a conflict with what is stored; every other rule answers as in the rest of the kernel's API
    private static Task<IResult> Run(Func<Task<IResult>> action) => CompanyApi.Run(async () =>
    {
        try
        {
            return await action();
        }
        catch (BizException ex) when (ex.Code == "name_taken")
        {
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: ex.Code,
                detail: Text.T(ex.TextKey, [.. ex.Args]),
                extensions: new Dictionary<string, object?> { ["code"] = ex.Code, ["field"] = ex.Field });
        }
    });
}
