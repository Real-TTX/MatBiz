using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc.ApplicationModels;

namespace MatBiz.Web.Hosting;

/// <summary>The module an endpoint belongs to: every page under <c>Areas/&lt;id&gt;</c> and every endpoint of <see cref="IModuleApi"/>.</summary>
/// <param name="ModuleId">The id of the module.</param>
public sealed record ModuleEndpointMetadata(string ModuleId);

/// <summary>
/// The API of a module: a class under <c>Api/&lt;id&gt;</c> with a constructor without parameters. <see cref="ModuleApis.MapModuleApis"/>
/// maps it in the group <c>/&lt;id&gt;</c>, tagged with <see cref="ModuleEndpointMetadata"/>, only when the module is installed.
/// </summary>
public interface IModuleApi
{
    /// <summary>The module (<c>ModuleIds</c>).</summary>
    string ModuleId { get; }

    /// <summary>Maps the endpoints, relative to <paramref name="module"/> (already <c>…/&lt;id&gt;</c>).</summary>
    void Map(RouteGroupBuilder module);
}

/// <summary>Mapping the APIs of the modules.</summary>
public static class ModuleApis
{
    /// <summary>
    /// Maps, for every installed module in the order of the register, the group <c>/&lt;id&gt;</c> below <paramref name="api"/> with its
    /// <see cref="IModuleApi"/> (those of MatBiz.Web and any registered as a service).
    /// </summary>
    public static RouteGroupBuilder MapModuleApis(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var services = ((IEndpointRouteBuilder)api).ServiceProvider;
        var modules = services.GetRequiredService<IModules>();
        var apis = services.GetServices<IModuleApi>().ToList();
        foreach (var module in modules.All)
        {
            var own = apis.Where(a => a.ModuleId == module.Id).ToList();
            if (own.Count == 0)
            {
                continue;
            }

            var group = api.MapGroup("/" + module.Id).WithMetadata(new ModuleEndpointMetadata(module.Id));
            foreach (var moduleApi in own)
            {
                moduleApi.Map(group);
            }
        }

        return api;
    }
}

/// <summary>Tags every page of a module's area (<c>Areas/&lt;id&gt;/Pages</c>) with its module, so that <see cref="ModuleGuard"/> can lock it.</summary>
internal sealed class ModulePageConvention : IPageApplicationModelConvention
{
    public void Apply(PageApplicationModel model)
    {
        if (model.AreaName is { Length: > 0 } area)
        {
            model.EndpointMetadata.Add(new ModuleEndpointMetadata(area.ToLowerInvariant()));
        }
    }
}

/// <summary>
/// The lock of the modules, after the sign-in (and after the company of the request is resolved): a page or endpoint of a module that is not
/// installed, or that is off in the company of the actor, answers 404; the API as problem details with <c>code: "module_off"</c>. Without a
/// company there is no state to ask: the module's services answer for themselves (no company, no data), and K-04 asks for the sign-in.
/// </summary>
internal sealed class ModuleGuard(RequestDelegate next)
{
    /// <summary>The code of the API's answer.</summary>
    public const string Code = "module_off";

    public async Task InvokeAsync(HttpContext context, IModules modules, IBizHost host)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<ModuleEndpointMetadata>() is { } module
            && (modules.Find(module.ModuleId) is null || (host.Actor.CompanyId is { } company && !modules.IsOn(module.ModuleId, company))))
        {
            if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
            {
                await Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: Code,
                    detail: Text.T("modules.Error.Off"),
                    extensions: new Dictionary<string, object?> { ["code"] = Code, ["module"] = module.ModuleId }).ExecuteAsync(context);
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
            }

            return;
        }

        await next(context);
    }
}
