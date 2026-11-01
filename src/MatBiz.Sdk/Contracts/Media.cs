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

/// <summary>
/// The sales channels of an article, for the page of the article ("Vertriebskanäle" with a check per channel, "Speichern und veröffentlichen"). The
/// module "channels" registers it; when it is off, the article page shows no channels. Keys are the channels' own (<c>Shopify</c>, <c>Ebay</c> …).
/// </summary>
public interface IProductChannels
{
    /// <summary>The channels that are switched on, and those the article is on anyway, with the state of its offer.</summary>
    Task<IReadOnlyList<ProductChannel>> OfAsync(long productId, CancellationToken ct = default);

    /// <summary>
    /// Takes the choice of the page: a checked channel gets an offer (with <paramref name="publish"/> it goes online), an unchecked one ends. Returns
    /// the problems by channel key; the rest is saved.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> SaveAsync(long productId, IReadOnlyList<ProductChannelChoice> choices, bool publish, CancellationToken ct = default);
}

/// <summary>A channel on the page of an article: whether the article is on it, the state in words and as a tone, the address of the offer.</summary>
public sealed record ProductChannel(string Key, string Name, bool Automated, bool Enabled, bool Selected, string? Status, string? Tone, string? Url, decimal? Price,
    string? Category, bool HasCategory, string? Problem)
{
    /// <summary>The own title on this channel (empty: made from the article), and the longest the channel takes.</summary>
    public string? Title { get; init; }

    public string? DefaultTitle { get; init; }

    public int TitleLength { get; init; } = 200;
}

public sealed record ProductChannelChoice(string Key, bool Selected, decimal? Price = null, string? Category = null, string? Title = null);

/// <summary>
/// The stock of an article for its page (the module "stock" registers it): what is there, reserved and available, and a count that sets the quantity
/// in the default warehouse (an inventory booking). When the module is off, the article page shows no stock.
/// </summary>
public interface IProductStock
{
    /// <summary>Whether the actor may book stock (a count).</summary>
    bool CanBook { get; }

    /// <summary>The stock of the article, or null when the stock does not know it yet.</summary>
    Task<ProductStockLevel?> OfAsync(long productId, CancellationToken ct = default);

    /// <summary>Sets the counted quantity in the default warehouse; null when done or nothing to do, else the reason it failed.</summary>
    Task<string?> CountAsync(long productId, decimal counted, string? note, CancellationToken ct = default);
}

/// <summary>On hand in all warehouses, reserved by orders, available; and the default warehouse with its quantity (the one a count sets).</summary>
public sealed record ProductStockLevel(decimal OnHand, decimal Reserved, decimal Available, string DefaultWarehouse, decimal InDefaultWarehouse);

/// <summary>The channel choice on a page (the partial <c>_ProductChannels</c>): the channels and which are checked now.</summary>
public sealed record ProductChannelForm(IReadOnlyList<ProductChannel> Channels, IReadOnlySet<string> Checked);

/// <summary>Reads the channel choice of the partial <c>_ProductChannels</c> from a posted form.</summary>
public static class ProductChannelPost
{
    public static IReadOnlyList<ProductChannelChoice> Read(Microsoft.AspNetCore.Http.IFormCollection form)
    {
        var chosen = form["channel"].OfType<string>().ToHashSet(StringComparer.Ordinal);
        return [.. form["channelKey"].OfType<string>().Distinct(StringComparer.Ordinal).Select(key => new ProductChannelChoice(key, chosen.Contains(key),
            Money(form[$"channelPrice.{key}"]), form[$"channelCategory.{key}"].ToString() is { Length: > 0 } category ? category.Trim() : null,
            form[$"channelTitle.{key}"].ToString() is { Length: > 0 } title ? title.Trim() : null))];
    }

    public static IReadOnlySet<string> Checked(Microsoft.AspNetCore.Http.IFormCollection form) => form["channel"].OfType<string>().ToHashSet(StringComparer.Ordinal);

    private static decimal? Money(string? text)
        => decimal.TryParse(text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v
            : decimal.TryParse(text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.GetCultureInfo("de-DE"), out var de) ? de : null;
}
