namespace MatBiz.Sdk.Contracts;

/// <summary>
/// The pictures of articles for other modules that have to hand the bytes on (the sales channels upload them to Shopify or eBay). The module
/// "products" owns the pictures and registers this service; it answers only for the active tenant. Ids come from the article events
/// (<c>images</c>). When the module is off, the service is not there: ask for <c>IEnumerable&lt;IProductImages&gt;</c> or handle its absence.
/// </summary>
public interface IProductImages
{
    /// <summary>The picture, or null when it is gone or belongs to another tenant. The caller disposes the stream.</summary>
    Task<ProductImageFile?> OpenAsync(long imageId, CancellationToken ct = default);
}

public sealed record ProductImageFile(Stream Content, string ContentType, string FileName);

/// <summary>
/// Creates articles for another module that brings them in from outside (the sales channels take over the products of a Shopify shop once). The
/// module "products" registers it and applies all its rules (numbering, checks, events); the caller never writes the articles itself.
/// </summary>
public interface IProductCatalog
{
    Task<ProductDraftResult> CreateAsync(ProductDraft draft, CancellationToken ct = default);
}

/// <summary>An article to create. <c>GrossPrice</c> is the final price (under the margin scheme the sales price itself); pictures are read and disposed.</summary>
public sealed record ProductDraft(string Name, string? Description, decimal? GrossPrice, string? Gtin, string? Manufacturer, string? ManufacturerNumber,
    string? Condition = null, bool IsUnique = false, bool MarginScheme = false)
{
    public IReadOnlyList<(Stream Content, string FileName)> Images { get; init; } = [];
}

/// <summary>The new article (id and number), or the reasons it was refused, by field.</summary>
public sealed record ProductDraftResult(long? Id, string? Number, IReadOnlyDictionary<string, string> Errors);
