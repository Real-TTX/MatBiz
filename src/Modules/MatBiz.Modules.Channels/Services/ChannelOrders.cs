using System.Globalization;
using System.Text.Json;
using MatBiz.Modules.Channels.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Channels.Services;

/// <summary>An order as a channel adapter reads it. Prices are final prices per piece.</summary>
public sealed record ExternalOrder(string ExternalId, DateTime OrderDate, string BuyerName, string? BuyerEmail, string? Street, string? PostalCode, string? City,
    string? Country, decimal Total, decimal Shipping, string Currency, IReadOnlyList<ExternalOrderItem> Items);

/// <summary>A line of an order on a channel: the id of the offer there (<c>Listing.ExternalId</c>) and/or the SKU (the article number).</summary>
public sealed record ExternalOrderItem(string? ListingExternalId, string? Sku, string Title, decimal Quantity, decimal Price);

/// <summary>
/// The orders from the channels: each one is taken once (channel and its id), its offers are sold, the single pieces end on the other channels, and
/// the order goes to the sales module (<c>channels.order.received</c>).
/// </summary>
public sealed class ChannelOrders(ChannelsDbContext db, ChannelService channels)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public IQueryable<ChannelOrder> Query() => db.ChannelOrder.AsNoTracking();

    public Task<ChannelOrder?> FindAsync(long id, CancellationToken ct = default) => db.ChannelOrder.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, ct);

    public static IReadOnlyList<ChannelOrderItem> ItemsOf(ChannelOrder o) => JsonSerializer.Deserialize<List<ChannelOrderItem>>(o.Items, Json) ?? [];

    /// <summary>Takes an order of a channel; false when it was taken before.</summary>
    public async Task<bool> ImportAsync(ChannelKind channel, ExternalOrder order, CancellationToken ct)
    {
        if (await db.ChannelOrder.AnyAsync(o => o.Channel == channel && o.ExternalId == order.ExternalId, ct))
        {
            return false;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var items = new List<ChannelOrderItem>();
        foreach (var item in order.Items)
        {
            Listing? listing = null;
            if (item.ListingExternalId is { Length: > 0 } externalId)
            {
                listing = await db.Listing.FirstOrDefaultAsync(l => l.Channel == channel && l.ExternalId == externalId, ct);
            }

            ProductRef? product = null;
            if (listing is not null)
            {
                product = await channels.ProductAsync(listing.ProductId, ct);
            }
            else if (item.Sku is { Length: > 0 } sku)
            {
                product = await db.ProductRef.AsNoTracking().FirstOrDefaultAsync(p => p.Number == sku && !p.IsDeleted, ct);
                if (product is not null)
                {
                    listing = await db.Listing.FirstOrDefaultAsync(l => l.Channel == channel && l.ProductId == product.ProductId, ct);
                }
            }

            var hasVariants = listing is not null && await db.ProductRef.AnyAsync(v => v.ParentId == listing.ProductId && !v.IsDeleted, ct);
            if (hasVariants && item.Sku is { Length: > 0 } variantSku
                && await db.ProductRef.AsNoTracking().FirstOrDefaultAsync(v => v.Number == variantSku && v.ParentId == listing!.ProductId, ct) is { } variant)
            {
                // One variant of an offer with variants was sold: the offer stays online with the new quantity; a single piece ends elsewhere.
                product = variant;
                listing!.NeedsUpdate = true;
                if (variant.IsUnique)
                {
                    await channels.EndOthersAsync(variant.ProductId, null, $"verkauft über {ChannelLabels.Of(channel)}", ct);
                }
            }
            else if (listing is not null && listing.Status != ListingStatus.Sold)
            {
                await channels.SellAsync(listing, product, ct);
            }
            else if (product is { IsUnique: true })
            {
                await channels.EndOthersAsync(product.ProductId, null, $"verkauft über {ChannelLabels.Of(channel)}", ct);
            }

            items.Add(new ChannelOrderItem(product?.ProductId ?? listing?.ProductId, item.ListingExternalId, ChannelService.Cut(item.Title, 300) ?? "Artikel",
                item.Quantity, item.Price));
        }

        var row = new ChannelOrder
        {
            Channel = channel, ExternalId = ChannelService.Cut(order.ExternalId, 100)!, OrderDate = DateTime.SpecifyKind(order.OrderDate, DateTimeKind.Utc),
            BuyerName = ChannelService.Cut(order.BuyerName, 200) ?? "Unbekannt", BuyerEmail = ChannelService.Cut(order.BuyerEmail, 200),
            Street = ChannelService.Cut(order.Street, 200), PostalCode = ChannelService.Cut(order.PostalCode, 20), City = ChannelService.Cut(order.City, 100),
            Country = ChannelService.Cut(order.Country, 2)?.ToUpperInvariant(), Total = order.Total, Shipping = order.Shipping,
            Currency = ChannelService.Cut(order.Currency, 3) ?? "EUR", Items = JsonSerializer.Serialize(items, Json), Status = ChannelOrderStatus.Transferred,
        };
        db.ChannelOrder.Add(row);
        await db.SaveChangesAsync(ct);
        db.Publish(ChannelsModule.Events.OrderReceived, 1, Payload(row));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public static ChannelOrderPayload Payload(ChannelOrder o)
        => new(o.Id, o.Channel.ToString(), o.ExternalId, o.OrderDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), o.BuyerName, o.BuyerEmail, o.Street,
            o.PostalCode, o.City, o.Country, o.Total, o.Shipping, o.Currency, ItemsOf(o));
}
