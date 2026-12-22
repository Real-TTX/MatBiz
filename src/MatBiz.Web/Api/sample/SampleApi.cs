using MatBiz.Contracts.Modules;
using MatBiz.Sample;
using MatBiz.Sample.Business;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Api.Sample;

/// <summary>The API of the sample module under <c>/api/apps/v1/sample</c>: it calls the same service as the page.</summary>
public sealed class SampleApi : IModuleApi
{
    public string ModuleId => ModuleIds.Sample;

    /// <summary>Maps <c>GET notes</c> and <c>GET notes/{id}</c> (the notes of the actor's company).</summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        module.MapGet("/notes", async (SampleService notes, CancellationToken ct) => Results.Ok(await notes.ListAsync(ct))).RequireRight(SampleModule.NotesRead);
        module.MapGet(
            "/notes/{id:guid}",
            async (Guid id, SampleService notes, CancellationToken ct) => await notes.GetAsync(id, ct) is { } note ? Results.Ok(note) : Results.NotFound()).RequireRight(SampleModule.NotesRead);
    }
}
