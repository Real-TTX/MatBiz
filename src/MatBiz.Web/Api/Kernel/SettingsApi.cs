using MatBiz.Contracts;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The settings in the client API (K-09), relative to the group <c>/api/apps/v1</c> that K-16 builds and mounts every file of <c>Api/Kernel</c>
/// on: the same service as the pages "General" and "Module". A secret never comes back, only <c>isSet</c>. The level is <c>?level=company</c>
/// (the default, <c>kernel.settings.manage</c>) or <c>?level=global</c> (administrators of the installation).
/// </summary>
public static class SettingsApi
{
    /// <summary>
    /// Maps <c>GET settings</c> (the modules with settings the actor may change), <c>GET settings/{module}?level=</c> (the form) and
    /// <c>PUT settings/{module}?level=</c> (body <see cref="SettingsInput"/>; answers the form as it is now). Problems: 422 <c>invalid</c> with
    /// <c>errors</c> by key, 403 <c>forbidden</c>, 404 <c>not_found</c>, <c>no_company</c> or <c>module_off</c>, 409 <c>conflict</c> with the
    /// current revision.
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/settings", (SettingsService settings, CancellationToken ct) => Run(async () => Results.Ok(await settings.ModulesAsync(ct))));

        api.MapGet("/settings/{module}", (string module, string? level, SettingsService settings, CancellationToken ct) => Run(async () =>
            SettingsService.ParseLevel(level) is { } scope ? Results.Ok(await settings.FormAsync(module, scope, ct)) : BadLevel()));

        api.MapPut("/settings/{module}", (string module, string? level, SettingsInput input, SettingsService settings, CancellationToken ct) => Run(async () =>
        {
            if (SettingsService.ParseLevel(level) is not { } scope)
            {
                return BadLevel();
            }

            var result = await settings.SaveAsync(module, scope, input, ct);
            if (result.Saved)
            {
                return Results.Ok(result.Form);
            }

            return Results.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "invalid",
                detail: Text.T("settings.Error.Invalid"),
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "invalid",
                    ["errors"] = result.Errors.ToDictionary(e => e.Key, e => new { textKey = e.Value.TextKey, message = Text.T(e.Value.TextKey, [.. e.Value.Args]) }),
                });
        }));

        return api;
    }

    private static IResult BadLevel() => Results.Problem(
        statusCode: StatusCodes.Status422UnprocessableEntity,
        title: "invalid_level",
        detail: Text.T("settings.Error.Level"),
        extensions: new Dictionary<string, object?> { ["code"] = "invalid_level" });

    // a module that is off answers 404 like the lock of the modules; every other rule as in the rest of the kernel's API
    private static Task<IResult> Run(Func<Task<IResult>> action) => CompanyApi.Run(async () =>
    {
        try
        {
            return await action();
        }
        catch (BizException ex) when (ex.Code == SettingsService.ModuleOff)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: ex.Code,
                detail: Text.T(ex.TextKey, [.. ex.Args]),
                extensions: new Dictionary<string, object?> { ["code"] = ex.Code });
        }
    });
}
