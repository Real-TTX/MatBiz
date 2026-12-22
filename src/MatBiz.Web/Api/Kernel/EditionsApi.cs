using MatBiz.Contracts;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Texts;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The industries of the actor's company in the client API (K-06), mounted by K-16 in <c>/api/apps/v1</c>: the same service as the page
/// "Module". Every member reads; applying needs <c>kernel.modules.manage</c>.
/// </summary>
public static class EditionsApi
{
    /// <summary>The code of an industry the installation does not have.</summary>
    public const string Unknown = "edition_unknown";

    /// <summary>
    /// Maps <c>GET editions</c>, <c>GET editions/current</c> (204 while none is chosen), <c>GET editions/{id}/preview</c>,
    /// <c>POST editions/{id}/apply</c> and <c>DELETE editions/current</c> (own choice: every core module, no terms). Problems: 403
    /// <c>forbidden</c>, 404 <c>edition_unknown</c> or <c>no_company</c>.
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/editions", async (EditionService editions, CancellationToken ct) => Results.Ok(await editions.ListAsync(ct)));

        api.MapGet("/editions/current", async (EditionService editions, CancellationToken ct) =>
            await editions.CurrentAsync(ct) is { } current ? Results.Ok(current) : Results.NoContent());

        api.MapGet("/editions/{id}/preview", (string id, EditionService editions, CancellationToken ct) => Run(async () =>
            Results.Ok(await editions.PreviewAsync(id, ct))));

        api.MapPost("/editions/{id}/apply", (string id, EditionService editions, CancellationToken ct) => Run(async () =>
            Results.Ok(await editions.ApplyAsync(id, ct))));

        api.MapDelete("/editions/current", async (EditionService editions, CancellationToken ct) => Results.Ok(await editions.ClearAsync(ct)));

        return api;
    }

    // an industry that is not there is 404, as a module that is not there; every other rule answers through the filter of the group
    private static async Task<IResult> Run(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (BizException ex) when (ex.Code == Unknown)
        {
            return ApiProblems.Result(ex.Code, Text.T(ex.TextKey, [.. ex.Args]), ex.Field, status: StatusCodes.Status404NotFound);
        }
    }
}
