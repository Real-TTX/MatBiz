using MatBiz.Kernel.Shell;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The menu in the client API (K-11), relative to the group <c>/api/apps/v1</c> that K-16 builds and mounts every file of <c>Api/Kernel</c>
/// on: the same <see cref="MenuService"/> as the frame of every page, so the client sees exactly the entries the web shows (<c>Href</c> is the
/// address in the web).
/// </summary>
public static class MenuApi
{
    /// <summary>Maps <c>GET menu</c> (the <c>MenuDto</c> of the one who acts: kernel entries, a group per area, the administration).</summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet("/menu", (MenuService menu, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await menu.BuildAsync(ct))));
        return api;
    }
}
