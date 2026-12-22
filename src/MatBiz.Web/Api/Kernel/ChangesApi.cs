using MatBiz.Contracts.Client;
using MatBiz.Kernel.Client;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// <c>GET changes?since=&lt;cursor&gt;</c> of the client API (K-16): the one stream for every module, for the cache of a client (D-03). At most
/// 2000 entries, of every record only the newest; <c>full: true</c> tells the client to drop its cache of the company first.
/// </summary>
public static class ChangesApi
{
    /// <summary>Maps <c>GET changes</c>.</summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet("/changes", async (string? since, IChangeFeed feed, CancellationToken ct) => TypedResults.Ok(await feed.ReadAsync(since, ct)))
            .WithName("kernel.changes")
            .Produces<ChangesDto>();
        return api;
    }
}
