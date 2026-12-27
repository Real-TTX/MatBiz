using MatBiz.Contracts.Client;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Service;
using MatBiz.Kernel.Texts;
using MatBiz.Service;
using MatBiz.Service.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Service;

/// <summary>
/// The API of the module "Service und Wartung" under <c>/api/apps/v1/service</c> (E-09): the same services as the pages. A change with an old <c>revision</c> is
/// <c>409 conflict</c> with <c>current</c>. A price that is <c>null</c> is not known; it never counts as 0.
/// </summary>
public sealed class ServiceApi : IModuleApi
{
    public string ModuleId => ModuleIds.Service;

    /// <summary>
    /// Maps <c>GET</c>/<c>POST assets</c> (<c>?due=true</c> for those whose maintenance is due), <c>GET</c>/<c>PUT</c>/<c>DELETE assets/{id}</c>, <c>POST assets/{id}/plan-maintenance</c>,
    /// <c>GET</c>/<c>POST orders</c>, <c>GET</c>/<c>PUT</c>/<c>DELETE orders/{id}</c>, <c>POST orders/{id}/items</c>, <c>PUT</c>/<c>DELETE orders/{id}/items/{itemId}</c>,
    /// <c>POST orders/{id}/status</c>, <c>POST orders/{id}/bill</c> and <c>GET summary</c>.
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        MapAssets(module.MapGroup("/assets"));
        MapOrders(module.MapGroup("/orders"));
        module.MapGet("/summary", async (ServiceOrderService orders, CancellationToken ct) => Results.Ok(await orders.SummaryAsync(ct)))
            .RequireRight(ServiceModule.Read).Produces<ServiceSummaryDto>();
    }

    private static void MapAssets(RouteGroupBuilder group)
    {
        group.MapGet("/", async (HttpRequest request, bool? due, AssetService assets, CancellationToken ct) =>
        {
            var query = ListRequests.Read(request, await assets.ListDefinitionAsync(null, ct), pageSize: true);
            if (due == true)
            {
                query = query with { Filters = new Dictionary<string, string>(query.Filters, StringComparer.Ordinal) { [AssetList.MaintenanceFilter] = AssetList.Due } };
            }

            return Results.Ok(await assets.ListAsync(query, ct));
        }).RequireRight(ServiceModule.Read).Produces<PageResult<AssetDto>>();

        group.MapGet("/{id:guid}", async (Guid id, AssetService assets, CancellationToken ct) => await assets.FindAsync(id, ct) is { } found ? Results.Ok(found) : NotFound())
            .RequireRight(ServiceModule.Read).Produces<AssetDto>();

        group.MapPost("/", (AssetInput input, AssetService assets, CancellationToken ct) => ApiRevision.CreateAsync(
                input.Id, existing => assets.FindAsync(existing, ct), () => assets.SaveAsync(input, ct: ct), a => $"service/assets/{a.Id}"))
            .RequireRight(ServiceModule.Assets).Produces<AssetDto>(StatusCodes.Status201Created);

        group.MapPut("/{id:guid}", (Guid id, AssetInput input, AssetService assets, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await assets.SaveAsync(input, id, ct: ct)), () => assets.FindAsync(id, ct)))
            .RequireRight(ServiceModule.Assets).Produces<AssetDto>();

        group.MapDelete("/{id:guid}", (Guid id, [FromBody] ServiceRevisionInput? input, AssetService assets, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () =>
                {
                    await assets.DeleteAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => assets.FindAsync(id, ct)))
            .RequireRight(ServiceModule.Assets);

        group.MapPost("/{id:guid}/plan-maintenance", async (Guid id, AssetService assets, ServiceOrderService orders, CancellationToken ct) =>
            Results.Ok(await orders.FindAsync(await assets.PlanMaintenanceAsync(id, ct), ct)))
            .RequireRight(ServiceModule.Write).Produces<ServiceOrderDto>();
    }

    private static void MapOrders(RouteGroupBuilder group)
    {
        group.MapGet("/", async (HttpRequest request, ServiceOrderService orders, CancellationToken ct) =>
            Results.Ok(await orders.ListAsync(ListRequests.Read(request, await orders.ListDefinitionAsync(null, ct), pageSize: true), ct)))
            .RequireRight(ServiceModule.Read).Produces<PageResult<ServiceOrderDto>>();

        group.MapGet("/{id:guid}", async (Guid id, ServiceOrderService orders, CancellationToken ct) => await orders.FindAsync(id, ct) is { } found ? Results.Ok(found) : NotFound())
            .RequireRight(ServiceModule.Read).Produces<ServiceOrderDto>();

        group.MapPost("/", (ServiceOrderInput input, ServiceOrderService orders, CancellationToken ct) => ApiRevision.CreateAsync(
                input.Id, existing => orders.FindAsync(existing, ct), () => orders.SaveAsync(input, ct: ct), o => $"service/orders/{o.Id}"))
            .RequireRight(ServiceModule.Write).Produces<ServiceOrderDto>(StatusCodes.Status201Created);

        group.MapPut("/{id:guid}", (Guid id, ServiceOrderInput input, ServiceOrderService orders, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await orders.SaveAsync(input, id, ct: ct)), () => orders.FindAsync(id, ct)))
            .RequireRight(ServiceModule.Write).Produces<ServiceOrderDto>();

        group.MapDelete("/{id:guid}", (Guid id, [FromBody] ServiceRevisionInput? input, ServiceOrderService orders, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () =>
                {
                    await orders.DeleteAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => orders.FindAsync(id, ct)))
            .RequireRight(ServiceModule.Write);

        group.MapPost("/{id:guid}/items", async (Guid id, ServiceOrderItemInput input, ServiceOrderService orders, CancellationToken ct) => Results.Ok(await orders.AddItemAsync(id, input, ct)))
            .RequireRight(ServiceModule.Write).Produces<ServiceOrderDto>();

        group.MapPut("/{id:guid}/items/{itemId:guid}", (Guid id, Guid itemId, ServiceOrderItemInput input, ServiceOrderService orders, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await orders.ChangeItemAsync(id, itemId, input, ct)), () => orders.FindAsync(id, ct)))
            .RequireRight(ServiceModule.Write).Produces<ServiceOrderDto>();

        group.MapDelete("/{id:guid}/items/{itemId:guid}", (Guid id, Guid itemId, [FromBody] ServiceRevisionInput? input, ServiceOrderService orders, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await orders.RemoveItemAsync(id, itemId, input?.Revision, ct)), () => orders.FindAsync(id, ct)))
            .RequireRight(ServiceModule.Write).Produces<ServiceOrderDto>();

        group.MapPost("/{id:guid}/status", (Guid id, ServiceStatusInput input, ServiceOrderService orders, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await orders.SetStatusAsync(id, input.Status, input.Resolution, input.Revision, input.DoneDate, ct)), () => orders.FindAsync(id, ct)))
            .RequireRight(ServiceModule.Write).Produces<ServiceOrderDto>();

        group.MapPost("/{id:guid}/bill", (Guid id, [FromBody] ServiceBillInput? input, ServiceBillingService billing, ServiceOrderService orders, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await billing.BillAsync(id, input?.Revision, input?.Again ?? false, ct)), () => orders.FindAsync(id, ct)))
            .RequireRight(ServiceModule.Bill).Produces<ServiceBillingDto>();
    }

    private static IResult NotFound() => ApiProblems.Result(ApiCodes.NotFound, Text.T("service.Error.NotFound"));
}
