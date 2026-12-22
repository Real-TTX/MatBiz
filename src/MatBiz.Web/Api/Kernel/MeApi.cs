using MatBiz.Contracts.Client;
using MatBiz.Kernel.Client;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// <c>GET me</c> of the client API (K-16): who the key belongs to, its companies and, for the company of the request (<c>X-MatBiz-Company</c>),
/// the rights, the modules that are on and their features. The client shows what is there (ARCHITECTURE 7).
/// </summary>
public static class MeApi
{
    /// <summary>Maps <c>GET me</c>.</summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet("/me", async (IClientSession session, CancellationToken ct) => TypedResults.Ok(await session.MeAsync(ct)))
            .WithName("kernel.me")
            .Produces<MeDto>();
        return api;
    }
}
