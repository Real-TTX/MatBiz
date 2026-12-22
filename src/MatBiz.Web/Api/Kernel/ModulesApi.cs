using MatBiz.Contracts;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The modules of the actor's company in the client API (K-05), relative to the group <c>/api/apps/v1</c> that K-16 builds and mounts every
/// file of <c>Api/Kernel</c> on: the same service as the page "Modules" (K-06). Every member reads the list; switching needs
/// <c>kernel.modules.manage</c>.
/// </summary>
public static class ModulesApi
{
    /// <summary>
    /// Maps <c>GET modules</c>, <c>POST modules/{id}/enable</c> (body <c>{ withRequirements }</c>) and <c>POST modules/{id}/disable</c>; both
    /// answer the module as the company sees it now. Problems: 403 <c>forbidden</c>, 404 <c>module_unknown</c> or <c>no_company</c>,
    /// 409 <c>module_requires</c> or <c>module_required_by</c>, 422 <c>module_enable_failed</c>.
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/modules", (ModuleSwitchService modules, CancellationToken ct) => Run(async () => Results.Ok(await modules.ListAsync(ct))));

        api.MapPost("/modules/{id}/enable", (string id, ModuleEnableInput? input, ModuleSwitchService modules, CancellationToken ct) => Run(async () =>
            Results.Ok(await modules.EnableAsync(id, input?.WithRequirements ?? false, ct))));

        api.MapPost("/modules/{id}/disable", (string id, ModuleSwitchService modules, CancellationToken ct) => Run(async () =>
            Results.Ok(await modules.DisableAsync(id, ct))));

        return api;
    }

    // the codes of switching get their own status; every other rule answers as in the rest of the kernel's API
    private static Task<IResult> Run(Func<Task<IResult>> action) => CompanyApi.Run(async () =>
    {
        try
        {
            return await action();
        }
        catch (BizException ex) when (ex.Code is "module_unknown" or "module_requires" or "module_required_by")
        {
            return Results.Problem(
                statusCode: ex.Code == "module_unknown" ? StatusCodes.Status404NotFound : StatusCodes.Status409Conflict,
                title: ex.Code,
                detail: Text.T(ex.TextKey, [.. ex.Args]),
                extensions: new Dictionary<string, object?> { ["code"] = ex.Code, ["field"] = ex.Field });
        }
    });
}
