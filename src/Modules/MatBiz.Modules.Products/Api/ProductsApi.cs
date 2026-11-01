using System.Text.Json;
using MatBiz.Modules.Products.Data;
using MatBiz.Modules.Products.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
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
    DateTime UpdateDate,
    string? ShortDescription = null,
    string? Manufacturer = null,
    string? ManufacturerNumber = null,
    decimal? LengthCm = null,
    decimal? WidthCm = null,
    decimal? HeightCm = null,
    decimal? PackagingUnit = null,
    string? CustomsTariff = null,
    string? CountryOfOrigin = null,
    IReadOnlyList<ImageDto>? Images = null,
    JsonElement? CustomFields = null,
    long? ParentId = null,
    IReadOnlyDictionary<string, string>? VariantValues = null,
    IReadOnlyList<VariantOption>? VariantOptions = null,
    IReadOnlyList<ProductPriceDto>? Prices = null,
    string? Condition = null,
    string? ConditionNote = null,
    string? SerialNumber = null,
    bool IsUnique = false,
    bool MarginScheme = false,
    decimal? CompareAtPrice = null,
    string? Handle = null,
    string? SeoTitle = null,
    string? SeoDescription = null)
{
    public static ProductDto Of(Product p, ProductService products)
    {
        var purchase = products.SeesPurchasePrices;
        return new(p.Id, p.Number, p.Kind, p.Status, p.Name, p.Description, p.CategoryId, p.Category?.Name, p.Unit, p.SalesPrice, ProductService.Gross(p), p.VatRate,
            purchase ? p.PurchasePrice : null, purchase ? ProductService.Margin(p) : null, products.Currency, p.Gtin, p.WeightKg, p.Tags, p.Remarks,
            DateTime.SpecifyKind(p.CreateDate, DateTimeKind.Utc), DateTime.SpecifyKind(p.UpdateDate, DateTimeKind.Utc), p.ShortDescription, p.Manufacturer, p.ManufacturerNumber,
            p.LengthCm, p.WidthCm, p.HeightCm, p.PackagingUnit, p.CustomsTariff, p.CountryOfOrigin, [.. p.Images.Select(ImageDto.Of)], CustomFieldPost.Element(p.CustomValues),
            p.ParentId, p.ParentId is null ? null : VariantService.ValuesOf(p), p.ParentId is null ? VariantService.OptionsOf(p) : null,
            [.. p.Prices.Select(ProductPriceDto.Of)], p.Condition, p.ConditionNote, p.SerialNumber, p.IsUnique, p.MarginScheme,
            p.CompareAtPrice, p.Handle, p.SeoTitle, p.SeoDescription);
    }
}

/// <summary>A further price: from a quantity on, for a customer group (key of crm.group), for a period.</summary>
public sealed record ProductPriceDto(long Id, decimal MinQuantity, decimal Price, string? CustomerGroup, DateOnly? ValidFrom, DateOnly? ValidTo)
{
    public static ProductPriceDto Of(ProductPrice p) => new(p.Id, p.MinQuantity, p.Price, p.CustomerGroup, p.ValidFrom, p.ValidTo);
}

public sealed record AttachmentDto(long Id, string Title, string FileName, long Size, string Url)
{
    public static AttachmentDto Of(ProductAttachment a) => new(a.Id, a.Title, a.FileName, a.Size, $"/api/v1/products/attachments/{a.Id}");
}

public sealed record RelationDto(long Id, RelationKind Kind, long RelatedId, string? RelatedNumber, string? RelatedName);

/// <summary>A picture of an article; <see cref="Url"/> serves it (same rights as the article).</summary>
public sealed record ImageDto(long Id, string FileName, string ContentType, long Size, string? AltText, bool IsMain, string Url)
{
    public static ImageDto Of(ProductImage i) => new(i.Id, i.FileName, i.ContentType, i.Size, i.AltText, i.IsMain, $"/api/v1/products/images/{i.Id}");
}

public sealed record ProductPage(IReadOnlyList<ProductDto> Items, int Page, int PageSize, int Total);

public sealed record CategoryDto(long Id, string Name, string? Description, int SortOrder, long? ParentId = null, string? ImageUrl = null)
{
    public static CategoryDto Of(ProductCategory c)
        => new(c.Id, c.Name, c.Description, c.SortOrder, c.ParentId, c.ImageKey is null ? null : $"/api/v1/products/categories/{c.Id}/image");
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

        api.MapGet("/images/{id:long}", async Task<IResult> (long id, ProductService products, HttpContext http, CancellationToken ct) =>
                await products.FindImageAsync(id, ct) is { } image && products.OpenImage(image.StorageKey) is { } stream
                    ? Picture(http, stream, image.ContentType)
                    : TypedResults.NotFound())
            .RequirePermission(ProductsModule.Permissions.Read)
            .WithName("products.images.get")
            .WithSummary("Ein Bild eines Artikels (JPEG, PNG, WebP oder GIF).");

        api.MapPost("/products/{id:long}/images", async Task<Results<Created<ImageDto>, ValidationProblem, ProblemHttpResult>> (long id, IFormFile file, ProductService products,
                CancellationToken ct, [FromForm] string? altText = null) =>
            {
                await using var content = file.OpenReadStream();
                var result = await products.AddImageAsync(id, content, file.FileName, altText, ct);
                return result.Succeeded ? TypedResults.Created($"/api/v1/products/images/{result.Value!.Id}", ImageDto.Of(result.Value))
                    : result.Errors.ContainsKey(string.Empty) ? NotFound("Der Artikel") : Invalid(result.Errors);
            })
            .RequirePermission(ProductsModule.Permissions.Write)
            .DisableAntiforgery()
            .WithName("products.images.create")
            .WithSummary("Ein Bild hochladen (multipart/form-data, Feld file; höchstens 5 MB; das erste wird Hauptbild).");

        api.MapGet("/products/{id:long}/variants", async (long id, ProductService products, VariantService variants, CancellationToken ct)
                => TypedResults.Ok((await variants.VariantsAsync(id, ct)).Select(v => ProductDto.Of(v, products)).ToList()))
            .RequirePermission(ProductsModule.Permissions.Read)
            .WithName("products.variants.list")
            .WithSummary("Die Varianten eines Artikels (jede ein vollwertiger Artikel).");

        api.MapPut("/products/{id:long}/variant-options", async Task<Results<Ok<ProductDto>, ValidationProblem>> (long id, VariantOptionsInput input, ProductService products,
                VariantService variants, CancellationToken ct) =>
                await variants.SetOptionsAsync(id, input.Options, ct) is { } error
                    ? Invalid(new Dictionary<string, string> { ["Options"] = error })
                    : TypedResults.Ok(ProductDto.Of((await products.FindAsync(id, ct))!, products)))
            .RequirePermission(ProductsModule.Permissions.Write)
            .WithName("products.variants.options")
            .WithSummary("Die Merkmale der Varianten setzen (z. B. Größe: S, M, L; Farbe: Rot, Blau).");

        api.MapPost("/products/{id:long}/variants", async Task<Results<Ok<List<ProductDto>>, ValidationProblem>> (long id, ProductService products, VariantService variants,
                CancellationToken ct) =>
            {
                var (_, error) = await variants.GenerateAsync(id, ct);
                return error is not null
                    ? Invalid(new Dictionary<string, string> { ["Options"] = error })
                    : TypedResults.Ok((await variants.VariantsAsync(id, ct)).Select(v => ProductDto.Of(v, products)).ToList());
            })
            .RequirePermission(ProductsModule.Permissions.Write)
            .WithName("products.variants.generate")
            .WithSummary("Die fehlenden Varianten aus den Merkmalen anlegen (übernimmt Preise und Stammdaten des Artikels).");

        api.MapPost("/products/{id:long}/prices", async Task<Results<Created<ProductPriceDto>, ValidationProblem, ProblemHttpResult>> (long id, ProductPriceInput input, PricingService pricing,
                CancellationToken ct) =>
            {
                var result = await pricing.AddAsync(id, input, ct);
                return result.Succeeded ? TypedResults.Created($"/api/v1/products/products/{id}", ProductPriceDto.Of(result.Value!))
                    : result.Errors.ContainsKey(string.Empty) ? NotFound("Der Artikel") : Invalid(result.Errors);
            })
            .RequirePermission(ProductsModule.Permissions.Write)
            .WithName("products.prices.create")
            .WithSummary("Einen Staffel- oder Kundengruppenpreis anlegen (minQuantity, price, customerGroup, validFrom, validTo).");

        api.MapDelete("/products/{id:long}/prices/{priceId:long}", async Task<Results<NoContent, ProblemHttpResult>> (long id, long priceId, PricingService pricing, CancellationToken ct)
                => await pricing.RemoveAsync(id, priceId, ct) ? TypedResults.NoContent() : NotFound("Der Preis"))
            .RequirePermission(ProductsModule.Permissions.Write)
            .WithName("products.prices.delete")
            .WithSummary("Einen Staffel- oder Kundengruppenpreis entfernen.");

        api.MapGet("/products/{id:long}/relations", async (long id, RelationService relations, CancellationToken ct)
                => TypedResults.Ok((await relations.OfAsync(id, ct)).Select(r => new RelationDto(r.Id, r.Kind, r.RelatedId, r.Related?.Number, r.Related?.Name)).ToList()))
            .RequirePermission(ProductsModule.Permissions.Read)
            .WithName("products.relations.list")
            .WithSummary("Zubehör, Alternativen und Ersatzteile eines Artikels.");

        api.MapPost("/products/{id:long}/relations", async Task<Results<Created<RelationDto>, ValidationProblem, ProblemHttpResult>> (long id, RelationInput input,
                RelationService relations, CancellationToken ct) =>
            {
                var result = await relations.AddAsync(id, input, ct);
                return result.Succeeded ? TypedResults.Created($"/api/v1/products/products/{id}/relations", new RelationDto(result.Value!.Id, result.Value.Kind, result.Value.RelatedId, null, null))
                    : result.Errors.ContainsKey(string.Empty) ? NotFound("Der Artikel") : Invalid(result.Errors);
            })
            .RequirePermission(ProductsModule.Permissions.Write)
            .WithName("products.relations.create")
            .WithSummary("Zubehör, eine Alternative oder ein Ersatzteil zuordnen (relatedId, kind).");

        api.MapGet("/attachments/{id:long}", async Task<IResult> (long id, AttachmentService attachments, HttpContext http, CancellationToken ct) =>
            {
                if (await attachments.FindAsync(id, ct) is not { } a || attachments.Open(a) is not { } stream)
                {
                    return TypedResults.NotFound();
                }

                http.Response.Headers["X-Content-Type-Options"] = "nosniff";
                return TypedResults.File(stream, "application/pdf", a.FileName);
            })
            .RequirePermission(ProductsModule.Permissions.Read)
            .WithName("products.attachments.get")
            .WithSummary("Ein Anhang eines Artikels (PDF, als Download).");

        api.MapPost("/products/{id:long}/attachments", async Task<Results<Created<AttachmentDto>, ValidationProblem, ProblemHttpResult>> (long id, IFormFile file,
                AttachmentService attachments, CancellationToken ct, [FromForm] string? title = null) =>
            {
                await using var content = file.OpenReadStream();
                var result = await attachments.AddAsync(id, content, file.FileName, title, ct);
                return result.Succeeded ? TypedResults.Created($"/api/v1/products/attachments/{result.Value!.Id}", AttachmentDto.Of(result.Value))
                    : result.Errors.ContainsKey(string.Empty) ? NotFound("Der Artikel") : Invalid(result.Errors);
            })
            .RequirePermission(ProductsModule.Permissions.Write)
            .DisableAntiforgery()
            .WithName("products.attachments.create")
            .WithSummary("Ein Datenblatt hochladen (multipart/form-data, Feld file, optional title; nur PDF, höchstens 20 MB).");

        api.MapGet("/categories/{id:long}/image", async Task<IResult> (long id, ProductService products, HttpContext http, CancellationToken ct) =>
                await products.FindCategoryAsync(id, ct) is { ImageKey: { } key, ImageType: { } type } && products.OpenImage(key) is { } stream
                    ? Picture(http, stream, type)
                    : TypedResults.NotFound())
            .RequirePermission(ProductsModule.Permissions.Read)
            .WithName("products.categories.image")
            .WithSummary("Das Bild einer Kategorie.");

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

    /// <summary>A picture: private to the signed-in tenant, cached by the browser for a day, never sniffed as something else.</summary>
    private static IResult Picture(HttpContext http, Stream stream, string contentType)
    {
        http.Response.Headers.CacheControl = "private, max-age=86400";
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return TypedResults.Stream(stream, contentType);
    }

    private static ProblemHttpResult NotFound(string what) => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: $"{what} wurde nicht gefunden.");

    private static ValidationProblem Invalid(IReadOnlyDictionary<string, string> errors)
        => TypedResults.ValidationProblem(errors.ToDictionary(e => Camel(e.Key), e => new[] { e.Value }), title: "Die Eingaben sind nicht gültig.");

    private static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
