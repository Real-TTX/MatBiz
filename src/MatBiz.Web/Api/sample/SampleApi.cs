using MatBiz.Sample.Business;

namespace MatBiz.Web.Api.Sample;

/// <summary>The API of the sample module under <c>/api/apps/v1/sample</c>: it calls the same service as the page.</summary>
public static class SampleApi
{
    /// <summary>Maps <c>GET /api/apps/v1/sample/notes</c> and <c>GET /api/apps/v1/sample/notes/{id}</c> (the notes of the actor's company).</summary>
    public static IEndpointRouteBuilder MapSampleApi(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/apps/v1/sample/notes", async (SampleService notes, CancellationToken ct) => Results.Ok(await notes.ListAsync(ct)));
        routes.MapGet(
            "/api/apps/v1/sample/notes/{id:guid}",
            async (Guid id, SampleService notes, CancellationToken ct) => await notes.GetAsync(id, ct) is { } note ? Results.Ok(note) : Results.NotFound());
        return routes;
    }
}
