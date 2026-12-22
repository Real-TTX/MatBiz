using MatBiz.Contracts;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Texts;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The industries of the actor's company in the client API (K-06), relative to the group <c>/api/apps/v1</c> that K-16 builds and mounts
/// every file of <c>Api/Kernel</c> on: the same service as the page "Module". Every member reads; applying needs <c>kernel.modules.manage</c>.
/// </summary>
public static class EditionsApi
{
    /// <summary>
    /// Maps <c>GET editions</c>, <c>GET editions/{id}/preview</c>, <c>POST editions/{id}/apply</c> and <c>DELETE editions/current</c> (own
    /// choice: every core module, no terms). Problems: 403 <c>forbidden</c>, 404 <c>edition_unknown</c> or <c>no_company</c>.
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/editions", (EditionService editions, CancellationToken ct) => Run(async () => Results.Ok(await editions.ListAsync(ct))));

        api.MapGet("/editions/current", (EditionService editions, CancellationToken ct) => Run(async () =>
            await editions.CurrentAsync(ct) is { } current ? Results.Ok(current) : Results.NoContent()));

        api.MapGet("/editions/{id}/preview", (string id, EditionService editions, CancellationToken ct) => Run(async () =>
            Results.Ok(await editions.PreviewAsync(id, ct))));

        api.MapPost("/editions/{id}/apply", (string id, EditionService editions, CancellationToken ct) => Run(async () =>
            Results.Ok(await editions.ApplyAsync(id, ct))));

        api.MapDelete("/editions/current", (EditionService editions, CancellationToken ct) => Run(async () =>
            Results.Ok(await editions.ClearAsync(ct))));

        return api;
    }

    // an unknown industry is 404; every other rule answers as in the rest of the kernel's API
    private static Task<IResult> Run(Func<Task<IResult>> action) => CompanyApi.Run(async () =>
    {
        try
        {
            return await action();
        }
        catch (BizException ex) when (ex.Code == "edition_unknown")
        {
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: ex.Code,
                detail: Text.T(ex.TextKey, [.. ex.Args]),
                extensions: new Dictionary<string, object?> { ["code"] = ex.Code, ["field"] = ex.Field });
        }
    });
}
