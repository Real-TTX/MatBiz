using MatBiz.Contracts.Home;
using MatBiz.Kernel.Home;

namespace MatBiz.Subscriptions.Business;

/// <summary>The key figure "Wiederkehrender Umsatz je Monat" on "Heute" (K-18): what the active subscriptions bring in a month without tax.</summary>
internal sealed class RevenueTile(SubscriptionService subscriptions) : ITile
{
    public string Id => "subscriptions.revenue";

    public string? Permission => SubscriptionsModule.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 128;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var summary = await subscriptions.SummaryAsync(null, ct);

        // the sum in the currency of the company; other currencies stand beside it, never added up with it
        var own = summary.Revenue.FirstOrDefault(r => string.Equals(r.Currency, context.Currency, StringComparison.OrdinalIgnoreCase));
        var others = summary.Revenue.Where(r => r != own).Select(r => HomeClock.Money(r.PerMonth, r.Currency, context.Culture)).ToList();
        var note = summary.Active switch
        {
            0 => context.Text("subscriptions.Tile.Revenue.None"),
            1 => context.Text("subscriptions.Tile.Revenue.One"),
            _ => context.Text("subscriptions.Tile.Revenue.Count", context.Number(summary.Active)),
        };
        return new TileDto(Id, TileKind.Kpi, context.Text("subscriptions.Tile.Revenue"))
        {
            Icon = SubscriptionsModule.SubscriptionIcon,
            Href = SubscriptionsModule.Pages,
            Kpi = new KpiTile(context.Money(own?.PerMonth ?? 0m), Note: others.Count == 0 ? note : note + " \u00b7 " + string.Join(" \u00b7 ", others)) { RawValue = own?.PerMonth ?? 0m },
        };
    }
}
