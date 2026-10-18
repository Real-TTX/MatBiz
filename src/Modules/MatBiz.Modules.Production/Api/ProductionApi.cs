using MatBiz.Modules.Production.Data;
using MatBiz.Modules.Production.Services;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Production.Api;

public sealed record ComponentDto(long ComponentId, string Number, string Name, string Unit, decimal Quantity);

public sealed record ProductionOrderDto(long Id, string Number, long ProductId, string ProductNumber, string ProductName, string Unit, decimal Quantity, OrderStatus Status,
    DateOnly? PlannedStart, DateOnly? DueDate, DateOnly? CompletedDate, string? Notes, string? CancelReason, IReadOnlyList<ComponentDto> Components)
{
    public static ProductionOrderDto Of(ProductionOrder o)
        => new(o.Id, o.Number, o.ProductId, o.ProductNumber, o.ProductName, o.Unit, o.Quantity, o.Status, o.PlannedStart, o.DueDate, o.CompletedDate, o.Notes, o.CancelReason,
            [.. o.Components.Select(c => new ComponentDto(c.ComponentId, c.ComponentNumber, c.ComponentName, c.Unit, c.Quantity))]);
}

public sealed record BomLineDto(long ComponentId, decimal Quantity);

public sealed record BomDto(long ProductId, string? Notes, IReadOnlyList<BomLineDto> Lines)
{
    public static BomDto Of(Bom b) => new(b.ProductId, b.Notes, [.. b.Lines.Select(l => new BomLineDto(l.ComponentId, l.Quantity))]);
}

/// <summary>The REST API of production (below <c>/api/v1/production</c>): bills of materials and production orders.</summary>
public static class ProductionApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/boms", async (ProductionService s, CancellationToken ct) => TypedResults.Ok((await s.Boms().ToListAsync(ct)).Select(BomDto.Of).ToList()))
            .RequirePermission(ProductionModule.Permissions.Read).WithName("production.boms.list").WithSummary("Alle Stücklisten.");

        api.MapPut("/boms/{productId:long}", async Task<Results<Ok<BomDto>, ValidationProblem>> (long productId, BomInput input, ProductionService s, CancellationToken ct) =>
            {
                var result = await s.SaveBomAsync(productId, input, ct);
                return result.Succeeded ? TypedResults.Ok(BomDto.Of(result.Value!)) : Invalid(result.Errors);
            })
            .RequirePermission(ProductionModule.Permissions.Boms).WithName("production.boms.save").WithSummary("Die Stückliste eines Artikels setzen (alle Zeilen).");

        api.MapGet("/orders", async (ProductionService s, OrderStatus? status, CancellationToken ct) =>
            {
                var query = s.Orders().Include(o => o.Components).AsQueryable();
                if (status is { } st)
                {
                    query = query.Where(o => o.Status == st);
                }

                return TypedResults.Ok((await query.OrderBy(o => o.Number).ToListAsync(ct)).Select(ProductionOrderDto.Of).ToList());
            })
            .RequirePermission(ProductionModule.Permissions.Read).WithName("production.orders.list").WithSummary("Die Fertigungsaufträge mit Komponenten (status).");

        api.MapPost("/orders", async Task<Results<Created<ProductionOrderDto>, ValidationProblem>> (ProductionOrderInput input, ProductionService s, CancellationToken ct) =>
            {
                var result = await s.CreateOrderAsync(input, ct);
                return result.Succeeded ? TypedResults.Created($"/api/v1/production/orders/{result.Value!.Id}", ProductionOrderDto.Of(result.Value)) : Invalid(result.Errors);
            })
            .RequirePermission(ProductionModule.Permissions.Write).WithName("production.orders.create").WithSummary("Einen Fertigungsauftrag aus der Stückliste anlegen.");

        api.MapPost("/orders/{id:long}/start", (long id, ProductionService s, CancellationToken ct) => Answer(id, s, s.StartAsync(id, ct), ct))
            .RequirePermission(ProductionModule.Permissions.Write).WithName("production.orders.start").WithSummary("Einen geplanten Auftrag starten.");

        api.MapPost("/orders/{id:long}/complete", (long id, ProductionService s, CancellationToken ct) => Answer(id, s, s.CompleteAsync(id, ct), ct))
            .RequirePermission(ProductionModule.Permissions.Write).WithName("production.orders.complete").WithSummary("Einen Auftrag abschließen (das Lager bucht).");

        api.MapPost("/orders/{id:long}/cancel", (long id, ProductionCancelInput input, ProductionService s, CancellationToken ct) => Answer(id, s, s.CancelAsync(id, input.Reason, ct), ct))
            .RequirePermission(ProductionModule.Permissions.Write).WithName("production.orders.cancel").WithSummary("Einen offenen Auftrag mit Grund stornieren.");
    }

    private static async Task<Results<Ok<ProductionOrderDto>, ValidationProblem>> Answer(long id, ProductionService s, Task<string?> change, CancellationToken ct)
        => await change is { } error
            ? Invalid(new Dictionary<string, string> { ["Status"] = error })
            : TypedResults.Ok(ProductionOrderDto.Of((await s.FindAsync(id, ct))!));

    private static ValidationProblem Invalid(IReadOnlyDictionary<string, string> errors)
        => TypedResults.ValidationProblem(errors.ToDictionary(e => e.Key.Length == 0 ? e.Key : char.ToLowerInvariant(e.Key[0]) + e.Key[1..], e => new[] { e.Value }),
            title: "Die Eingaben sind nicht gültig.");
}
