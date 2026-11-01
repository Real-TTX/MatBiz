using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using MatBiz.Modules.Channels.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Channels.Services;

/// <summary>The payload of the listing events (version 1).</summary>
public sealed record ListingEventPayload(long Id, long ProductId, string ProductNumber, string Channel, string Status, string? ExternalId, string? ExternalUrl,
    decimal? Price, string? Reason = null);

/// <summary>The payload of <c>channels.order.received</c> (version 1): what the sales module needs for an order. Prices are final prices (gross).</summary>
public sealed record ChannelOrderPayload(long Id, string Channel, string ExternalId, string OrderDate, string BuyerName, string? BuyerEmail, string? Street,
    string? PostalCode, string? City, string? Country, decimal Total, decimal Shipping, string Currency, IReadOnlyList<ChannelOrderItem> Items);

/// <summary>The result of a change: the record, or the errors by field.</summary>
public sealed record ChangeResult<T>(T? Value, IReadOnlyDictionary<string, string> Errors) where T : class
{
    public bool Succeeded => Value is not null && Errors.Count == 0;

    public static ChangeResult<T> Ok(T value) => new(value, new Dictionary<string, string>());

    public static ChangeResult<T> Fail(string field, string message) => new(null, new Dictionary<string, string> { [field] = message });
}

/// <summary>
/// Everything a channel needs to show an article: made from the article (read model), the condition label, the footer of the settings and the
/// markup of the channel. The browser extension gets exactly this from the API.
/// </summary>
public sealed record AdText(
    long ProductId,
    string Number,
    string Title,
    string Text,
    string Html,
    decimal? Price,
    string Currency,
    string? Condition,
    string? ConditionLabel,
    string? ConditionNote,
    string? Manufacturer,
    string? ManufacturerNumber,
    string? Gtin,
    string? SerialNumber,
    bool MarginScheme,
    bool IsUnique,
    IReadOnlyList<long> Images)
{
    /// <summary>The struck-through former price as a final price (empty when there is none).</summary>
    public decimal? CompareAtPrice { get; init; }

    /// <summary>The address part in a shop (the article number when the article has none).</summary>
    public string Handle { get; init; } = "";

    public string? SeoTitle { get; init; }

    public string? SeoDescription { get; init; }

    public string? ShortDescription { get; init; }

    /// <summary>How many pieces the channel may sell: what is available in stock (a single piece at most 1), or 1 when the stock does not know the article.</summary>
    public int Quantity { get; init; } = 1;

    /// <summary>On a main article with variants: the attributes, and the variants with their own number, price, EAN and quantity.</summary>
    public IReadOnlyList<AdOption> Options { get; init; } = [];

    public IReadOnlyList<AdVariant> Variants { get; init; } = [];
}

public sealed record AdOption(string Name, IReadOnlyList<string> Values);

public sealed record AdVariant(long ProductId, string Number, IReadOnlyDictionary<string, string> Values, decimal? Price, decimal? CompareAtPrice, string? Gtin, int Quantity);

/// <summary>
/// The business rules of the offers: one per article and channel; offering, publishing, ending, selling; a single piece that is sold (on a channel or
/// through an order in MatBiz) ends its offers on the other channels. Everything happens in the active tenant.
/// </summary>
public sealed class ChannelService(ChannelsDbContext db, ISettings settings, ILookups lookups, TimeProvider clock, IEnumerable<IProductStock> stock)
{
    public const string ConditionList = "products.condition";

    /// <summary>The channels with an API: MatBiz publishes and ends there itself (background work).</summary>
    public static bool IsAutomated(ChannelKind channel) => channel is ChannelKind.Shopify or ChannelKind.Ebay;

    public bool IsEnabled(ChannelKind channel) => settings.Get(ChannelsModule.ModuleId, ChannelsModule.Settings.Enabled(channel)) == "true";

    public IReadOnlyList<ChannelKind> EnabledChannels => [.. Enum.GetValues<ChannelKind>().Where(IsEnabled)];

    public IQueryable<Listing> Listings() => db.Listing.AsNoTracking();

    public IQueryable<ProductRef> Products() => db.ProductRef.AsNoTracking().Where(p => !p.IsDeleted);

    public Task<Listing?> FindAsync(long id, CancellationToken ct = default) => db.Listing.FirstOrDefaultAsync(l => l.Id == id, ct);

    public Task<ProductRef?> ProductAsync(long productId, CancellationToken ct = default)
        => db.ProductRef.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == productId && !p.IsDeleted, ct);

    public Task<List<Listing>> OfProductAsync(long productId, CancellationToken ct = default)
        => db.Listing.AsNoTracking().Where(l => l.ProductId == productId).OrderBy(l => l.Channel).ToListAsync(ct);

    /// <summary>The final price of an article (what a buyer pays): net plus VAT, or under the margin scheme the sales price itself.</summary>
    public static decimal? FinalPrice(ProductRef p)
        => p.SalesPrice is not { } net ? null : p.MarginScheme ? Math.Round(net, 2) : Math.Round(net * (1 + p.VatRate / 100m), 2, MidpointRounding.AwayFromZero);

    /// <summary>The struck-through price as a final price, only when it is above the final price.</summary>
    public static decimal? CompareFinal(ProductRef p)
    {
        if (p.CompareAtPrice is not { } net || FinalPrice(p) is not { } final)
        {
            return null;
        }

        var compare = p.MarginScheme ? Math.Round(net, 2) : Math.Round(net * (1 + p.VatRate / 100m), 2, MidpointRounding.AwayFromZero);
        return compare > final ? compare : null;
    }

    /// <summary>How many pieces a channel may sell (see <see cref="AdText.Quantity"/>).</summary>
    public async Task<int> QuantityAsync(ProductRef p, CancellationToken ct)
    {
        if (stock.FirstOrDefault() is not { } source || await source.OfAsync(p.ProductId, ct) is not { } level)
        {
            return 1;
        }

        var available = (int)Math.Max(0, Math.Floor(level.Available));
        return p.IsUnique ? Math.Min(1, available) : available;
    }

    public static IReadOnlyList<AdOption> OptionsOf(ProductRef p)
        => p.VariantOptions is null ? [] : JsonSerializer.Deserialize<List<AdOption>>(p.VariantOptions, ChannelOrders.Json) ?? [];

    public static IReadOnlyDictionary<string, string> ValuesOf(ProductRef p)
        => p.VariantValues is null ? new Dictionary<string, string>() : JsonSerializer.Deserialize<Dictionary<string, string>>(p.VariantValues, ChannelOrders.Json) ?? [];

    /// <summary>Whether a channel takes an article with variants as one offer (Shopify); the others get each variant on its own.</summary>
    public static bool TakesVariants(ChannelKind channel) => channel == ChannelKind.Shopify;

    /// <summary>Why an article cannot be offered on a channel the way it is (variants), or null.</summary>
    public async Task<string?> VariantProblemAsync(long productId, ChannelKind channel, CancellationToken ct)
    {
        var product = await db.ProductRef.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == productId, ct);
        if (product?.ParentId is not null && TakesVariants(channel))
        {
            return $"Varianten kommen auf {ChannelLabels.Of(channel)} mit ihrem Hauptartikel: bitte den Hauptartikel anbieten.";
        }

        if (product is { ParentId: null } && !TakesVariants(channel) && await db.ProductRef.AnyAsync(v => v.ParentId == productId && !v.IsDeleted, ct))
        {
            return $"{ChannelLabels.Of(channel)} kennt keine Varianten: bitte die Varianten einzeln anbieten.";
        }

        return null;
    }

    /// <summary>The stock of an article changed: its offers online (and those of its main article) need the new quantity.</summary>
    internal async Task QuantityChangedAsync(long productId, CancellationToken ct)
    {
        var parent = await db.ProductRef.AsNoTracking().Where(p => p.ProductId == productId).Select(p => p.ParentId).FirstOrDefaultAsync(ct);
        await db.Listing.Where(l => (l.ProductId == productId || l.ProductId == parent) && l.Status == ListingStatus.Active && ChannelService.AutomatedChannels.Contains(l.Channel))
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.NeedsUpdate, true), ct);
    }

    private static readonly ChannelKind[] AutomatedChannels = [ChannelKind.Shopify, ChannelKind.Ebay];

    /// <summary>A shop address for an article without one: its number, lower case.</summary>
    public static string ProductHandle(ProductRef p) => p.Number.ToLowerInvariant().Replace('/', '-').Replace('_', '-');

    /// <summary>The price on a channel: the own price of the offer, else the final price with the markup of the channel.</summary>
    public decimal? PriceOn(ProductRef p, ChannelKind channel, Listing? listing = null)
    {
        if (listing?.Price is { } own)
        {
            return own;
        }

        var markup = decimal.TryParse(settings.Get(ChannelsModule.ModuleId, ChannelsModule.Settings.Markup(channel)), NumberStyles.Number, CultureInfo.InvariantCulture, out var m) ? m : 0m;
        return FinalPrice(p) is { } price ? Math.Round(price * (1 + markup / 100m), 2, MidpointRounding.AwayFromZero) : null;
    }

    /// <summary>The longest title a channel takes.</summary>
    public static int TitleLength(ChannelKind channel) => channel switch
    {
        ChannelKind.Ebay => 80,
        ChannelKind.Kleinanzeigen => 65,
        _ => 200,
    };

    public static string DefaultTitle(ProductRef p, ChannelKind channel)
    {
        var title = p.Manufacturer is { Length: > 0 } maker && !p.Name.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? $"{maker} {p.Name}" : p.Name;
        var max = TitleLength(channel);
        return title.Length <= max ? title : title[..max].TrimEnd();
    }

    public async Task<string?> ConditionLabelAsync(string? condition, CancellationToken ct)
        => condition is null ? null : (await lookups.ValuesAsync(ConditionList, true, ct)).FirstOrDefault(v => v.Key == condition)?.Label ?? condition;

    /// <summary>The text of an article on a channel.</summary>
    public async Task<AdText> ComposeAsync(ProductRef p, ChannelKind channel, Listing? listing, CancellationToken ct)
    {
        var condition = await ConditionLabelAsync(p.Condition, ct);
        var footer = settings.Get(ChannelsModule.ModuleId, ChannelsModule.Settings.AdFooter);
        var parts = new List<(string? Heading, string Body)>();
        if (p.ShortDescription is { Length: > 0 } shortText)
        {
            parts.Add((null, shortText));
        }

        if (p.Description is { Length: > 0 } description)
        {
            parts.Add((null, description));
        }

        var facts = new List<string>();
        if (condition is not null)
        {
            facts.Add($"Zustand: {condition}");
        }

        if (p.ConditionNote is { Length: > 0 } note)
        {
            parts.Add(("Zustand", note));
        }

        if (p.Manufacturer is not null)
        {
            facts.Add($"Hersteller: {p.Manufacturer}" + (p.ManufacturerNumber is null ? "" : $" ({p.ManufacturerNumber})"));
        }

        if (p.SerialNumber is not null)
        {
            facts.Add($"Seriennummer: {p.SerialNumber}");
        }

        facts.Add($"Artikelnummer: {p.Number}");
        parts.Add(("Daten", string.Join('\n', facts.Select(f => "- " + f))));
        if (p.MarginScheme)
        {
            parts.Add((null, "Differenzbesteuert nach § 25a UStG, die Mehrwertsteuer ist nicht ausweisbar."));
        }

        if (footer is { Length: > 0 })
        {
            parts.Add((null, footer.Trim()));
        }

        var text = string.Join("\n\n", parts.Select(x => (x.Heading is null ? "" : x.Heading + "\n") + Plain(x.Body)));
        var html = string.Join("\n", parts.Select(x => (x.Heading is null ? "" : $"<h3>{WebUtility.HtmlEncode(x.Heading)}</h3>") + Html(x.Body)));
        var title = listing?.Title is { Length: > 0 } own ? own : DefaultTitle(p, channel);
        var options = OptionsOf(p);
        var variants = new List<AdVariant>();
        if (options.Count > 0)
        {
            foreach (var v in await db.ProductRef.AsNoTracking().Where(v => v.ParentId == p.ProductId && !v.IsDeleted && v.Status == "Active").OrderBy(v => v.Number).ToListAsync(ct))
            {
                variants.Add(new AdVariant(v.ProductId, v.Number, ValuesOf(v), PriceOn(v, channel), CompareFinal(v), v.Gtin, await QuantityAsync(v, ct)));
            }
        }

        return new AdText(p.ProductId, p.Number, title, text, html, PriceOn(p, channel, listing), "EUR", p.Condition, condition, p.ConditionNote, p.Manufacturer, p.ManufacturerNumber,
            p.Gtin, p.SerialNumber, p.MarginScheme, p.IsUnique, p.Images)
        {
            CompareAtPrice = CompareFinal(p),
            Handle = p.Handle ?? ProductHandle(p),
            SeoTitle = p.SeoTitle,
            SeoDescription = p.SeoDescription ?? p.ShortDescription,
            ShortDescription = p.ShortDescription,
            Quantity = await QuantityAsync(p, ct),
            Options = variants.Count == 0 ? [] : options,
            Variants = variants,
        };
    }

    // ------------------------------------------------------------------------------------------------ changes

    /// <summary>Offers an article on a channel: a new offer, or the existing one again. API channels are served by the background work, the others by the browser extension.</summary>
    public async Task<ChangeResult<Listing>> OfferAsync(long productId, ChannelKind channel, string? title = null, decimal? price = null, string? category = null,
        CancellationToken ct = default)
    {
        if (!IsEnabled(channel))
        {
            return ChangeResult<Listing>.Fail("Channel", $"{ChannelLabels.Of(channel)} ist nicht eingeschaltet (Administration › Module › Vertriebskanäle › Einstellungen).");
        }

        var product = await ProductAsync(productId, ct);
        if (product is null)
        {
            return ChangeResult<Listing>.Fail("ProductId", "Diesen Artikel gibt es nicht.");
        }

        if (product.Status != "Active")
        {
            return ChangeResult<Listing>.Fail("ProductId", "Nur aktive Artikel können angeboten werden.");
        }

        if (await VariantProblemAsync(productId, channel, ct) is { } variantProblem)
        {
            return ChangeResult<Listing>.Fail("ProductId", variantProblem);
        }

        if (price is <= 0)
        {
            return ChangeResult<Listing>.Fail("Price", "Der Preis muss größer als 0 sein.");
        }

        title = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        if (title is not null && title.Length > TitleLength(channel))
        {
            return ChangeResult<Listing>.Fail("Title", $"Der Titel ist zu lang (höchstens {TitleLength(channel)} Zeichen auf {ChannelLabels.Of(channel)}).");
        }

        var listing = await db.Listing.FirstOrDefaultAsync(l => l.ProductId == productId && l.Channel == channel, ct);
        if (listing is { Status: ListingStatus.Sold } && product.IsUnique)
        {
            return ChangeResult<Listing>.Fail("ProductId", "Dieses Einzelstück ist auf diesem Kanal schon verkauft.");
        }

        if ((price ?? listing?.Price ?? PriceOn(product, channel)) is null)
        {
            return ChangeResult<Listing>.Fail("Price", "Der Artikel hat keinen Verkaufspreis: bitte einen Preis angeben.");
        }

        if (listing is null)
        {
            listing = new Listing { ProductId = productId, Channel = channel };
            db.Listing.Add(listing);
        }

        listing.Title = title ?? listing.Title;
        listing.Price = price ?? listing.Price;
        listing.ChannelCategory = Cut(category, 200) ?? listing.ChannelCategory;
        listing.LastError = null;
        listing.EndReason = null;
        if (listing.Status is ListingStatus.Active)
        {
            listing.NeedsUpdate = true;
        }
        else
        {
            listing.Status = ListingStatus.Queued;
            listing.EndedDate = null;
        }

        await db.SaveChangesAsync(ct);
        return ChangeResult<Listing>.Ok(listing);
    }

    /// <summary>Changes title and price of an offer; an offer that is online needs an update on the channel.</summary>
    public async Task<ChangeResult<Listing>> EditAsync(long id, string? title, decimal? price, string? category = null, CancellationToken ct = default)
    {
        var listing = await FindAsync(id, ct);
        if (listing is null)
        {
            return ChangeResult<Listing>.Fail(string.Empty, "Das Angebot gibt es nicht (mehr).");
        }

        title = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        if (title is not null && title.Length > TitleLength(listing.Channel))
        {
            return ChangeResult<Listing>.Fail("Title", $"Der Titel ist zu lang (höchstens {TitleLength(listing.Channel)} Zeichen).");
        }

        if (price is <= 0)
        {
            return ChangeResult<Listing>.Fail("Price", "Der Preis muss größer als 0 sein.");
        }

        listing.Title = title;
        listing.Price = price;
        listing.ChannelCategory = Cut(category, 200);
        listing.NeedsUpdate = listing.Status == ListingStatus.Active;
        await db.SaveChangesAsync(ct);
        return ChangeResult<Listing>.Ok(listing);
    }

    /// <summary>The offer is online (reported by the background work or by the browser extension).</summary>
    public async Task<ChangeResult<Listing>> MarkPublishedAsync(long id, string? externalId, string? url, CancellationToken ct = default, string? syncedImages = null)
    {
        var listing = await FindAsync(id, ct);
        if (listing is null)
        {
            return ChangeResult<Listing>.Fail(string.Empty, "Das Angebot gibt es nicht (mehr).");
        }

        if (listing.Status is ListingStatus.Sold)
        {
            return ChangeResult<Listing>.Fail(string.Empty, "Das Angebot ist schon verkauft.");
        }

        if (!string.IsNullOrWhiteSpace(url) && !IsWebAddress(url))
        {
            return ChangeResult<Listing>.Fail("Url", "Bitte die vollständige Adresse der Anzeige (https://…).");
        }

        listing.ExternalId = Cut(externalId, 100) ?? listing.ExternalId;
        listing.ExternalUrl = Cut(url, 500) ?? listing.ExternalUrl;
        listing.SyncedImages = Cut(syncedImages, 500) ?? listing.SyncedImages;
        listing.Status = ListingStatus.Active;
        listing.NeedsUpdate = false;
        listing.LastError = null;
        listing.PublishedDate ??= clock.GetUtcNow().UtcDateTime;
        listing.SyncDate = clock.GetUtcNow().UtcDateTime;
        db.Publish(ChannelsModule.Events.ListingPublished, 1, await PayloadAsync(listing, null, ct));
        await db.SaveChangesAsync(ct);
        return ChangeResult<Listing>.Ok(listing);
    }

    /// <summary>The changed article is on the channel now.</summary>
    public async Task MarkUpdatedAsync(long id, CancellationToken ct = default, string? syncedImages = null)
    {
        if (await FindAsync(id, ct) is { } listing)
        {
            listing.SyncedImages = Cut(syncedImages, 500) ?? listing.SyncedImages;
            listing.NeedsUpdate = false;
            listing.LastError = null;
            listing.SyncDate = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task MarkFailedAsync(long id, string error, CancellationToken ct = default, string? externalId = null)
    {
        if (await FindAsync(id, ct) is { } listing)
        {
            listing.ExternalId ??= Cut(externalId, 100);
            listing.LastError = Cut(error, 1000);
            listing.SyncDate = clock.GetUtcNow().UtcDateTime;
            if (listing.Status == ListingStatus.Queued)
            {
                listing.Status = ListingStatus.Failed;
            }

            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>Ends an offer: one that never was online at once, one that is online through the channel (background work or a person).</summary>
    public async Task<ChangeResult<Listing>> EndAsync(long id, string? reason, CancellationToken ct = default)
    {
        var listing = await FindAsync(id, ct);
        if (listing is null)
        {
            return ChangeResult<Listing>.Fail(string.Empty, "Das Angebot gibt es nicht (mehr).");
        }

        await EndOneAsync(listing, reason ?? "von Hand beendet", ct);
        await db.SaveChangesAsync(ct);
        return ChangeResult<Listing>.Ok(listing);
    }

    /// <summary>The offer is offline on the channel (reported by the background work or by a person).</summary>
    public async Task<ChangeResult<Listing>> MarkEndedAsync(long id, CancellationToken ct = default)
    {
        var listing = await FindAsync(id, ct);
        if (listing is null)
        {
            return ChangeResult<Listing>.Fail(string.Empty, "Das Angebot gibt es nicht (mehr).");
        }

        if (listing.Status is not (ListingStatus.Sold or ListingStatus.Ended))
        {
            listing.Status = ListingStatus.Ended;
            listing.EndedDate = clock.GetUtcNow().UtcDateTime;
            listing.NeedsUpdate = false;
            listing.LastError = null;
            db.Publish(ChannelsModule.Events.ListingEnded, 1, await PayloadAsync(listing, listing.EndReason, ct));
            await db.SaveChangesAsync(ct);
        }

        return ChangeResult<Listing>.Ok(listing);
    }

    /// <summary>
    /// Sold on this channel (reported by a person, e.g. after a sale through Kleinanzeigen): the offer is sold, a single piece ends on the other
    /// channels, and the sale goes to the sales module as an order.
    /// </summary>
    public async Task<ChangeResult<Listing>> MarkSoldAsync(long id, decimal? price, string? buyerName, CancellationToken ct = default)
    {
        var listing = await FindAsync(id, ct);
        if (listing is null)
        {
            return ChangeResult<Listing>.Fail(string.Empty, "Das Angebot gibt es nicht (mehr).");
        }

        if (listing.Status == ListingStatus.Sold)
        {
            return ChangeResult<Listing>.Fail(string.Empty, "Das Angebot ist schon als verkauft gemeldet.");
        }

        var product = await ProductAsync(listing.ProductId, ct);
        var final = price ?? (product is null ? null : PriceOn(product, listing.Channel, listing));
        if (final is not > 0)
        {
            return ChangeResult<Listing>.Fail("Price", "Bitte den Verkaufspreis angeben.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await SellAsync(listing, product, ct);
        var order = new ChannelOrder
        {
            Channel = listing.Channel, ExternalId = $"MB-{listing.Id}-{clock.GetUtcNow().ToUnixTimeSeconds()}", OrderDate = clock.GetUtcNow().UtcDateTime,
            BuyerName = Cut(buyerName, 200) ?? $"Käufer über {ChannelLabels.Of(listing.Channel)}", Total = final.Value, Currency = "EUR",
            Items = JsonSerializer.Serialize(new[] { new ChannelOrderItem(listing.ProductId, listing.ExternalId, product?.Name ?? listing.Title ?? "Artikel", 1m, final.Value) },
                ChannelOrders.Json),
        };
        db.ChannelOrder.Add(order);
        await db.SaveChangesAsync(ct);
        order.Status = ChannelOrderStatus.Transferred;
        db.Publish(ChannelsModule.Events.OrderReceived, 1, ChannelOrders.Payload(order));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<Listing>.Ok(listing);
    }

    /// <summary>Marks an offer as sold and ends the other offers of a single piece; the caller saves.</summary>
    internal async Task SellAsync(Listing listing, ProductRef? product, CancellationToken ct)
    {
        listing.Status = ListingStatus.Sold;
        listing.EndedDate = clock.GetUtcNow().UtcDateTime;
        listing.NeedsUpdate = false;
        listing.EndReason = "verkauft";
        db.Publish(ChannelsModule.Events.ListingSold, 1, await PayloadAsync(listing, "verkauft", ct, product));
        if (product?.IsUnique ?? true)
        {
            await EndOthersAsync(listing.ProductId, listing.Id, $"verkauft über {ChannelLabels.Of(listing.Channel)}", ct);
        }
    }

    /// <summary>Ends every open offer of an article except one; the caller saves. Returns how many it touched.</summary>
    internal async Task<int> EndOthersAsync(long productId, long? exceptId, string reason, CancellationToken ct)
    {
        var open = await db.Listing.Where(l => l.ProductId == productId && l.Id != exceptId
            && (l.Status == ListingStatus.Draft || l.Status == ListingStatus.Queued || l.Status == ListingStatus.Active || l.Status == ListingStatus.Failed)).ToListAsync(ct);
        foreach (var listing in open)
        {
            await EndOneAsync(listing, reason, ct);
        }

        return open.Count;
    }

    private async Task EndOneAsync(Listing listing, string reason, CancellationToken ct)
    {
        if (listing.Status is ListingStatus.Ended or ListingStatus.Sold)
        {
            return;
        }

        listing.EndReason = Cut(reason, 200);
        listing.NeedsUpdate = false;
        if (listing.Status is ListingStatus.Active || (listing.ExternalId is not null && listing.Status is ListingStatus.Failed or ListingStatus.Queued))
        {
            // Online: the channel has to take it down (background work for API channels, a person for the others).
            listing.Status = ListingStatus.Ending;
        }
        else
        {
            listing.Status = ListingStatus.Ended;
            listing.EndedDate = clock.GetUtcNow().UtcDateTime;
            db.Publish(ChannelsModule.Events.ListingEnded, 1, await PayloadAsync(listing, reason, ct));
        }
    }

    /// <summary>The article changed: offers that are online need the change, offers of an article that is no longer for sale end.</summary>
    internal async Task ProductChangedAsync(ProductRef product, CancellationToken ct)
    {
        if (product.IsDeleted || product.Status != "Active")
        {
            await EndOthersAsync(product.ProductId, null, product.IsDeleted ? "Artikel gelöscht" : "Artikel nicht mehr aktiv", ct);
            return;
        }

        await db.Listing.Where(l => (l.ProductId == product.ProductId || l.ProductId == product.ParentId) && l.Status == ListingStatus.Active)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.NeedsUpdate, true), ct);
    }

    internal async Task<ListingEventPayload> PayloadAsync(Listing l, string? reason, CancellationToken ct, ProductRef? product = null)
    {
        product ??= await db.ProductRef.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == l.ProductId, ct);
        return new ListingEventPayload(l.Id, l.ProductId, product?.Number ?? "", l.Channel.ToString(), l.Status.ToString(), l.ExternalId, l.ExternalUrl,
            product is null ? l.Price : PriceOn(product, l.Channel, l), reason);
    }

    // ------------------------------------------------------------------------------------------------ text

    /// <summary>The simple formatting of article texts (## heading, - list, **bold**, *italic*) as plain text.</summary>
    public static string Plain(string text)
        => string.Join('\n', text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
            .Select(line => line.StartsWith("## ", StringComparison.Ordinal) ? line[3..] : line)
            .Select(line => line.Replace("**", "", StringComparison.Ordinal).Replace("__", "", StringComparison.Ordinal))).Trim();

    /// <summary>The simple formatting of article texts as HTML (encoded: no markup of the text itself gets through).</summary>
    public static string Html(string text)
    {
        var sb = new StringBuilder();
        var list = false;
        foreach (var block in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var raw in block.Split('\n'))
            {
                var line = raw.TrimEnd();
                if (line.StartsWith("- ", StringComparison.Ordinal))
                {
                    if (!list)
                    {
                        sb.Append("<ul>");
                        list = true;
                    }

                    sb.Append("<li>").Append(Inline(line[2..])).Append("</li>");
                    continue;
                }

                if (list)
                {
                    sb.Append("</ul>");
                    list = false;
                }

                if (line.StartsWith("## ", StringComparison.Ordinal))
                {
                    sb.Append("<h3>").Append(Inline(line[3..])).Append("</h3>");
                }
                else if (line.Length > 0)
                {
                    sb.Append("<p>").Append(Inline(line)).Append("</p>");
                }
            }

            if (list)
            {
                sb.Append("</ul>");
                list = false;
            }
        }

        return sb.ToString();

        static string Inline(string s)
        {
            var encoded = WebUtility.HtmlEncode(s);
            encoded = System.Text.RegularExpressions.Regex.Replace(encoded, @"\*\*(.+?)\*\*", "<strong>$1</strong>");
            return System.Text.RegularExpressions.Regex.Replace(encoded, @"(?<![*\w])\*(?!\s)(.+?)(?<!\s)\*(?![*\w])", "<em>$1</em>");
        }
    }

    public static bool IsWebAddress(string value)
        => Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    internal static string? Cut(string? value, int max)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim() is var t && t.Length > max ? t[..max] : value.Trim();
}

/// <summary>The German words for the enums of the module.</summary>
public static class ChannelLabels
{
    public static string Of(ChannelKind channel) => channel switch
    {
        ChannelKind.Shopify => "Shopify",
        ChannelKind.Ebay => "eBay",
        ChannelKind.Kleinanzeigen => "Kleinanzeigen",
        ChannelKind.AudioMarkt => "Audio-Markt",
        _ => "HiFi-Forum",
    };

    public static string Of(ListingStatus status) => status switch
    {
        ListingStatus.Draft => "Entwurf",
        ListingStatus.Queued => "Wartet auf Einstellen",
        ListingStatus.Active => "Online",
        ListingStatus.Ending => "Wartet auf Beenden",
        ListingStatus.Ended => "Beendet",
        ListingStatus.Sold => "Verkauft",
        _ => "Fehler",
    };

    public static string Tone(ListingStatus status) => status switch
    {
        ListingStatus.Active => "ok",
        ListingStatus.Sold => "info",
        ListingStatus.Queued or ListingStatus.Ending => "warn",
        ListingStatus.Failed => "danger",
        _ => "plain",
    };

    public static string Of(ChannelOrderStatus status) => status == ChannelOrderStatus.New ? "Neu" : "An den Vertrieb übergeben";
}
