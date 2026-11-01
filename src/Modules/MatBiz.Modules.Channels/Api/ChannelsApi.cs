using MatBiz.Modules.Channels.Data;
using MatBiz.Modules.Channels.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Channels.Api;

/// <summary>An offer of an article on a channel (version 1 of the contract: fields may be added, never renamed or removed).</summary>
public sealed record ListingDto(long Id, long ProductId, string? ProductNumber, string? ProductName, ChannelKind Channel, bool Automated, ListingStatus Status,
    string Title, decimal? Price, string? ChannelCategory, string? ExternalId, string? ExternalUrl, bool NeedsUpdate, string? LastError, string? EndReason,
    DateTime? PublishedDate, DateTime? EndedDate, DateTime UpdateDate)
{
    public static ListingDto Of(Listing l, ProductRef? p, ChannelService channels)
        => new(l.Id, l.ProductId, p?.Number, p?.Name, l.Channel, ChannelService.IsAutomated(l.Channel), l.Status,
            l.Title ?? (p is null ? "" : ChannelService.DefaultTitle(p, l.Channel)), p is null ? l.Price : channels.PriceOn(p, l.Channel, l), l.ChannelCategory,
            l.ExternalId, l.ExternalUrl, l.NeedsUpdate, l.LastError, l.EndReason, Utc(l.PublishedDate), Utc(l.EndedDate), DateTime.SpecifyKind(l.UpdateDate, DateTimeKind.Utc));

    private static DateTime? Utc(DateTime? d) => d is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;
}

public sealed record ListingPage(IReadOnlyList<ListingDto> Items, int Page, int PageSize, int Total);

/// <summary>What to put on a channel: the text of the article for that channel, and the pictures (addresses of the article API, with the same key).</summary>
public sealed record AdDto(long ListingId, ChannelKind Channel, ListingStatus Status, string? ChannelCategory, AdText Ad, IReadOnlyList<string> ImageUrls);

/// <summary>A piece of work for a person on a channel without API (the browser extension shows these).</summary>
public sealed record ChannelTaskDto(string Action, ListingDto Listing);

public sealed record ChannelDto(ChannelKind Channel, string Name, bool Enabled, bool Automated);

public sealed record ProductRefDto(long ProductId, string Number, string Name, string? Manufacturer, string? Condition, bool IsUnique, bool MarginScheme,
    decimal? FinalPrice, string? MainImageUrl);

public sealed record OfferInput(long ProductId, ChannelKind Channel, string? Title = null, decimal? Price = null, string? ChannelCategory = null);

public sealed record ListingEditInput(string? Title = null, decimal? Price = null, string? ChannelCategory = null);

public sealed record PublishedInput(string? ExternalId, string? Url);

public sealed record EndInput(string? Reason = null);

public sealed record SoldInput(decimal? Price = null, string? BuyerName = null);

public sealed record ChannelOrderDto(long Id, ChannelKind Channel, string ExternalId, DateTime OrderDate, ChannelOrderStatus Status, string BuyerName, string? BuyerEmail,
    string? Street, string? PostalCode, string? City, string? Country, decimal Total, decimal Shipping, string Currency, IReadOnlyList<ChannelOrderItem> Items)
{
    public static ChannelOrderDto Of(ChannelOrder o) => new(o.Id, o.Channel, o.ExternalId, DateTime.SpecifyKind(o.OrderDate, DateTimeKind.Utc), o.Status, o.BuyerName,
        o.BuyerEmail, o.Street, o.PostalCode, o.City, o.Country, o.Total, o.Shipping, o.Currency, ChannelOrders.ItemsOf(o));
}

public sealed record ChannelOrderPage(IReadOnlyList<ChannelOrderDto> Items, int Page, int PageSize, int Total);

/// <summary>
/// The REST API of the channels (below <c>/api/v1/channels</c>). The browser extension "MatBiz" works with it: it lists the tasks of a channel,
/// fetches the text and pictures of an offer, and reports back that it is online, ended or sold.
/// </summary>
public static class ChannelsApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/channels", (ChannelService channels) => TypedResults.Ok(Enum.GetValues<ChannelKind>()
                .Select(c => new ChannelDto(c, ChannelLabels.Of(c), channels.IsEnabled(c), ChannelService.IsAutomated(c))).ToList()))
            .RequirePermission(ChannelsModule.Permissions.Read).WithName("channels.channels.list").WithSummary("Die Kanäle: eingeschaltet, mit API oder über die Browser-Erweiterung.");

        api.MapGet("/products", ProductsAsync)
            .RequirePermission(ChannelsModule.Permissions.Read).WithName("channels.products.list").WithSummary("Artikel suchen, die angeboten werden können (q).");

        api.MapGet("/listings", ListAsync)
            .RequirePermission(ChannelsModule.Permissions.Read).WithName("channels.listings.list").WithSummary("Angebote (channel, status, productId, page, pageSize).");

        api.MapGet("/listings/{id:long}", GetAsync)
            .RequirePermission(ChannelsModule.Permissions.Read).WithName("channels.listings.get").WithSummary("Ein Angebot.");

        api.MapGet("/listings/{id:long}/ad", AdAsync)
            .RequirePermission(ChannelsModule.Permissions.Read).WithName("channels.listings.ad").WithSummary("Titel, Text, Preis und Bilder eines Angebots für den Kanal.");

        api.MapGet("/tasks", TasksAsync)
            .RequirePermission(ChannelsModule.Permissions.Read).WithName("channels.tasks.list")
            .WithSummary("Was auf einem Kanal ohne API zu tun ist (channel): einstellen (publish), ändern (update), beenden (end).");

        api.MapPost("/listings", OfferAsync)
            .RequirePermission(ChannelsModule.Permissions.Write).WithName("channels.listings.create").WithSummary("Einen Artikel auf einem Kanal anbieten (oder wieder anbieten).");

        api.MapPut("/listings/{id:long}", async Task<Results<Ok<ListingDto>, ValidationProblem, ProblemHttpResult>> (long id, ListingEditInput input, ChannelService channels, CancellationToken ct)
                => await AnswerAsync(await channels.EditAsync(id, input.Title, input.Price, input.ChannelCategory, ct), channels, ct))
            .RequirePermission(ChannelsModule.Permissions.Write).WithName("channels.listings.update").WithSummary("Titel, Preis und Kategorie eines Angebots ändern.");

        api.MapPost("/listings/{id:long}/published", async Task<Results<Ok<ListingDto>, ValidationProblem, ProblemHttpResult>> (long id, PublishedInput input, ChannelService channels, CancellationToken ct)
                => await AnswerAsync(await channels.MarkPublishedAsync(id, input.ExternalId, input.Url, ct), channels, ct))
            .RequirePermission(ChannelsModule.Permissions.Write).WithName("channels.listings.published").WithSummary("Melden: das Angebot ist online (Id und Adresse auf dem Kanal).");

        api.MapPost("/listings/{id:long}/updated", async Task<Results<Ok<ListingDto>, ProblemHttpResult>> (long id, ChannelService channels, CancellationToken ct) =>
            {
                await channels.MarkUpdatedAsync(id, ct);
                return await channels.FindAsync(id, ct) is { } l ? TypedResults.Ok(ListingDto.Of(l, await channels.ProductAsync(l.ProductId, ct), channels)) : NotFound();
            })
            .RequirePermission(ChannelsModule.Permissions.Write).WithName("channels.listings.updated").WithSummary("Melden: die Änderung des Artikels ist auf dem Kanal.");

        api.MapPost("/listings/{id:long}/end", async Task<Results<Ok<ListingDto>, ValidationProblem, ProblemHttpResult>> (long id, EndInput input, ChannelService channels, CancellationToken ct)
                => await AnswerAsync(await channels.EndAsync(id, input.Reason, ct), channels, ct))
            .RequirePermission(ChannelsModule.Permissions.Write).WithName("channels.listings.end").WithSummary("Ein Angebot beenden (bei API-Kanälen erledigt das MatBiz).");

        api.MapPost("/listings/{id:long}/ended", async Task<Results<Ok<ListingDto>, ValidationProblem, ProblemHttpResult>> (long id, ChannelService channels, CancellationToken ct)
                => await AnswerAsync(await channels.MarkEndedAsync(id, ct), channels, ct))
            .RequirePermission(ChannelsModule.Permissions.Write).WithName("channels.listings.ended").WithSummary("Melden: das Angebot ist auf dem Kanal gelöscht.");

        api.MapPost("/listings/{id:long}/sold", async Task<Results<Ok<ListingDto>, ValidationProblem, ProblemHttpResult>> (long id, SoldInput input, ChannelService channels, CancellationToken ct)
                => await AnswerAsync(await channels.MarkSoldAsync(id, input.Price, input.BuyerName, ct), channels, ct))
            .RequirePermission(ChannelsModule.Permissions.Write).WithName("channels.listings.sold")
            .WithSummary("Melden: über diesen Kanal verkauft (beendet die anderen Angebote eines Einzelstücks, legt einen Auftrag an).");

        api.MapGet("/orders", OrdersAsync)
            .RequirePermission(ChannelsModule.Permissions.Read).WithName("channels.orders.list").WithSummary("Bestellungen aus den Kanälen (channel, page, pageSize).");

        api.MapGet("/orders/{id:long}", async Task<Results<Ok<ChannelOrderDto>, ProblemHttpResult>> (long id, ChannelOrders orders, CancellationToken ct)
                => await orders.FindAsync(id, ct) is { } o ? TypedResults.Ok(ChannelOrderDto.Of(o)) : NotFound())
            .RequirePermission(ChannelsModule.Permissions.Read).WithName("channels.orders.get").WithSummary("Eine Bestellung aus einem Kanal.");
    }

    private static async Task<Ok<List<ProductRefDto>>> ProductsAsync(ChannelService channels, string? q, CancellationToken ct)
    {
        var query = channels.Products().Where(p => p.Status == "Active");
        if (!string.IsNullOrWhiteSpace(q))
        {
            var like = SqlLike.Contains(q);
            query = query.Where(p => EF.Functions.ILike(p.Name, like) || EF.Functions.ILike(p.Number, like) || (p.Manufacturer != null && EF.Functions.ILike(p.Manufacturer, like))
                || (p.SerialNumber != null && EF.Functions.ILike(p.SerialNumber, like)) || (p.Gtin != null && EF.Functions.ILike(p.Gtin, like)));
        }

        var items = await query.OrderBy(p => p.Name).Take(30).ToListAsync(ct);
        return TypedResults.Ok(items.Select(p => new ProductRefDto(p.ProductId, p.Number, p.Name, p.Manufacturer, p.Condition, p.IsUnique, p.MarginScheme,
            ChannelService.FinalPrice(p), p.Images.Count == 0 ? null : $"/api/v1/products/images/{p.Images[0]}")).ToList());
    }

    private static async Task<Ok<ListingPage>> ListAsync(ChannelService channels, ChannelKind? channel, ListingStatus? status, long? productId, int? page, int? pageSize,
        CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var number = Math.Max(1, page ?? 1);
        var query = channels.Listings();
        if (channel is { } c) { query = query.Where(l => l.Channel == c); }
        if (status is { } s) { query = query.Where(l => l.Status == s); }
        if (productId is { } p) { query = query.Where(l => l.ProductId == p); }
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(l => l.UpdateDate).ThenBy(l => l.Id).Skip((number - 1) * size).Take(size).ToListAsync(ct);
        return TypedResults.Ok(new ListingPage(await DtosAsync(items, channels, ct), number, size, total));
    }

    private static async Task<Results<Ok<ListingDto>, ProblemHttpResult>> GetAsync(long id, ChannelService channels, CancellationToken ct)
        => await channels.FindAsync(id, ct) is { } l ? TypedResults.Ok(ListingDto.Of(l, await channels.ProductAsync(l.ProductId, ct), channels)) : NotFound();

    private static async Task<Results<Ok<AdDto>, ProblemHttpResult>> AdAsync(long id, ChannelService channels, CancellationToken ct)
    {
        if (await channels.FindAsync(id, ct) is not { } listing || await channels.ProductAsync(listing.ProductId, ct) is not { } product)
        {
            return NotFound();
        }

        var ad = await channels.ComposeAsync(product, listing.Channel, listing, ct);
        return TypedResults.Ok(new AdDto(listing.Id, listing.Channel, listing.Status, listing.ChannelCategory, ad, [.. ad.Images.Select(i => $"/api/v1/products/images/{i}")]));
    }

    private static async Task<Ok<List<ChannelTaskDto>>> TasksAsync(ChannelService channels, ChannelKind? channel, CancellationToken ct)
    {
        var query = channels.Listings().Where(l => l.Channel != ChannelKind.Shopify && l.Channel != ChannelKind.Ebay
            && (l.Status == ListingStatus.Queued || l.Status == ListingStatus.Ending || (l.Status == ListingStatus.Active && l.NeedsUpdate)));
        if (channel is { } c)
        {
            query = query.Where(l => l.Channel == c);
        }

        var items = await query.OrderBy(l => l.Status == ListingStatus.Ending ? 0 : 1).ThenBy(l => l.UpdateDate).Take(100).ToListAsync(ct);
        var dtos = await DtosAsync(items, channels, ct);
        return TypedResults.Ok(dtos.Select(d => new ChannelTaskDto(d.Status switch
        {
            ListingStatus.Ending => "end",
            ListingStatus.Active => "update",
            _ => "publish",
        }, d)).ToList());
    }

    private static async Task<Results<Created<ListingDto>, ValidationProblem>> OfferAsync(OfferInput input, ChannelService channels, CancellationToken ct)
    {
        var result = await channels.OfferAsync(input.ProductId, input.Channel, input.Title, input.Price, input.ChannelCategory, ct);
        return result.Succeeded
            ? TypedResults.Created($"/api/v1/channels/listings/{result.Value!.Id}", ListingDto.Of(result.Value, await channels.ProductAsync(result.Value.ProductId, ct), channels))
            : Invalid(result.Errors);
    }

    private static async Task<Ok<ChannelOrderPage>> OrdersAsync(ChannelOrders orders, ChannelKind? channel, int? page, int? pageSize, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var number = Math.Max(1, page ?? 1);
        var query = orders.Query();
        if (channel is { } c) { query = query.Where(o => o.Channel == c); }
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.Id).Skip((number - 1) * size).Take(size).ToListAsync(ct);
        return TypedResults.Ok(new ChannelOrderPage([.. items.Select(ChannelOrderDto.Of)], number, size, total));
    }

    private static async Task<List<ListingDto>> DtosAsync(IReadOnlyList<Listing> items, ChannelService channels, CancellationToken ct)
    {
        var ids = items.Select(l => l.ProductId).Distinct().ToList();
        var products = await channels.Products().Where(p => ids.Contains(p.ProductId)).ToDictionaryAsync(p => p.ProductId, ct);
        return [.. items.Select(l => ListingDto.Of(l, products.GetValueOrDefault(l.ProductId), channels))];
    }

    private static async Task<Results<Ok<ListingDto>, ValidationProblem, ProblemHttpResult>> AnswerAsync(ChangeResult<Listing> result, ChannelService channels, CancellationToken ct)
    {
        if (result.Succeeded)
        {
            return TypedResults.Ok(ListingDto.Of(result.Value!, await channels.ProductAsync(result.Value!.ProductId, ct), channels));
        }

        return result.Errors.ContainsKey(string.Empty) && result.Errors.Count == 1 && result.Errors[string.Empty].Contains("gibt es nicht", StringComparison.Ordinal)
            ? NotFound()
            : Invalid(result.Errors);
    }

    private static ProblemHttpResult NotFound() => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Wurde nicht gefunden.");

    private static ValidationProblem Invalid(IReadOnlyDictionary<string, string> errors)
        => TypedResults.ValidationProblem(errors.ToDictionary(e => e.Key.Length == 0 ? "" : char.ToLowerInvariant(e.Key[0]) + e.Key[1..], e => new[] { e.Value }));
}
