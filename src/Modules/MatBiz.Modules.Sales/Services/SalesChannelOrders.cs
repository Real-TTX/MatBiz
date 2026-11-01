using System.Text.Json;
using MatBiz.Modules.Sales.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatBiz.Modules.Sales.Services;

/// <summary>
/// Makes a confirmed order from an order of a sales channel (<c>channels.order.received</c>, version 1): for the customer of the setting "Kunde für
/// Bestellungen aus Kanälen", the buyer as delivery address, the reference "eBay 12-34567-89012". Prices of the channels are final prices; the lines
/// get the net price (or under the margin scheme the final price). Each order is taken once (by its reference); confirming it reserves the stock and
/// ends the offers of single pieces on the other channels.
/// </summary>
public sealed class SalesChannelOrders(SalesDbContext db, SalesService sales, ISettings settings, ILogger<SalesChannelOrders> logger) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Version != 1 || envelope.TenantId is null || envelope.Data.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var data = envelope.Data;
        var channel = Text(data, "channel") ?? "Kanal";
        var label = channel switch { "Ebay" => "eBay", "AudioMarkt" => "Audio-Markt", "HifiForum" => "HiFi-Forum", _ => channel };
        var reference = $"{label} {Text(data, "externalId")}";
        if (reference.Length > 100)
        {
            reference = reference[..100];
        }

        if (await db.SalesDocument.AnyAsync(d => d.Kind == SalesKind.Order && d.CustomerReference == reference, ct))
        {
            return;
        }

        var customerNumber = settings.Get(SalesModule.ModuleId, SalesModule.Settings.ChannelCustomer)?.Trim();
        var customer = string.IsNullOrEmpty(customerNumber) ? null
            : await db.CustomerRef.AsNoTracking().FirstOrDefaultAsync(c => c.Number == customerNumber && !c.IsDeleted, ct);
        if (customer is null)
        {
            logger.LogWarning("Bestellung {Reference}: kein Kunde für Bestellungen aus Kanälen eingestellt (Vertrieb › Einstellungen) – kein Auftrag angelegt.", reference);
            return;
        }

        var buyer = Text(data, "buyerName");
        var email = Text(data, "buyerEmail");
        var created = await sales.CreateAsync(SalesKind.Order, new DocumentInput
        {
            CustomerId = customer.CustomerId,
            CustomerReference = reference,
            Remarks = $"Bestellung über {label}" + (buyer is null ? "" : $" von {buyer}") + (email is null ? "" : $" ({email})") + ".",
        }, ct);
        if (!created.Succeeded)
        {
            logger.LogWarning("Bestellung {Reference}: der Auftrag konnte nicht angelegt werden: {Errors}", reference, string.Join("; ", created.Errors.Values));
            return;
        }

        var order = created.Value!;
        if (buyer is not null)
        {
            order.ShippingName = Cut(buyer, 200);
            order.ShippingStreet = Cut(Text(data, "street"), 200);
            order.ShippingPostalCode = Cut(Text(data, "postalCode"), 20);
            order.ShippingCity = Cut(Text(data, "city"), 100);
            order.ShippingCountry = Cut(Text(data, "country"), 2);
            await db.SaveChangesAsync(ct);
        }

        foreach (var item in data.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array ? items.EnumerateArray() : Enumerable.Empty<JsonElement>())
        {
            var quantity = Number(item, "quantity") is { } q && q > 0 ? q : 1m;
            var gross = Number(item, "price") ?? 0m;
            var title = Text(item, "title") ?? "Artikel";
            var product = item.TryGetProperty("productId", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var productId)
                ? await db.ProductRef.AsNoTracking().FirstOrDefaultAsync(r => r.ProductId == productId && !r.IsDeleted, ct)
                : null;
            var line = product is not null
                ? new LineInput { ProductId = product.ProductId, Quantity = quantity, UnitPrice = product.MarginScheme ? gross : Net(gross, product.VatRate) }
                : new LineInput { Description = title, Quantity = quantity, UnitPrice = Net(gross, 19m), VatRate = 19m };
            await sales.SaveLineAsync(order.Id, null, line, ct);
        }

        if (Number(data, "shipping") is { } shipping && shipping > 0)
        {
            await sales.SaveLineAsync(order.Id, null, new LineInput { Description = "Versand", Quantity = 1m, UnitPrice = Net(shipping, 19m), VatRate = 19m }, ct);
        }

        var confirmed = await sales.SetStatusAsync(order.Id, SalesStatus.Confirmed, null, ct);
        if (!confirmed.Succeeded)
        {
            logger.LogWarning("Bestellung {Reference}: Auftrag {Number} angelegt, aber nicht bestätigt: {Errors}", reference, order.Number, string.Join("; ", confirmed.Errors.Values));
        }
    }

    private static decimal Net(decimal gross, decimal vatRate) => Math.Round(gross / (1 + vatRate / 100m), 4, MidpointRounding.AwayFromZero);

    private static string? Cut(string? value, int max) => value is null ? null : value.Length > max ? value[..max] : value;

    private static string? Text(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static decimal? Number(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDecimal() : null;
}
