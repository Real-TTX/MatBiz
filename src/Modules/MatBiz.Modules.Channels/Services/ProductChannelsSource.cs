using MatBiz.Modules.Channels.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Channels.Services;

/// <summary>
/// The channels on the page of an article (<see cref="IProductChannels"/>): one check per channel instead of one offer to manage per channel. A checked
/// channel keeps an offer (a draft, or with "veröffentlichen" queued for the channel); an unchecked one ends. The article itself may still be on its
/// way here (its event comes a moment later): the offer waits for it.
/// </summary>
public sealed class ProductChannelsSource(ChannelsDbContext db, ChannelService channels, TimeProvider clock) : IProductChannels
{
    private static bool IsOpen(ListingStatus s) => s is ListingStatus.Draft or ListingStatus.Queued or ListingStatus.Active or ListingStatus.Failed;

    public async Task<IReadOnlyList<ProductChannel>> OfAsync(long productId, CancellationToken ct = default)
    {
        var listings = await db.Listing.AsNoTracking().Where(l => l.ProductId == productId).ToListAsync(ct);
        var product = await channels.ProductAsync(productId, ct);
        var result = new List<ProductChannel>();
        foreach (var channel in Enum.GetValues<ChannelKind>())
        {
            var listing = listings.FirstOrDefault(l => l.Channel == channel);
            var enabled = channels.IsEnabled(channel);
            if (!enabled && listing is null)
            {
                continue;
            }

            var status = listing is null ? null : ChannelLabels.Of(listing.Status) + (listing is { Status: ListingStatus.Active, NeedsUpdate: true } ? " · Änderung offen" : "");
            result.Add(new ProductChannel(channel.ToString(), ChannelLabels.Of(channel), ChannelService.IsAutomated(channel), enabled,
                listing is not null && IsOpen(listing.Status), status, listing is null ? null : ChannelLabels.Tone(listing.Status),
                listing?.ExternalUrl is { } url && ChannelService.IsWebAddress(url) ? url : null,
                listing?.Price ?? (product is null ? null : channels.PriceOn(product, channel)), listing?.ChannelCategory,
                channel is ChannelKind.Ebay or ChannelKind.Kleinanzeigen,
                listing?.LastError ?? (listing?.Status == ListingStatus.Ending ? $"Wartet auf Beenden ({listing.EndReason})" : null))
            {
                Title = listing?.Title,
                DefaultTitle = product is null ? null : ChannelService.DefaultTitle(product, channel),
                TitleLength = ChannelService.TitleLength(channel),
            });
        }

        return result;
    }

    public async Task<IReadOnlyDictionary<string, string>> SaveAsync(long productId, IReadOnlyList<ProductChannelChoice> choices, bool publish, CancellationToken ct = default)
    {
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        var product = await channels.ProductAsync(productId, ct);
        foreach (var choice in choices)
        {
            if (!Enum.TryParse<ChannelKind>(choice.Key, out var channel))
            {
                continue;
            }

            var listing = await db.Listing.FirstOrDefaultAsync(l => l.ProductId == productId && l.Channel == channel, ct);
            if (!choice.Selected)
            {
                if (listing is not null && IsOpen(listing.Status))
                {
                    await channels.EndAsync(listing.Id, "auf der Artikelseite abgewählt", ct);
                }

                continue;
            }

            if (!channels.IsEnabled(channel))
            {
                problems[choice.Key] = $"{ChannelLabels.Of(channel)} ist ausgeschaltet.";
                continue;
            }

            if (choice.Price is <= 0)
            {
                problems[choice.Key] = "Der Preis muss größer als 0 sein.";
                continue;
            }

            if ((listing is null || !IsOpen(listing.Status)) && await channels.VariantProblemAsync(productId, channel, ct) is { } variantProblem)
            {
                problems[choice.Key] = variantProblem;
                continue;
            }

            if (choice.Title is { Length: > 0 } title && title.Length > ChannelService.TitleLength(channel))
            {
                problems[choice.Key] = $"Der Titel ist zu lang (höchstens {ChannelService.TitleLength(channel)} Zeichen).";
                continue;
            }

            if (listing is { Status: ListingStatus.Sold } && (product?.IsUnique ?? true))
            {
                problems[choice.Key] = "Dieses Einzelstück ist dort schon verkauft.";
                continue;
            }

            if (listing is null)
            {
                listing = new Listing { ProductId = productId, Channel = channel, Status = ListingStatus.Draft };
                db.Listing.Add(listing);
            }
            else if (listing.Status is ListingStatus.Ended or ListingStatus.Sold or ListingStatus.Ending)
            {
                // Taken up again: an offer still waiting to be ended stays online on the channel and is simply kept.
                listing.Status = listing.Status == ListingStatus.Ending ? ListingStatus.Active : ListingStatus.Draft;
                listing.EndReason = null;
                listing.EndedDate = null;
            }

            if (listing.Price != choice.Price || listing.ChannelCategory != ChannelService.Cut(choice.Category, 200) || listing.Title != ChannelService.Cut(choice.Title, 200))
            {
                listing.Price = choice.Price;
                listing.ChannelCategory = ChannelService.Cut(choice.Category, 200);
                listing.Title = ChannelService.Cut(choice.Title, 200);
                listing.NeedsUpdate = listing.Status == ListingStatus.Active;
            }

            if (publish && listing.Status is ListingStatus.Draft or ListingStatus.Failed)
            {
                if (product is not null && product.Status != "Active")
                {
                    problems[choice.Key] = "Nur aktive Artikel können veröffentlicht werden.";
                    continue;
                }

                listing.Status = ListingStatus.Queued;
                listing.LastError = null;
            }
        }

        await db.SaveChangesAsync(ct);
        return problems;
    }
}
