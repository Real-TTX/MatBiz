using MatBiz.Sample.Business;

namespace MatBiz.Web.Api.Sample;

/// <summary>The API of the sample module under <c>/api/apps/v1/sample</c>: it calls the same service as the page.</summary>
public static class SampleApi
{
    /// <summary>Maps <c>GET /api/apps/v1/sample/notes</c>.</summary>
    public static IEndpointRouteBuilder MapSampleApi(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/apps/v1/sample/notes", async (SampleService notes, CancellationToken ct) => Results.Ok(await notes.ListAsync(ct)));
        return routes;
    }
}
