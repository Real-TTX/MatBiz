using MatBiz.Contracts.Client;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Texts;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Site;

/// <summary>
/// The API of the module "Aufma\u00df und Baustellen" under <c>/api/apps/v1/site</c> (E-07): the same services as the pages. A change with an old <c>revision</c> is <c>409 conflict</c> with
/// <c>current</c>. An amount that is <c>null</c> is not known, or not for the one who asks; it never counts as 0.
/// </summary>
public sealed class SiteApi : IModuleApi
{
    public string ModuleId => ModuleIds.Site;

    /// <summary>
    /// Maps <c>GET</c>/<c>POST sites</c>, <c>GET</c>/<c>PUT</c>/<c>DELETE sites/{id}</c>, <c>POST sites/{id}/status</c>, <c>POST</c>/<c>DELETE sites/{id}/orders/{orderId}</c>,
    /// <c>GET sites/{id}/progress</c>, <c>PUT sites/{id}/progress/{orderLineId}</c>, <c>GET</c>/<c>POST sites/{id}/invoices</c>, <c>GET sites/{id}/billing/preview</c>,
    /// <c>GET</c>/<c>POST measurements</c>, <c>GET</c>/<c>PUT</c>/<c>DELETE measurements/{id}</c>, <c>POST measurements/{id}/finalize</c>, <c>POST measurements/{id}/lines</c> and
    /// <c>PUT</c>/<c>DELETE measurements/{id}/lines/{lineId}</c>, <c>PUT measurements/{id}/lines/{lineId}/price</c>.
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        var sites = module.MapGroup("/sites");
        MapSites(sites);
        MapBilling(sites);
        MapMeasurements(module.MapGroup("/measurements"));
    }

    private static void MapSites(RouteGroupBuilder group)
    {
        group.MapGet("/", async (HttpRequest request, SiteService sites, CancellationToken ct) =>
            Results.Ok(await sites.ListAsync(ListRequests.Read(request, await sites.ListDefinitionAsync(null, ct), pageSize: true), ct)))
            .RequireRight(SiteModule.Read).Produces<PageResult<SiteDto>>();

        group.MapGet("/{id:guid}", async (Guid id, SiteService sites, CancellationToken ct) => await sites.FindAsync(id, ct) is { } found ? Results.Ok(found) : NotFound())
            .RequireRight(SiteModule.Read).Produces<SiteDto>();

        group.MapPost("/", (SiteInput input, SiteService sites, CancellationToken ct) => ApiRevision.CreateAsync(
                input.Id, existing => sites.FindAsync(existing, ct), () => sites.SaveAsync(input, ct: ct), s => $"site/sites/{s.Id}"))
            .RequireRight(SiteModule.Write).Produces<SiteDto>(StatusCodes.Status201Created);

        group.MapPut("/{id:guid}", (Guid id, SiteInput input, SiteService sites, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await sites.SaveAsync(input, id, ct: ct)), () => sites.FindAsync(id, ct)))
            .RequireRight(SiteModule.Write).Produces<SiteDto>();

        group.MapDelete("/{id:guid}", (Guid id, [FromBody] SiteRevisionInput? input, SiteService sites, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () =>
                {
                    await sites.DeleteAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => sites.FindAsync(id, ct)))
            .RequireRight(SiteModule.Write);

        group.MapPost("/{id:guid}/status", (Guid id, SiteStatusInput input, SiteService sites, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await sites.SetStatusAsync(id, input.Status, input.Date, input.Revision, ct)), () => sites.FindAsync(id, ct)))
            .RequireRight(SiteModule.Write).Produces<SiteDto>();

        group.MapPost("/{id:guid}/orders/{orderId:guid}", (Guid id, Guid orderId, [FromBody] SiteRevisionInput? input, SiteService sites, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await sites.AddOrderAsync(id, orderId, input?.Revision, ct)), () => sites.FindAsync(id, ct)))
            .RequireRight(SiteModule.Write).Produces<SiteDto>();

        group.MapDelete("/{id:guid}/orders/{orderId:guid}", (Guid id, Guid orderId, [FromBody] SiteRevisionInput? input, SiteService sites, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await sites.RemoveOrderAsync(id, orderId, input?.Revision, ct)), () => sites.FindAsync(id, ct)))
            .RequireRight(SiteModule.Write).Produces<SiteDto>();

        group.MapGet("/{id:guid}/progress", async (Guid id, SiteService sites, CancellationToken ct) => Results.Ok(await sites.ProgressAsync(id, ct)))
            .RequireRight(SiteModule.Read).Produces<SiteProgressDto>();

        group.MapPut("/{id:guid}/progress/{orderLineId:guid}", async (Guid id, Guid orderLineId, LineProgressInput input, MeasurementService sheets, SiteService sites, CancellationToken ct) =>
        {
            await sheets.SetLineProgressAsync(id, orderLineId, input.Percent, input.Day, ct);
            return Results.Ok(await sites.ProgressAsync(id, ct));
        }).RequireRight(SiteModule.Measure).Produces<SiteProgressDto>();
    }

    private static void MapBilling(RouteGroupBuilder group)
    {
        group.MapGet("/{id:guid}/invoices", async (Guid id, SiteBillingService billing, CancellationToken ct) => Results.Ok(await billing.InvoicesAsync(id, ct)))
            .RequireRight(SiteModule.Read).Produces<IReadOnlyList<SiteInvoiceDto>>();

        group.MapGet("/{id:guid}/billing/preview", async (Guid id, SiteInvoiceKind? kind, BillingBasis? basis, decimal? percent, DateOnly? day, bool? again, SiteBillingService billing, CancellationToken ct) =>
            Results.Ok(await billing.PreviewAsync(id, new SiteBillingInput { Kind = kind ?? SiteInvoiceKind.Progress, Basis = basis, Percent = percent, Day = day, Again = again ?? false }, ct)))
            .RequireRight(SiteModule.Bill).Produces<SiteBillingPreviewDto>();

        group.MapPost("/{id:guid}/invoices", async (Guid id, SiteBillingInput input, SiteBillingService billing, CancellationToken ct) => Results.Ok(await billing.DraftAsync(id, input, ct)))
            .RequireRight(SiteModule.Bill).Produces<SiteBillingDto>();
    }

    private static void MapMeasurements(RouteGroupBuilder group)
    {
        group.MapGet("/", async (HttpRequest request, MeasurementService sheets, CancellationToken ct) =>
            Results.Ok(await sheets.ListAsync(ListRequests.Read(request, await sheets.ListDefinitionAsync(null, ct), pageSize: true), ct)))
            .RequireRight(SiteModule.Read).Produces<PageResult<MeasurementDto>>();

        group.MapGet("/{id:guid}", async (Guid id, MeasurementService sheets, CancellationToken ct) => await sheets.FindAsync(id, ct) is { } found ? Results.Ok(found) : NotFound())
            .RequireRight(SiteModule.Read).Produces<MeasurementDto>();

        group.MapPost("/", (MeasurementInput input, MeasurementService sheets, CancellationToken ct) => ApiRevision.CreateAsync(
                input.Id, existing => sheets.FindAsync(existing, ct), () => sheets.SaveAsync(input, ct: ct), m => $"site/measurements/{m.Id}"))
            .RequireRight(SiteModule.Measure).Produces<MeasurementDto>(StatusCodes.Status201Created);

        group.MapPut("/{id:guid}", (Guid id, MeasurementInput input, MeasurementService sheets, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await sheets.SaveAsync(input, id, ct)), () => sheets.FindAsync(id, ct)))
            .RequireRight(SiteModule.Measure).Produces<MeasurementDto>();

        group.MapDelete("/{id:guid}", (Guid id, [FromBody] SiteRevisionInput? input, MeasurementService sheets, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () =>
                {
                    await sheets.DeleteAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => sheets.FindAsync(id, ct)))
            .RequireRight(SiteModule.Measure);

        group.MapPost("/{id:guid}/finalize", (Guid id, [FromBody] SiteRevisionInput? input, MeasurementService sheets, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await sheets.FinalizeAsync(id, input?.Revision, ct)), () => sheets.FindAsync(id, ct)))
            .RequireRight(SiteModule.Measure).Produces<MeasurementDto>();

        // sent twice, a line is there once: the answer is the sheet
        group.MapPost("/{id:guid}/lines", (Guid id, MeasurementLineInput input, MeasurementService sheets, CancellationToken ct) => ApiRevision.CreateAsync(
                input.Id,
                async existing => await sheets.FindAsync(id, ct) is { } sheet && sheet.Lines.Any(l => l.Id == existing) ? sheet : null,
                () => sheets.AddLineAsync(id, input, ct),
                m => $"site/measurements/{m.Id}"))
            .RequireRight(SiteModule.Measure).Produces<MeasurementDto>(StatusCodes.Status201Created);

        group.MapPut("/{id:guid}/lines/{lineId:guid}", (Guid id, Guid lineId, MeasurementLineInput input, MeasurementService sheets, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await sheets.ChangeLineAsync(id, lineId, input, ct)), () => sheets.FindAsync(id, ct)))
            .RequireRight(SiteModule.Measure).Produces<MeasurementDto>();

        group.MapPut("/{id:guid}/lines/{lineId:guid}/price", (Guid id, Guid lineId, MeasurementPriceInput input, MeasurementService sheets, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await sheets.SetPriceAsync(id, lineId, input.UnitPrice, input.Revision, ct)), () => sheets.FindAsync(id, ct)))
            .RequireRight(SiteModule.Write).Produces<MeasurementDto>();

        group.MapDelete("/{id:guid}/lines/{lineId:guid}", (Guid id, Guid lineId, [FromBody] SiteRevisionInput? input, MeasurementService sheets, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await sheets.RemoveLineAsync(id, lineId, input?.Revision, ct)), () => sheets.FindAsync(id, ct)))
            .RequireRight(SiteModule.Measure).Produces<MeasurementDto>();
    }

    private static IResult NotFound() => ApiProblems.Result(ApiCodes.NotFound, Text.T("site.Error.NotFound"));
}
