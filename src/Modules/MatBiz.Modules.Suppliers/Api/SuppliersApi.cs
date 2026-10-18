using MatBiz.Modules.Suppliers.Data;
using MatBiz.Modules.Suppliers.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Suppliers.Api;

/// <summary>A supplier as the API shows it (version 1 of the contract: fields may be added, never renamed or removed).</summary>
public sealed record SupplierDto(
    long Id,
    string Number,
    SupplierStatus Status,
    string Name,
    string? ContactName,
    string? Email,
    string? Phone,
    string? Website,
    string? Street,
    string? PostalCode,
    string? City,
    string? Country,
    string? VatId,
    string? CustomerAccount,
    int PaymentTermDays,
    string? BlockReason,
    IReadOnlyList<string> Tags,
    string? Remarks,
    DateTime CreateDate,
    DateTime UpdateDate,
    long? CompanyId = null,
    string? CompanyName = null,
    System.Text.Json.JsonElement? CustomFields = null)
{
    public static SupplierDto Of(Supplier s) => new(s.Id, s.Number, s.Status, s.Name, s.ContactName, s.Email, s.Phone, s.Website, s.Street, s.PostalCode, s.City,
        s.Country, s.VatId, s.CustomerAccount, s.PaymentTermDays, s.BlockReason, s.Tags, s.Remarks,
        DateTime.SpecifyKind(s.CreateDate, DateTimeKind.Utc), DateTime.SpecifyKind(s.UpdateDate, DateTimeKind.Utc), s.CompanyId, s.CompanyName,
        MatBiz.Sdk.Contracts.CustomFieldPost.Element(s.CustomValues));
}

public sealed record SupplierPage(IReadOnlyList<SupplierDto> Items, int Page, int PageSize, int Total);

/// <summary>A purchase price; <c>ProductNumber</c> and <c>ProductName</c> come from the read model of the articles.</summary>
public sealed record PriceDto(long Id, long SupplierId, long ProductId, string? ProductNumber, string? ProductName, string? SupplierSku, decimal Price,
    decimal MinQuantity, int? LeadTimeDays, bool IsPreferred)
{
    public static PriceDto Of(SupplierPrice p, ProductRef? product)
        => new(p.Id, p.SupplierId, p.ProductId, product?.Number, product?.Name, p.SupplierSku, p.Price, p.MinQuantity, p.LeadTimeDays, p.IsPreferred);
}

/// <summary>
/// The REST API of the suppliers (below <c>/api/v1/suppliers</c>; the platform has put the module's tag, the sign-in and the switch per tenant on the
/// group). The prices need their own right "Einkaufskonditionen".
/// </summary>
public static class SuppliersApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/suppliers", ListAsync)
            .RequirePermission(SuppliersModule.Permissions.Read)
            .WithName("suppliers.suppliers.list")
            .WithSummary("Lieferanten suchen und blättern (q, status, page, pageSize).");

        api.MapGet("/suppliers/{id:long}", GetAsync)
            .RequirePermission(SuppliersModule.Permissions.Read)
            .WithName("suppliers.suppliers.get")
            .WithSummary("Einen Lieferanten lesen.");

        api.MapPost("/suppliers", CreateAsync)
            .RequirePermission(SuppliersModule.Permissions.Write)
            .WithName("suppliers.suppliers.create")
            .WithSummary("Einen Lieferanten anlegen; die Lieferantennummer vergibt MatBiz.");

        api.MapPut("/suppliers/{id:long}", UpdateAsync)
            .RequirePermission(SuppliersModule.Permissions.Write)
            .WithName("suppliers.suppliers.update")
            .WithSummary("Einen Lieferanten ändern (alle Felder).");

        api.MapDelete("/suppliers/{id:long}", DeleteAsync)
            .RequirePermission(SuppliersModule.Permissions.Delete)
            .WithName("suppliers.suppliers.delete")
            .WithSummary("Einen Lieferanten mit seinen Einkaufspreisen löschen.");

        api.MapGet("/suppliers/{id:long}/prices", PricesAsync)
            .RequirePermission(SuppliersModule.Permissions.Prices)
            .WithName("suppliers.prices.list")
            .WithSummary("Die Einkaufspreise eines Lieferanten.");

        api.MapPost("/suppliers/{id:long}/prices", AddPriceAsync)
            .RequirePermission(SuppliersModule.Permissions.Prices)
            .WithName("suppliers.prices.create")
            .WithSummary("Einen Einkaufspreis für einen Artikel anlegen.");

        api.MapGet("/products/{productId:long}/sources", SourcesAsync)
            .RequirePermission(SuppliersModule.Permissions.Prices)
            .WithName("suppliers.sources.list")
            .WithSummary("Wer einen Artikel liefert, günstigster Preis zuerst.");
    }

    private static async Task<Ok<SupplierPage>> ListAsync(SupplierService suppliers, string? q, SupplierStatus? status, int? page, int? pageSize, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var number = Math.Max(1, page ?? 1);
        var query = suppliers.Query();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = SqlLike.Contains(q);
            query = query.Where(s => EF.Functions.ILike(s.Name, pattern, "\\") || EF.Functions.ILike(s.Number, pattern, "\\") || (s.Email != null && EF.Functions.ILike(s.Email, pattern, "\\")));
        }

        if (status is { } st)
        {
            query = query.Where(s => s.Status == st);
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(s => s.Name).ThenBy(s => s.Id).Skip((number - 1) * size).Take(size).ToListAsync(ct);
        return TypedResults.Ok(new SupplierPage([.. items.Select(SupplierDto.Of)], number, size, total));
    }

    private static async Task<Results<Ok<SupplierDto>, ProblemHttpResult>> GetAsync(long id, SupplierService suppliers, CancellationToken ct)
        => await suppliers.FindAsync(id, ct) is { } s ? TypedResults.Ok(SupplierDto.Of(s)) : NotFound("Der Lieferant");

    private static async Task<Results<Created<SupplierDto>, ValidationProblem>> CreateAsync(SupplierInput input, SupplierService suppliers, CancellationToken ct)
    {
        var result = await suppliers.CreateAsync(input, ct);
        return result.Succeeded
            ? TypedResults.Created($"/api/v1/suppliers/suppliers/{result.Value!.Id}", SupplierDto.Of(result.Value))
            : Invalid(result.Errors);
    }

    private static async Task<Results<Ok<SupplierDto>, ValidationProblem, ProblemHttpResult>> UpdateAsync(long id, SupplierInput input, SupplierService suppliers, CancellationToken ct)
    {
        var result = await suppliers.UpdateAsync(id, input, ct);
        if (result.Succeeded)
        {
            return TypedResults.Ok(SupplierDto.Of(result.Value!));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound("Der Lieferant") : Invalid(result.Errors);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(long id, SupplierService suppliers, CancellationToken ct)
        => await suppliers.DeleteAsync(id, ct) ? TypedResults.NoContent() : NotFound("Der Lieferant");

    private static async Task<Results<Ok<List<PriceDto>>, ProblemHttpResult>> PricesAsync(long id, SupplierService suppliers, CancellationToken ct)
    {
        if (await suppliers.FindAsync(id, ct) is null)
        {
            return NotFound("Der Lieferant");
        }

        return TypedResults.Ok((await suppliers.PricesAsync(id, ct)).Select(x => PriceDto.Of(x.Price, x.Product)).ToList());
    }

    private static async Task<Results<Created<PriceDto>, ValidationProblem, ProblemHttpResult>> AddPriceAsync(long id, PriceInput input, SupplierService suppliers, CancellationToken ct)
    {
        var result = await suppliers.SavePriceAsync(id, null, input, ct);
        if (!result.Succeeded)
        {
            return result.Errors.ContainsKey(string.Empty) ? NotFound("Der Lieferant") : Invalid(result.Errors);
        }

        var products = await suppliers.ProductsAsync([result.Value!.ProductId], ct);
        return TypedResults.Created($"/api/v1/suppliers/suppliers/{id}/prices", PriceDto.Of(result.Value, products.GetValueOrDefault(result.Value.ProductId)));
    }

    private static async Task<Ok<List<PriceDto>>> SourcesAsync(long productId, SupplierService suppliers, CancellationToken ct)
    {
        var products = await suppliers.ProductsAsync([productId], ct);
        var product = products.GetValueOrDefault(productId);
        return TypedResults.Ok((await suppliers.SourcesAsync(productId, ct)).Select(x => PriceDto.Of(x.Price, product)).ToList());
    }

    private static ProblemHttpResult NotFound(string what) => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: $"{what} wurde nicht gefunden.");

    private static ValidationProblem Invalid(IReadOnlyDictionary<string, string> errors)
        => TypedResults.ValidationProblem(errors.ToDictionary(e => Camel(e.Key), e => new[] { e.Value }), title: "Die Eingaben sind nicht gültig.");

    private static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
