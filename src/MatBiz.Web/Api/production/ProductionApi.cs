using MatBiz.Contracts;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Production;
using MatBiz.Kernel.Texts;
using MatBiz.Production;
using MatBiz.Production.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Production;

/// <summary>
/// The API of the module "Produktion" under <c>/api/apps/v1/production</c> (E-08): the same services as the pages. Every change takes the revision the caller saw as
/// <c>?revision=</c>; an old one is <c>409 conflict</c> with <c>current</c>.
/// </summary>
public sealed class ProductionApi : IModuleApi
{
    public string ModuleId => ModuleIds.Production;

    /// <summary>Maps the bills of materials (<c>production/boms</c>) and the orders (<c>production/orders</c>).</summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        var group = module.MapGroup("/production");
        MapBoms(group.MapGroup("/boms"));
        MapOrders(group.MapGroup("/orders"));
    }

    private static void MapBoms(RouteGroupBuilder group)
    {
        group.MapGet("/", async (HttpRequest request, BomService boms, CancellationToken ct) =>
            Results.Ok(await boms.ListAsync(ListRequests.Read(request, boms.ListDefinition(), pageSize: true), ct)))
            .RequireRight(ProductionModule.Read).Produces<PageResult<BomDto>>();

        group.MapGet("/where-used/{componentId:guid}", async (Guid componentId, BomService boms, CancellationToken ct) => Results.Ok(await boms.WhereUsedAsync(componentId, ct)))
            .RequireRight(ProductionModule.Read).Produces<IReadOnlyList<BomUseDto>>();

        group.MapGet("/{itemId:guid}", async (Guid itemId, BomService boms, CancellationToken ct) =>
            await boms.FindAsync(itemId, ct) is { } found ? Results.Ok(found) : ApiProblems.Result(ApiCodes.NotFound, Text.T("production.Error.BomNotFound")))
            .RequireRight(ProductionModule.Read).Produces<BomDto>();

        group.MapPut("/{itemId:guid}", (Guid itemId, BomInput input, [FromQuery] long? revision, BomService boms, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await boms.SaveAsync(itemId, input, revision, ct)),
                () => boms.FindAsync(itemId, ct)))
            .RequireRight(ProductionModule.Boms).Produces<BomDto>();

        group.MapDelete("/{itemId:guid}", (Guid itemId, [FromQuery] long? revision, BomService boms, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () =>
                {
                    await boms.DeleteAsync(itemId, revision, ct);
                    return Results.NoContent();
                },
                () => boms.FindAsync(itemId, ct)))
            .RequireRight(ProductionModule.Boms);
    }

    private static void MapOrders(RouteGroupBuilder group)
    {
        group.MapGet("/", async (HttpRequest request, ProductionOrderService orders, CancellationToken ct) =>
            Results.Ok(await orders.ListAsync(ListRequests.Read(request, orders.ListDefinition(), pageSize: true), ct)))
            .RequireRight(ProductionModule.Read).Produces<PageResult<ProductionOrderDto>>();

        group.MapGet("/{id:guid}", async (Guid id, ProductionOrderService orders, CancellationToken ct) =>
            await orders.FindAsync(id, ct) is { } found ? Results.Ok(found) : ApiProblems.Result(ApiCodes.NotFound, Text.T("production.Error.NotFound")))
            .RequireRight(ProductionModule.Read).Produces<ProductionOrderDto>();

        group.MapPost("/", (ProductionOrderInput input, ProductionOrderService orders, CancellationToken ct) => ApiRevision.CreateAsync(
                input.Id,
                existing => orders.FindAsync(existing, ct),
                () => orders.CreateAsync(input, ct),
                order => $"production/orders/{order.Id}"))
            .RequireRight(ProductionModule.Write).Produces<ProductionOrderDto>(StatusCodes.Status201Created);

        group.MapPut("/{id:guid}", (Guid id, ProductionOrderInput input, [FromQuery] long? revision, ProductionOrderService orders, CancellationToken ct) =>
                ChangeAsync(orders, id, () => orders.UpdateAsync(id, input, revision, ct), ct))
            .RequireRight(ProductionModule.Write).Produces<ProductionOrderDto>();

        group.MapPut("/{id:guid}/components/{componentId:guid}", (Guid id, Guid componentId, ActualQuantityInput input, [FromQuery] long? revision, ProductionOrderService orders, CancellationToken ct) =>
                ChangeAsync(orders, id, () => orders.SetActualAsync(id, componentId, input.Quantity, revision, ct), ct))
            .RequireRight(ProductionModule.Write).Produces<ProductionOrderDto>();

        group.MapPost("/{id:guid}/start", (Guid id, [FromQuery] long? revision, ProductionOrderService orders, CancellationToken ct) =>
                ChangeAsync(orders, id, () => orders.StartAsync(id, revision, ct), ct))
            .RequireRight(ProductionModule.Write).Produces<ProductionOrderDto>();

        group.MapPost("/{id:guid}/bom", (Guid id, [FromQuery] long? revision, ProductionOrderService orders, CancellationToken ct) =>
                ChangeAsync(orders, id, () => orders.RefreshBomAsync(id, revision, ct), ct))
            .RequireRight(ProductionModule.Write).Produces<ProductionOrderDto>();

        group.MapPost("/{id:guid}/complete", (Guid id, [FromBody] CompleteInput? input, [FromQuery] long? revision, ProductionOrderService orders, CancellationToken ct) =>
                ChangeAsync(orders, id, () => orders.CompleteAsync(id, input ?? new CompleteInput(), revision, ct), ct))
            .RequireRight(ProductionModule.Write).Produces<ProductionOrderDto>();

        group.MapPost("/{id:guid}/close", (Guid id, [FromQuery] long? revision, ProductionOrderService orders, CancellationToken ct) =>
                ChangeAsync(orders, id, () => orders.CloseAsync(id, revision, ct), ct))
            .RequireRight(ProductionModule.Write).Produces<ProductionOrderDto>();

        group.MapPost("/{id:guid}/cancel", (Guid id, [FromBody] ProductionReasonInput? input, [FromQuery] long? revision, ProductionOrderService orders, CancellationToken ct) =>
                ChangeAsync(orders, id, () => orders.CancelAsync(id, input?.Reason, revision, ct), ct))
            .RequireRight(ProductionModule.Write).Produces<ProductionOrderDto>();

        group.MapPost("/{id:guid}/outputs/{outputId:guid}/reverse", (Guid id, Guid outputId, [FromBody] ProductionReasonInput? input, [FromQuery] long? revision, ProductionOrderService orders, CancellationToken ct) =>
                ChangeAsync(orders, id, () => orders.ReverseAsync(id, outputId, input?.Reason, revision, ct), ct))
            .RequireRight(ProductionModule.Write).Produces<ProductionOrderDto>();
    }

    private static Task<IResult> ChangeAsync(ProductionOrderService orders, Guid id, Func<Task<ProductionOrderDto>> change, CancellationToken ct) =>
        ApiRevision.ChangeAsync(async () => Results.Ok(await change()), () => orders.FindAsync(id, ct));
}
