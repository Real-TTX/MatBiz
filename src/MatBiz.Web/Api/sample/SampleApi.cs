using MatBiz.Contracts.Modules;
using MatBiz.Sample;
using MatBiz.Sample.Business;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Api.Sample;

/// <summary>The API of the sample module under <c>/api/apps/v1/sample</c>: it calls the same service as the page.</summary>
public sealed class SampleApi : IModuleApi
{
    public string ModuleId => ModuleIds.Sample;

    /// <summary>
    /// Maps <c>GET notes</c> (a list as every list of the API: <c>?q=&amp;sort=&amp;dir=&amp;page=&amp;pageSize=&amp;text=</c>, answered with a
    /// <c>PageResult</c> of <c>items</c>, <c>total</c>, <c>matching</c>, <c>page</c>, <c>pageSize</c>) and <c>GET notes/{id}</c> (the notes of the
    /// actor's company), and the document type <c>sample.note</c> under <c>doc-notes</c> (V-05), as a module mounts its document types.
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        module.MapGet("/notes", async (HttpRequest request, SampleService notes, CancellationToken ct) =>
        {
            var definition = await notes.ListDefinitionAsync(ct);
            return Results.Ok(await notes.ListAsync(ListRequests.Read(request, definition, pageSize: true), ct));
        }).RequireRight(SampleModule.NotesRead);
        module.MapGet(
            "/notes/{id:guid}",
            async (Guid id, SampleService notes, CancellationToken ct) => await notes.GetAsync(id, ct) is { } note ? Results.Ok(note) : Results.NotFound()).RequireRight(SampleModule.NotesRead);
        DocumentApi.MapDocumentType(module, SampleModule.DocumentNote);
    }
}
