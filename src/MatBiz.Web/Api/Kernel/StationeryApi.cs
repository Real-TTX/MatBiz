using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Documents.Output;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The stationery of the company in the client API (V-07), relative to <c>/api/apps/v1</c>: the same service as the page <c>/Company/Stationery</c>,
/// with <c>kernel.company.manage</c>. A change takes the revision the client saw (<c>revision</c> in the body); another one stored now answers
/// <c>409 conflict</c> with the current stationery.
/// </summary>
public static class StationeryApi
{
    /// <summary>Maps <c>GET/PUT company/stationery</c> and <c>POST company/stationery/sample</c> (a sample invoice with the posted values, page 1 as PNG).</summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/company/stationery", (StationeryService stationery, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await stationery.GetAsync(ct))))
            .Produces<StationeryDto>();

        api.MapPut("/company/stationery", (StationeryInput input, StationeryService stationery, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () => Results.Ok(await stationery.SaveAsync(input, input.Revision, ct)),
                async () => (StationeryDto?)await stationery.GetAsync(ct))))
            .Produces<StationeryDto>();

        api.MapPost("/company/stationery/sample", (StationeryInput input, StationeryService stationery, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.File(await stationery.SampleAsync(input, ct: ct), "image/png")))
            .Produces(StatusCodes.Status200OK, contentType: "image/png");

        return api;
    }
}
