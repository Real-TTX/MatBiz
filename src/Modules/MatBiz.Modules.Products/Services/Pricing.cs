using MatBiz.Modules.Products.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Products.Services;

public sealed record ProductPriceInput(decimal? MinQuantity, decimal Price, string? CustomerGroup, DateOnly? ValidFrom, DateOnly? ValidTo);

/// <summary>A further price as the events and the API carry it (other modules work out the price of a line with it).</summary>
public sealed record PriceTierPayload(decimal MinQuantity, decimal Price, string? CustomerGroup, string? ValidFrom, string? ValidTo);

/// <summary>
/// Further prices of an article: from a quantity on (Staffelpreis), for a customer group, for a period. The price of a line is the lowest that fits
/// (quantity reached, group matches or none given, date inside the period); without one, the sales price.
/// </summary>
public sealed class PricingService(ProductsDbContext db, ILookups lookups)
{
    public const string GroupList = "crm.group";

    /// <summary>The price for a quantity, a customer group and a day; null when the article has no price at all.</summary>
    public static decimal? Resolve(decimal? salesPrice, IEnumerable<PriceTierPayload> tiers, decimal quantity, string? group, DateOnly day)
    {
        var fitting = tiers.Where(t => t.MinQuantity <= quantity && (t.CustomerGroup is null || t.CustomerGroup == group)
            && (t.ValidFrom is null || string.CompareOrdinal(t.ValidFrom, day.ToString("yyyy-MM-dd")) <= 0)
            && (t.ValidTo is null || string.CompareOrdinal(t.ValidTo, day.ToString("yyyy-MM-dd")) >= 0)).Select(t => (decimal?)t.Price);
        return fitting.Append(salesPrice).Where(p => p is not null).Min();
    }

    public static PriceTierPayload Payload(ProductPrice p)
        => new(p.MinQuantity, p.Price, p.CustomerGroup, p.ValidFrom?.ToString("yyyy-MM-dd"), p.ValidTo?.ToString("yyyy-MM-dd"));

    public async Task<ChangeResult<ProductPrice>> AddAsync(long productId, ProductPriceInput input, CancellationToken ct = default)
    {
        if (!await db.Product.AnyAsync(p => p.Id == productId, ct))
        {
            return ChangeResult<ProductPrice>.Fail(string.Empty, "Den Artikel gibt es nicht (mehr).");
        }

        var quantity = input.MinQuantity ?? 1m;
        if (quantity <= 0)
        {
            return ChangeResult<ProductPrice>.Fail(nameof(ProductPriceInput.MinQuantity), "Die Menge muss größer als 0 sein.");
        }

        if (input.Price < 0)
        {
            return ChangeResult<ProductPrice>.Fail(nameof(ProductPriceInput.Price), "Der Preis kann nicht negativ sein.");
        }

        if (input.ValidFrom is { } from && input.ValidTo is { } to && to < from)
        {
            return ChangeResult<ProductPrice>.Fail(nameof(ProductPriceInput.ValidTo), "Das Ende liegt vor dem Beginn.");
        }

        var group = string.IsNullOrWhiteSpace(input.CustomerGroup) ? null : input.CustomerGroup.Trim();
        if (group is not null && (await lookups.ValuesAsync(GroupList, true, ct)).All(v => v.Key != group))
        {
            return ChangeResult<ProductPrice>.Fail(nameof(ProductPriceInput.CustomerGroup), "Diese Kundengruppe steht nicht in der Liste.");
        }

        var price = new ProductPrice { ProductId = productId, MinQuantity = quantity, Price = input.Price, CustomerGroup = group, ValidFrom = input.ValidFrom, ValidTo = input.ValidTo };
        db.ProductPrice.Add(price);
        await db.SaveChangesAsync(ct);
        await PublishAsync(productId, ct);
        return ChangeResult<ProductPrice>.Ok(price);
    }

    public async Task<bool> RemoveAsync(long productId, long priceId, CancellationToken ct = default)
    {
        var price = await db.ProductPrice.FirstOrDefaultAsync(p => p.Id == priceId && p.ProductId == productId, ct);
        if (price is null)
        {
            return false;
        }

        db.ProductPrice.Remove(price);
        await db.SaveChangesAsync(ct);
        await PublishAsync(productId, ct);
        return true;
    }

    /// <summary>A change of the prices is a change of the article: the other modules learn the new prices from its event.</summary>
    private async Task PublishAsync(long productId, CancellationToken ct)
    {
        var product = await db.Product.Include(p => p.Category).Include(p => p.Prices).FirstAsync(p => p.Id == productId, ct);
        db.Publish(ProductsModule.Events.ProductUpdated, 1, ProductService.Payload(product));
        await db.SaveChangesAsync(ct);
    }
}
