using MatBiz.Modules.Stock.Data;
using MatBiz.Modules.Stock.Services;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Stock.Api;

public sealed record StockLevelDto(long ProductId, string Number, string Name, string Unit, decimal OnHand, decimal Reserved, decimal Available, decimal? MinQuantity, bool IsLow)
{
    public static StockLevelDto Of(StockRow r) => new(r.ProductId, r.Number, r.Name, r.Unit, r.OnHand, r.Reserved, r.Available, r.MinQuantity, r.IsLow);
}

public sealed record MovementDto(long Id, long ProductId, long WarehouseId, MovementKind Kind, decimal Quantity, decimal Balance, DateOnly MovementDate,
    string? ReferenceType, long? ReferenceId, string? ReferenceLabel, string? Note)
{
    public static MovementDto Of(StockMovement m) => new(m.Id, m.ProductId, m.WarehouseId, m.Kind, m.Quantity, m.Balance, m.MovementDate, m.ReferenceType, m.ReferenceId, m.ReferenceLabel, m.Note);
}

public sealed record WarehouseDto(long Id, string Code, string Name, bool IsDefault);

/// <summary>A booking by hand: <c>quantity</c> positive is a receipt, negative an issue (never below zero).</summary>
public sealed record BookingInput(long ProductId, long? WarehouseId, decimal Quantity, string? Note);

public sealed record CountInput(long ProductId, long? WarehouseId, decimal Counted, string? Note);

public sealed record TransferInput(long ProductId, long FromWarehouseId, long ToWarehouseId, decimal Quantity, string? Note);

/// <summary>The REST API of the stock (below <c>/api/v1/stock</c>): levels, the journal, bookings, counts and transfers.</summary>
public static class StockApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/levels", async (StockService stock, bool? low, CancellationToken ct) =>
            {
                var rows = stock.Rows();
                if (low is true)
                {
                    rows = rows.Where(r => r.MinQuantity != null && r.OnHand < r.MinQuantity);
                }

                return TypedResults.Ok((await rows.OrderBy(r => r.Number).ToListAsync(ct)).Select(StockLevelDto.Of).ToList());
            })
            .RequirePermission(StockModule.Permissions.Read).WithName("stock.levels.list").WithSummary("Bestände aller Artikel (low=true: nur unter Meldebestand).");

        api.MapGet("/levels/{productId:long}", async Task<Results<Ok<StockLevelDto>, ProblemHttpResult>> (long productId, StockService stock, CancellationToken ct)
                => await stock.RowAsync(productId, ct) is { } row ? TypedResults.Ok(StockLevelDto.Of(row)) : NotFound())
            .RequirePermission(StockModule.Permissions.Read).WithName("stock.levels.get").WithSummary("Der Bestand eines Artikels.");

        api.MapGet("/movements", async (StockService stock, long? productId, int? take, CancellationToken ct) =>
            {
                var query = stock.Movements();
                if (productId is { } id)
                {
                    query = query.Where(m => m.ProductId == id);
                }

                return TypedResults.Ok((await query.OrderByDescending(m => m.Id).Take(Math.Clamp(take ?? 100, 1, 1000)).ToListAsync(ct)).Select(MovementDto.Of).ToList());
            })
            .RequirePermission(StockModule.Permissions.Read).WithName("stock.movements.list").WithSummary("Das Lagerjournal, neueste zuerst (productId, take).");

        api.MapGet("/warehouses", async (StockService stock, CancellationToken ct)
                => TypedResults.Ok((await stock.WarehousesAsync(ct)).Select(w => new WarehouseDto(w.Id, w.Code, w.Name, w.IsDefault)).ToList()))
            .RequirePermission(StockModule.Permissions.Read).WithName("stock.warehouses.list").WithSummary("Die Lagerorte.");

        api.MapPost("/bookings", async Task<Results<Ok<MovementDto>, ProblemHttpResult>> (BookingInput input, StockService stock, CancellationToken ct) =>
            {
                var kind = input.Quantity > 0 ? MovementKind.Receipt : MovementKind.Issue;
                var (movement, error) = await stock.BookAsync(new Booking(input.ProductId, input.WarehouseId, kind, input.Quantity, Note: input.Note), allowNegative: false, ct);
                return movement is not null ? TypedResults.Ok(MovementDto.Of(movement)) : Bad(error);
            })
            .RequirePermission(StockModule.Permissions.Book).WithName("stock.bookings.create").WithSummary("Einen Zu- oder Abgang von Hand buchen.");

        api.MapPost("/counts", async Task<Results<Ok<MovementDto>, ProblemHttpResult>> (CountInput input, StockService stock, CancellationToken ct) =>
            {
                var (movement, error) = await stock.CountAsync(input.ProductId, input.WarehouseId, input.Counted, input.Note, ct);
                return movement is not null ? TypedResults.Ok(MovementDto.Of(movement)) : Bad(error);
            })
            .RequirePermission(StockModule.Permissions.Book).WithName("stock.counts.create").WithSummary("Eine Inventurzählung buchen (die Differenz).");

        api.MapPost("/transfers", async Task<Results<NoContent, ProblemHttpResult>> (TransferInput input, StockService stock, CancellationToken ct)
                => await stock.TransferAsync(input.ProductId, input.FromWarehouseId, input.ToWarehouseId, input.Quantity, input.Note, ct) is { } error ? Bad(error) : TypedResults.NoContent())
            .RequirePermission(StockModule.Permissions.Book).WithName("stock.transfers.create").WithSummary("Eine Menge in ein anderes Lager umbuchen.");
    }

    private static ProblemHttpResult NotFound() => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Diesen Artikel führt das Lager nicht.");

    private static ProblemHttpResult Bad(string? error) => TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: error ?? "Nichts gebucht.");
}
