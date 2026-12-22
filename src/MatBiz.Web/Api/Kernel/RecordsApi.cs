using MatBiz.Contracts.Records;
using MatBiz.Kernel.Records;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The search and the records of every module in the client API (K-13), relative to the group <c>/api/apps/v1</c> that K-16 builds and mounts
/// every file of <c>Api/Kernel</c> on: the same services as the page <c>/Search</c> and the pages of the records. Each kind keeps the right of its
/// module; a kind whose module is off is unknown (404).
/// </summary>
public static class RecordsApi
{
    /// <summary>
    /// Maps <c>GET search?q=&amp;perType=</c> (<see cref="SearchResultDto"/>), <c>GET records</c> (the kinds, <see cref="RecordTypeDto"/>),
    /// <c>GET records/{type}?q=&amp;max=</c> (suggestions of one kind), <c>GET records/{type}/{id}</c> (<see cref="RecordSummaryDto"/>) and
    /// <c>GET records/{type}/{id}/actions</c> and <c>…/tabs</c> (what other modules add to it).
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/search", (string? q, int? perType, ISearch search, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await search.SearchAsync(q, perType ?? RecordSearch.PerType, ct))));

        api.MapGet("/records", (IRecordLinks links) => CompanyApi.Run(() => Task.FromResult(Results.Ok(links.Types()))));

        api.MapGet("/records/{type}", (string type, string? q, int? max, IRecordLinks links, ISearch search, CancellationToken ct) => CompanyApi.Run(async () =>
            links.TypeOf(type) is null ? NotFound() : Results.Ok(await search.InTypeAsync(type, q, max ?? RecordSearch.PerType, ct))));

        api.MapGet("/records/{type}/{id:guid}", (string type, Guid id, IRecordLinks links, CancellationToken ct) => CompanyApi.Run(async () =>
            await links.FindAsync(new RecordRef(type, id), ct) is { } found ? Results.Ok(found) : NotFound()));

        api.MapGet("/records/{type}/{id:guid}/actions", (string type, Guid id, IRecordLinks links, IRecordContributions contributions, CancellationToken ct) =>
            CompanyApi.Run(async () =>
            {
                var record = new RecordRef(type, id);
                return await links.FindAsync(record, ct) is null ? NotFound() : Results.Ok(await contributions.ActionsAsync(record, ct));
            }));

        api.MapGet("/records/{type}/{id:guid}/tabs", (string type, Guid id, IRecordLinks links, IRecordContributions contributions, CancellationToken ct) =>
            CompanyApi.Run(async () =>
            {
                var record = new RecordRef(type, id);
                return await links.FindAsync(record, ct) is null ? NotFound() : Results.Ok(await contributions.TabsAsync(record, ct));
            }));

        return api;
    }

    private static IResult NotFound() => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "not_found",
        detail: MatBiz.Kernel.Texts.Text.T("records.Error.NotFound"),
        extensions: new Dictionary<string, object?> { ["code"] = "not_found" });
}
