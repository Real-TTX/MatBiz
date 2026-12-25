using MatBiz.Domain.Items;

namespace MatBiz.Domain.Tax;

/// <summary>
/// The rates a stored price is turned with between net and gross: those of the country of the company on a day, and 0 for a small business, which charges no tax, so its net price and its
/// gross price are the same amount. It is the rule about the price of an item, not about the tax of a document: for a customer abroad or an exempt supply a gross price is still turned at
/// the rate at home.
/// </summary>
/// <param name="Profile">The tax profile of the company.</param>
/// <param name="SmallBusiness">Whether the company is a small business (section 19 UStG).</param>
/// <param name="Day">The day whose rates count (<see cref="SupplyDay"/>).</param>
public sealed record PriceRates(TaxProfile Profile, bool SmallBusiness, DateOnly Day)
{
    /// <summary>The percent for <paramref name="rateClass"/>; null when the country has no rate for it on the day.</summary>
    public decimal? Of(string? rateClass) => SmallBusiness ? 0m : string.IsNullOrWhiteSpace(rateClass) ? null : Profile.Rate(rateClass, Day)?.Percent;

    /// <summary><paramref name="price"/> in the mode <paramref name="to"/>; null when it has to be turned and there is no rate.</summary>
    public decimal? Convert(decimal price, PriceMode from, PriceMode to, string? rateClass) =>
        from == to ? price : Of(rateClass) is { } percent ? ItemMath.Convert(price, from, to, percent) : null;
}
