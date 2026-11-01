using MatBiz.Modules.Sales.Data;
using MatBiz.Modules.Sales.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Sales.Api;

public sealed record LineDto(long Id, int Position, long? ProductId, string? ProductNumber, string Description, decimal Quantity, string Unit, decimal UnitPrice,
    decimal DiscountPercent, decimal VatRate, decimal NetAmount, bool MarginScheme = false)
{
    public static LineDto Of(SalesLine l) => new(l.Id, l.Position, l.ProductId, l.ProductNumber, l.Description, l.Quantity, l.Unit, l.UnitPrice, l.DiscountPercent, l.VatRate, l.NetAmount,
        l.MarginScheme);
}

/// <summary>A quote or an order as the API shows it (version 1 of the contract: fields may be added, never renamed or removed).</summary>
public sealed record DocumentDto(
    long Id,
    SalesKind Kind,
    string Number,
    SalesStatus Status,
    long CustomerId,
    string CustomerNumber,
    string CustomerName,
    string? Street,
    string? PostalCode,
    string? City,
    string? Country,
    DateOnly DocumentDate,
    DateOnly? ValidUntil,
    DateOnly? DeliveryDate,
    string? CustomerReference,
    string? Terms,
    string Currency,
    decimal NetTotal,
    decimal VatTotal,
    decimal GrossTotal,
    long? SourceId,
    IReadOnlyList<LineDto>? Lines,
    string? AddressAddition = null,
    string? ShippingName = null,
    string? ShippingStreet = null,
    string? ShippingPostalCode = null,
    string? ShippingCity = null,
    string? ShippingCountry = null,
    string? ContactName = null,
    string? ContactEmail = null,
    System.Text.Json.JsonElement? CustomFields = null)
{
    public static DocumentDto Of(SalesDocument d, bool withLines = true) => new(d.Id, d.Kind, d.Number, d.Status, d.CustomerId, d.CustomerNumber, d.CustomerName,
        d.Street, d.PostalCode, d.City, d.Country, d.DocumentDate, d.ValidUntil, d.DeliveryDate, d.CustomerReference, d.Terms, d.Currency,
        d.NetTotal, d.VatTotal, d.GrossTotal, d.SourceId, withLines ? [.. d.Lines.OrderBy(l => l.Position).Select(LineDto.Of)] : null,
        d.AddressAddition, d.ShippingName, d.ShippingStreet, d.ShippingPostalCode, d.ShippingCity, d.ShippingCountry,
        d.ContactName, d.ContactEmail, MatBiz.Sdk.Contracts.CustomFieldPost.Element(d.CustomValues));
}

public sealed record DocumentPage(IReadOnlyList<DocumentDto> Items, int Page, int PageSize, int Total);

public sealed record StatusInput(SalesStatus Status, string? Reason);

/// <summary>The REST API of quotes and orders (below <c>/api/v1/sales</c>): the head, the lines, the states.</summary>
public static class SalesApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/documents", ListAsync).RequirePermission(SalesModule.Permissions.Read)
            .WithName("sales.documents.list").WithSummary("Angebote und Aufträge (kind, status, customerId, q, page, pageSize), ohne Positionen.");
        api.MapGet("/documents/{id:long}", GetAsync).RequirePermission(SalesModule.Permissions.Read)
            .WithName("sales.documents.get").WithSummary("Einen Beleg mit Positionen lesen.");
        api.MapPost("/quotes", (DocumentInput input, SalesService sales, CancellationToken ct) => CreateAsync(SalesKind.Quote, input, sales, ct)).RequirePermission(SalesModule.Permissions.Write)
            .WithName("sales.quotes.create").WithSummary("Ein Angebot anlegen (Kopf; die Nummer vergibt MatBiz).");
        api.MapPost("/orders", (DocumentInput input, SalesService sales, CancellationToken ct) => CreateAsync(SalesKind.Order, input, sales, ct)).RequirePermission(SalesModule.Permissions.Write)
            .WithName("sales.orders.create").WithSummary("Einen Auftrag anlegen (Kopf).");
        api.MapPut("/documents/{id:long}", UpdateAsync).RequirePermission(SalesModule.Permissions.Write)
            .WithName("sales.documents.update").WithSummary("Den Kopf eines Entwurfs oder offenen Auftrags ändern.");
        api.MapPost("/documents/{id:long}/lines", AddLineAsync).RequirePermission(SalesModule.Permissions.Write)
            .WithName("sales.lines.create").WithSummary("Eine Position anfügen (mit productId: Text, Einheit, Preis und MwSt. vom Artikel).");
        api.MapDelete("/documents/{id:long}/lines/{lineId:long}", RemoveLineAsync).RequirePermission(SalesModule.Permissions.Write)
            .WithName("sales.lines.delete").WithSummary("Eine Position entfernen.");
        api.MapPost("/documents/{id:long}/status", StatusAsync).RequirePermission(SalesModule.Permissions.Write)
            .WithName("sales.documents.status").WithSummary("Den Status setzen (Sent, Accepted, Rejected, Confirmed, Completed, Cancelled mit reason).");
        api.MapPost("/quotes/{id:long}/order", OrderAsync).RequirePermission(SalesModule.Permissions.Write)
            .WithName("sales.quotes.order").WithSummary("Aus einem versendeten oder angenommenen Angebot einen Auftrag machen.");
    }

    private static async Task<Ok<DocumentPage>> ListAsync(SalesService sales, SalesKind? kind, SalesStatus? status, long? customerId, string? q, int? page, int? pageSize, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var number = Math.Max(1, page ?? 1);
        var query = sales.Query();
        if (kind is { } k)
        {
            query = query.Where(d => d.Kind == k);
        }

        if (status is { } s)
        {
            query = query.Where(d => d.Status == s);
        }

        if (customerId is { } c)
        {
            query = query.Where(d => d.CustomerId == c);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = SqlLike.Contains(q);
            query = query.Where(d => EF.Functions.ILike(d.Number, pattern, "\\") || EF.Functions.ILike(d.CustomerName, pattern, "\\"));
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(d => d.DocumentDate).ThenByDescending(d => d.Id).Skip((number - 1) * size).Take(size).ToListAsync(ct);
        return TypedResults.Ok(new DocumentPage([.. items.Select(d => DocumentDto.Of(d, withLines: false))], number, size, total));
    }

    private static async Task<Results<Ok<DocumentDto>, ProblemHttpResult>> GetAsync(long id, SalesService sales, CancellationToken ct)
        => await sales.FindAsync(id, ct) is { } d ? TypedResults.Ok(DocumentDto.Of(d)) : NotFound();

    private static async Task<Results<Created<DocumentDto>, ValidationProblem>> CreateAsync(SalesKind kind, DocumentInput input, SalesService sales, CancellationToken ct)
    {
        var result = await sales.CreateAsync(kind, input, ct);
        return result.Succeeded ? TypedResults.Created($"/api/v1/sales/documents/{result.Value!.Id}", DocumentDto.Of(result.Value)) : Invalid(result.Errors);
    }

    private static async Task<Results<Ok<DocumentDto>, ValidationProblem, ProblemHttpResult>> UpdateAsync(long id, DocumentInput input, SalesService sales, CancellationToken ct)
    {
        var result = await sales.UpdateAsync(id, input, ct);
        if (result.Succeeded)
        {
            return TypedResults.Ok(DocumentDto.Of((await sales.FindAsync(id, ct))!));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound() : Invalid(result.Errors);
    }

    private static async Task<Results<Created<DocumentDto>, ValidationProblem, ProblemHttpResult>> AddLineAsync(long id, LineInput input, SalesService sales, CancellationToken ct)
    {
        var result = await sales.SaveLineAsync(id, null, input, ct);
        if (result.Succeeded)
        {
            return TypedResults.Created($"/api/v1/sales/documents/{id}", DocumentDto.Of((await sales.FindAsync(id, ct))!));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound() : Invalid(result.Errors);
    }

    private static async Task<Results<Ok<DocumentDto>, ProblemHttpResult>> RemoveLineAsync(long id, long lineId, SalesService sales, CancellationToken ct)
        => await sales.RemoveLineAsync(id, lineId, ct) is { } error
            ? TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: error)
            : TypedResults.Ok(DocumentDto.Of((await sales.FindAsync(id, ct))!));

    private static async Task<Results<Ok<DocumentDto>, ValidationProblem, ProblemHttpResult>> StatusAsync(long id, StatusInput input, SalesService sales, CancellationToken ct)
    {
        var result = await sales.SetStatusAsync(id, input.Status, input.Reason, ct);
        if (result.Succeeded)
        {
            return TypedResults.Ok(DocumentDto.Of(result.Value!));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound() : Invalid(result.Errors);
    }

    private static async Task<Results<Created<DocumentDto>, ValidationProblem, ProblemHttpResult>> OrderAsync(long id, SalesService sales, CancellationToken ct)
    {
        var result = await sales.CreateOrderAsync(id, ct);
        if (result.Succeeded)
        {
            return TypedResults.Created($"/api/v1/sales/documents/{result.Value!.Id}", DocumentDto.Of(result.Value));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound() : Invalid(result.Errors);
    }

    private static ProblemHttpResult NotFound() => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Der Beleg wurde nicht gefunden.");

    private static ValidationProblem Invalid(IReadOnlyDictionary<string, string> errors)
        => TypedResults.ValidationProblem(errors.ToDictionary(e => e.Key.Length == 0 ? e.Key : char.ToLowerInvariant(e.Key[0]) + e.Key[1..], e => new[] { e.Value }),
            title: "Die Eingaben sind nicht gültig.");
}
