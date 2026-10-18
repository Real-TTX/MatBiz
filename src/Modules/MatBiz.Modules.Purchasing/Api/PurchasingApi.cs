using MatBiz.Modules.Purchasing.Data;
using MatBiz.Modules.Purchasing.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Purchasing.Api;

public sealed record PurchaseLineDto(long Id, int Position, long? ProductId, string? ProductNumber, string? SupplierSku, string Description, decimal Quantity,
    string Unit, decimal UnitPrice, decimal VatRate, decimal NetAmount, decimal ReceivedQuantity)
{
    public static PurchaseLineDto Of(PurchaseLine l)
        => new(l.Id, l.Position, l.ProductId, l.ProductNumber, l.SupplierSku, l.Description, l.Quantity, l.Unit, l.UnitPrice, l.VatRate, l.NetAmount, l.ReceivedQuantity);
}

/// <summary>A purchase order as the API shows it (version 1 of the contract: fields may be added, never renamed or removed).</summary>
public sealed record PurchaseOrderDto(long Id, string Number, PurchaseStatus Status, long SupplierId, string SupplierNumber, string SupplierName, string? CustomerAccount,
    DateOnly OrderDate, DateOnly? ExpectedDate, string? SupplierReference, string? Notes, string Currency, decimal NetTotal, decimal VatTotal, decimal GrossTotal,
    IReadOnlyList<PurchaseLineDto>? Lines, System.Text.Json.JsonElement? CustomFields = null)
{
    public static PurchaseOrderDto Of(PurchaseOrder o, bool withLines = true) => new(o.Id, o.Number, o.Status, o.SupplierId, o.SupplierNumber, o.SupplierName,
        o.CustomerAccount, o.OrderDate, o.ExpectedDate, o.SupplierReference, o.Notes, o.Currency, o.NetTotal, o.VatTotal, o.GrossTotal,
        withLines ? [.. o.Lines.OrderBy(l => l.Position).Select(PurchaseLineDto.Of)] : null, MatBiz.Sdk.Contracts.CustomFieldPost.Element(o.CustomValues));
}

public sealed record PurchaseOrderPage(IReadOnlyList<PurchaseOrderDto> Items, int Page, int PageSize, int Total);

public sealed record CancelInput(string? Reason);

/// <summary>The REST API of purchasing (below <c>/api/v1/purchasing</c>): orders, lines, placing, goods receipts, cancelling.</summary>
public static class PurchasingApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/orders", ListAsync).RequirePermission(PurchasingModule.Permissions.Read)
            .WithName("purchasing.orders.list").WithSummary("Bestellungen (status, supplierId, q, page, pageSize), ohne Positionen.");
        api.MapGet("/orders/{id:long}", async (long id, PurchasingService p, CancellationToken ct) => await p.FindAsync(id, ct) is { } o ? Results.Ok(PurchaseOrderDto.Of(o)) : NotFound())
            .RequirePermission(PurchasingModule.Permissions.Read).Produces<PurchaseOrderDto>()
            .WithName("purchasing.orders.get").WithSummary("Eine Bestellung mit Positionen lesen.");
        api.MapPost("/orders", CreateAsync).RequirePermission(PurchasingModule.Permissions.Write)
            .WithName("purchasing.orders.create").WithSummary("Eine Bestellung anlegen (Kopf; die Nummer vergibt MatBiz).");
        api.MapPost("/orders/{id:long}/lines", AddLineAsync).RequirePermission(PurchasingModule.Permissions.Write)
            .WithName("purchasing.lines.create").WithSummary("Eine Position anfügen (mit productId: Preis und Artikelnummer des Lieferanten).");
        api.MapPost("/orders/{id:long}/place", PlaceAsync).RequirePermission(PurchasingModule.Permissions.Write)
            .WithName("purchasing.orders.place").WithSummary("Die Bestellung als bestellt markieren.");
        api.MapPost("/orders/{id:long}/cancel", CancelAsync).RequirePermission(PurchasingModule.Permissions.Write)
            .WithName("purchasing.orders.cancel").WithSummary("Die Bestellung stornieren (reason).");
        api.MapPost("/orders/{id:long}/receipts", ReceiveAsync).RequirePermission(PurchasingModule.Permissions.Receive)
            .WithName("purchasing.receipts.create").WithSummary("Einen Wareneingang buchen (Mengen je Position).");
    }

    private static async Task<Ok<PurchaseOrderPage>> ListAsync(PurchasingService purchasing, PurchaseStatus? status, long? supplierId, string? q, int? page, int? pageSize, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var number = Math.Max(1, page ?? 1);
        var query = purchasing.Query();
        if (status is { } s)
        {
            query = query.Where(o => o.Status == s);
        }

        if (supplierId is { } id)
        {
            query = query.Where(o => o.SupplierId == id);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = SqlLike.Contains(q);
            query = query.Where(o => EF.Functions.ILike(o.Number, pattern, "\\") || EF.Functions.ILike(o.SupplierName, pattern, "\\"));
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.Id).Skip((number - 1) * size).Take(size).ToListAsync(ct);
        return TypedResults.Ok(new PurchaseOrderPage([.. items.Select(o => PurchaseOrderDto.Of(o, withLines: false))], number, size, total));
    }

    private static async Task<Results<Created<PurchaseOrderDto>, ValidationProblem>> CreateAsync(OrderInput input, PurchasingService purchasing, CancellationToken ct)
    {
        var result = await purchasing.CreateAsync(input, ct);
        return result.Succeeded ? TypedResults.Created($"/api/v1/purchasing/orders/{result.Value!.Id}", PurchaseOrderDto.Of(result.Value)) : Invalid(result.Errors);
    }

    private static async Task<Results<Created<PurchaseOrderDto>, ValidationProblem, ProblemHttpResult>> AddLineAsync(long id, PurchaseLineInput input, PurchasingService purchasing, CancellationToken ct)
    {
        var result = await purchasing.AddLineAsync(id, input, ct);
        if (result.Succeeded)
        {
            return TypedResults.Created($"/api/v1/purchasing/orders/{id}", PurchaseOrderDto.Of((await purchasing.FindAsync(id, ct))!));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound() : Invalid(result.Errors);
    }

    private static async Task<Results<Ok<PurchaseOrderDto>, ValidationProblem, ProblemHttpResult>> PlaceAsync(long id, PurchasingService purchasing, CancellationToken ct)
        => Answer(await purchasing.PlaceAsync(id, ct));

    private static async Task<Results<Ok<PurchaseOrderDto>, ValidationProblem, ProblemHttpResult>> CancelAsync(long id, CancelInput input, PurchasingService purchasing, CancellationToken ct)
        => Answer(await purchasing.CancelAsync(id, input.Reason, ct));

    private static async Task<Results<Ok<PurchaseOrderDto>, ValidationProblem, ProblemHttpResult>> ReceiveAsync(long id, ReceiptInput input, PurchasingService purchasing, CancellationToken ct)
    {
        var result = await purchasing.ReceiveAsync(id, input with { Lines = input.Lines ?? [] }, ct: ct);
        if (result.Succeeded)
        {
            return TypedResults.Ok(PurchaseOrderDto.Of((await purchasing.FindAsync(id, ct))!));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound() : Invalid(result.Errors);
    }

    private static Results<Ok<PurchaseOrderDto>, ValidationProblem, ProblemHttpResult> Answer(ChangeResult<PurchaseOrder> result)
        => result.Succeeded ? TypedResults.Ok(PurchaseOrderDto.Of(result.Value!)) : result.Errors.ContainsKey(string.Empty) ? NotFound() : Invalid(result.Errors);

    private static ProblemHttpResult NotFound() => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Die Bestellung wurde nicht gefunden.");

    private static ValidationProblem Invalid(IReadOnlyDictionary<string, string> errors)
        => TypedResults.ValidationProblem(errors.ToDictionary(e => e.Key.Length == 0 ? e.Key : char.ToLowerInvariant(e.Key[0]) + e.Key[1..], e => new[] { e.Value }),
            title: "Die Eingaben sind nicht gültig.");
}
