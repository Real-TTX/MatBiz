using MatBiz.Contracts.Client;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Texts;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Stock;

/// <summary>
/// The API of the module stock under <c>/api/apps/v1/stock</c> (W-01): the same services as the pages. Figures, stocks and their reorder levels, the
/// journal, reservations, bookings by hand, locations and stocktakes. What goods cost is null for whoever may not see purchase prices, and is ignored
/// when they send it. Changes carry the <c>revision</c> the client saw (<see cref="ApiRevision"/>); a booking is sent again safely with the same
/// <c>Idempotency-Key</c>.
/// </summary>
public sealed class StockApi : IModuleApi
{
    public string ModuleId => ModuleIds.Stock;

    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);

        // ------------------------------------------------------------------------------------------------- stocks
        module.MapGet("/summary", (StockService stock, CancellationToken ct) => Ok(stock.SummaryAsync(ct))).RequireRight(StockModule.Read).Produces<StockSummaryDto>();
        module.MapGet("/levels", async (HttpRequest request, StockService stock, CancellationToken ct) =>
            Results.Ok(await stock.ListAsync(ListRequests.Read(request, await stock.ListDefinitionAsync(ct), pageSize: true), ct))).RequireRight(StockModule.Read).Produces<PageResult<StockRowDto>>();
        module.MapGet("/levels/{itemId:guid}", async (Guid itemId, StockService stock, CancellationToken ct) =>
            await stock.LevelAsync(itemId, ct) is { } level ? Results.Ok(level) : NotFound("stock.Error.ItemUnknown")).RequireRight(StockModule.Read).Produces<StockLevelDto>();
        module.MapPut("/levels/{itemId:guid}/reorder", (Guid itemId, ReorderInput input, StockService stock, CancellationToken ct) =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await stock.SetReorderLevelAsync(itemId, input, ct)), () => stock.LevelAsync(itemId, ct)))
            .RequireRight(StockModule.Manage).Produces<StockLevelDto>();

        // ------------------------------------------------------------------------------------------------- journal and reservations
        module.MapGet("/movements", async (HttpRequest request, Guid? item, StockService stock, CancellationToken ct) =>
            Results.Ok(await stock.MovementsAsync(ListRequests.Read(request, await stock.MovementDefinitionAsync(ct), pageSize: true), item, ct))).RequireRight(StockModule.Read).Produces<PageResult<MovementDto>>();
        module.MapGet("/reservations", async (HttpRequest request, Guid? item, StockService stock, CancellationToken ct) =>
            Results.Ok(await stock.ReservationsAsync(ListRequests.Read(request, await stock.ReservationDefinitionAsync(ct), pageSize: true), item, ct))).RequireRight(StockModule.Read).Produces<PageResult<ReservationDto>>();

        // ------------------------------------------------------------------------------------------------- booking by hand
        module.MapPost("/bookings", (BookingInput input, StockService stock, CancellationToken ct) => Booked(stock.BookAsync(input, ct))).RequireRight(StockModule.Book).Produces<MovementDto>(StatusCodes.Status201Created);
        module.MapPost("/counts", (CountInput input, StockService stock, CancellationToken ct) => Booked(stock.CountAsync(input, ct))).RequireRight(StockModule.Book).Produces<MovementDto>(StatusCodes.Status201Created);
        module.MapPost("/transfers", (TransferInput input, StockService stock, CancellationToken ct) => Booked(stock.TransferAsync(input, ct))).RequireRight(StockModule.Book).Produces<MovementDto>(StatusCodes.Status201Created);

        // ------------------------------------------------------------------------------------------------- locations
        module.MapGet("/locations", (LocationService locations, CancellationToken ct) => Ok(locations.ListAsync(all: true, ct))).RequireRight(StockModule.Read).Produces<IReadOnlyList<LocationDto>>();
        module.MapPost("/locations", (LocationInput input, LocationService locations, CancellationToken ct) =>
            ApiRevision.CreateAsync(input.Id, id => locations.GetAsync(id, ct), () => locations.SaveAsync(input, create: true, ct), l => $"stock/locations/{l.Id}"))
            .RequireRight(StockModule.Manage).Produces<LocationDto>(StatusCodes.Status201Created);
        module.MapPut("/locations/{id:guid}", (Guid id, LocationInput input, LocationService locations, CancellationToken ct) =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await locations.SaveAsync(input with { Id = id }, ct: ct)), () => locations.GetAsync(id, ct)))
            .RequireRight(StockModule.Manage).Produces<LocationDto>();
        module.MapDelete("/locations/{id:guid}", (Guid id, [FromBody] StockRevisionInput? input, LocationService locations, CancellationToken ct) =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await locations.DeleteAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => locations.GetAsync(id, ct)))
            .RequireRight(StockModule.Manage);

        // ------------------------------------------------------------------------------------------------- stocktakes
        module.MapGet("/stocktakes", async (HttpRequest request, StocktakeService stocktakes, CancellationToken ct) =>
            Results.Ok(await stocktakes.ListAsync(ListRequests.Read(request, await stocktakes.ListDefinitionAsync(ct), pageSize: true), ct))).RequireRight(StockModule.Read).Produces<PageResult<StocktakeDto>>();
        module.MapPost("/stocktakes", (StocktakeStartInput input, StocktakeService stocktakes, CancellationToken ct) =>
            ApiRevision.CreateAsync(input.Id, id => stocktakes.GetAsync(id, ct), () => stocktakes.StartAsync(input, ct), s => $"stock/stocktakes/{s.Id}"))
            .RequireRight(StockModule.Book).Produces<StocktakeDto>(StatusCodes.Status201Created);
        module.MapGet("/stocktakes/{id:guid}", async (Guid id, StocktakeService stocktakes, CancellationToken ct) =>
            await stocktakes.GetAsync(id, ct) is { } stocktake ? Results.Ok(stocktake) : NotFound("stock.Error.StocktakeNotFound")).RequireRight(StockModule.Read).Produces<StocktakeDto>();
        module.MapPut("/stocktakes/{id:guid}", (Guid id, StocktakeCountsInput input, StocktakeService stocktakes, CancellationToken ct) =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await stocktakes.SetCountsAsync(id, input, ct)), () => stocktakes.GetAsync(id, ct)))
            .RequireRight(StockModule.Book).Produces<StocktakeDto>();
        module.MapPost("/stocktakes/{id:guid}/post", (Guid id, [FromBody] StockRevisionInput? input, StocktakeService stocktakes, CancellationToken ct) =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await stocktakes.PostAsync(id, input?.Revision, ct)), () => stocktakes.GetAsync(id, ct)))
            .RequireRight(StockModule.Book).Produces<StocktakeDto>();
        module.MapDelete("/stocktakes/{id:guid}", (Guid id, [FromBody] StockRevisionInput? input, StocktakeService stocktakes, CancellationToken ct) =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await stocktakes.DiscardAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => stocktakes.GetAsync(id, ct)))
            .RequireRight(StockModule.Book);
    }

    private static async Task<IResult> Ok<T>(Task<T> value) => Results.Ok(await value);

    private static async Task<IResult> Booked(Task<MovementDto> booking) => Results.Json(await booking, statusCode: StatusCodes.Status201Created);

    private static IResult NotFound(string textKey) => ApiProblems.Result(ApiCodes.NotFound, Text.T(textKey));
}
