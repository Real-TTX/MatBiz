using MatBiz.Modules.Products.Data;
using MatBiz.Modules.Products.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Products.Api;

/// <summary>
/// An article as the API shows it (version 1 of the contract: fields may be added, never renamed or removed).
/// <c>PurchasePrice</c> and <c>Margin</c> are null for callers without the right "Einkaufspreise".
/// </summary>
public sealed record ProductDto(
    long Id,
    string Number,
    ProductKind Kind,
    ProductStatus Status,
    string Name,
    string? Description,
    long? CategoryId,
    string? Category,
    string Unit,
    decimal? SalesPrice,
    decimal? GrossPrice,
    decimal VatRate,
    decimal? PurchasePrice,
    decimal? Margin,
    string Currency,
    string? Gtin,
    decimal? WeightKg,
    IReadOnlyList<string> Tags,
    string? Remarks,
    DateTime CreateDate,
    DateTime UpdateDate)
{
    public static ProductDto Of(Product p, ProductService products)
    {
        var purchase = products.SeesPurchasePrices;
        return new(p.Id, p.Number, p.Kind, p.Status, p.Name, p.Description, p.CategoryId, p.Category?.Name, p.Unit, p.SalesPrice, ProductService.Gross(p), p.VatRate,
            purchase ? p.PurchasePrice : null, purchase ? ProductService.Margin(p) : null, products.Currency, p.Gtin, p.WeightKg, p.Tags, p.Remarks,
            DateTime.SpecifyKind(p.CreateDate, DateTimeKind.Utc), DateTime.SpecifyKind(p.UpdateDate, DateTimeKind.Utc));
    }
}

public sealed record ProductPage(IReadOnlyList<ProductDto> Items, int Page, int PageSize, int Total);

public sealed record CategoryDto(long Id, string Name, string? Description, int SortOrder)
{
    public static CategoryDto Of(ProductCategory c) => new(c.Id, c.Name, c.Description, c.SortOrder);
}

/// <summary>
/// The REST API of the articles (below <c>/api/v1/products</c>; the platform has put the module's tag, the sign-in and the switch per tenant on the group).
/// Every endpoint names the right it needs; errors are problem details with the field names of the request.
/// </summary>
public static class ProductsApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/products", ListAsync)
            .RequirePermission(ProductsModule.Permissions.Read)
            .WithName("products.products.list")
            .WithSummary("Artikel suchen und blättern (q, status, kind, categoryId, page, pageSize).");

        api.MapGet("/products/{id:long}", GetAsync)
            .RequirePermission(ProductsModule.Permissions.Read)
            .WithName("products.products.get")
            .WithSummary("Einen Artikel lesen.");

        api.MapPost("/products", CreateAsync)
            .RequirePermission(ProductsModule.Permissions.Write)
            .WithName("products.products.create")
            .WithSummary("Einen Artikel anlegen; die Artikelnummer vergibt MatBiz.");

        api.MapPut("/products/{id:long}", UpdateAsync)
            .RequirePermission(ProductsModule.Permissions.Write)
            .WithName("products.products.update")
            .WithSummary("Einen Artikel ändern (alle Felder; den Einkaufspreis nur mit dem Recht dazu).");

        api.MapDelete("/products/{id:long}", DeleteAsync)
            .RequirePermission(ProductsModule.Permissions.Delete)
            .WithName("products.products.delete")
            .WithSummary("Einen Artikel löschen.");

        api.MapGet("/categories", CategoriesAsync)
            .RequirePermission(ProductsModule.Permissions.Read)
            .WithName("products.categories.list")
            .WithSummary("Die Kategorien in ihrer Reihenfolge.");

        api.MapPost("/categories", CreateCategoryAsync)
            .RequirePermission(ProductsModule.Permissions.Write)
            .WithName("products.categories.create")
            .WithSummary("Eine Kategorie anlegen.");
    }

    private static async Task<Ok<ProductPage>> ListAsync(
        ProductService products, string? q, ProductStatus? status, ProductKind? kind, long? categoryId, int? page, int? pageSize, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var number = Math.Max(1, page ?? 1);
        var query = products.Query();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = SqlLike.Contains(q);
            query = query.Where(p => EF.Functions.ILike(p.Name, pattern, "\\") || EF.Functions.ILike(p.Number, pattern, "\\") || (p.Gtin != null && EF.Functions.ILike(p.Gtin, pattern, "\\")));
        }

        if (status is { } s)
        {
            query = query.Where(p => p.Status == s);
        }

        if (kind is { } k)
        {
            query = query.Where(p => p.Kind == k);
        }

        if (categoryId is { } c)
        {
            query = query.Where(p => p.CategoryId == c);
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(p => p.Name).ThenBy(p => p.Id).Skip((number - 1) * size).Take(size).ToListAsync(ct);
        return TypedResults.Ok(new ProductPage([.. items.Select(p => ProductDto.Of(p, products))], number, size, total));
    }

    private static async Task<Results<Ok<ProductDto>, ProblemHttpResult>> GetAsync(long id, ProductService products, CancellationToken ct)
        => await products.FindAsync(id, ct) is { } p ? TypedResults.Ok(ProductDto.Of(p, products)) : NotFound("Der Artikel");

    private static async Task<Results<Created<ProductDto>, ValidationProblem>> CreateAsync(ProductInput input, ProductService products, CancellationToken ct)
    {
        var result = await products.CreateAsync(input, ct);
        return result.Succeeded
            ? TypedResults.Created($"/api/v1/products/products/{result.Value!.Id}", ProductDto.Of(result.Value, products))
            : Invalid(result.Errors);
    }

    private static async Task<Results<Ok<ProductDto>, ValidationProblem, ProblemHttpResult>> UpdateAsync(long id, ProductInput input, ProductService products, CancellationToken ct)
    {
        var result = await products.UpdateAsync(id, input, ct);
        if (result.Succeeded)
        {
            return TypedResults.Ok(ProductDto.Of(result.Value!, products));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound("Der Artikel") : Invalid(result.Errors);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(long id, ProductService products, CancellationToken ct)
        => await products.DeleteAsync(id, ct) ? TypedResults.NoContent() : NotFound("Der Artikel");

    private static async Task<Ok<List<CategoryDto>>> CategoriesAsync(ProductService products, CancellationToken ct)
        => TypedResults.Ok((await products.CategoriesAsync(ct)).Select(CategoryDto.Of).ToList());

    private static async Task<Results<Created<CategoryDto>, ValidationProblem>> CreateCategoryAsync(CategoryInput input, ProductService products, CancellationToken ct)
    {
        var result = await products.SaveCategoryAsync(null, input, ct);
        return result.Succeeded
            ? TypedResults.Created($"/api/v1/products/categories/{result.Value!.Id}", CategoryDto.Of(result.Value))
            : Invalid(result.Errors);
    }

    private static ProblemHttpResult NotFound(string what) => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: $"{what} wurde nicht gefunden.");

    private static ValidationProblem Invalid(IReadOnlyDictionary<string, string> errors)
        => TypedResults.ValidationProblem(errors.ToDictionary(e => Camel(e.Key), e => new[] { e.Value }), title: "Die Eingaben sind nicht gültig.");

    private static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
