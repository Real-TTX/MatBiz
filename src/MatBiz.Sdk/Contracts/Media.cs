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
