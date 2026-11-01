using System.Text.Json;
using MatBiz.Modules.Channels.Data;
using MatBiz.Sdk.Events;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Channels.Services;

/// <summary>
/// Listens to the articles (read model; an article no longer for sale ends its offers, a changed one needs an update on the channels) and to the
/// confirmed orders of the sales module (a single piece sold in MatBiz, in the shop or at the counter, ends its offers everywhere).
/// </summary>
public sealed class ChannelCatalog(ChannelsDbContext db, ChannelService channels) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Version != 1 || envelope.TenantId is null || envelope.Data.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var data = envelope.Data;
        if (envelope.Type.StartsWith("products.product.", StringComparison.Ordinal) && data.TryGetProperty("id", out var idProperty) && idProperty.TryGetInt64(out var id))
        {
            var row = await db.ProductRef.FirstOrDefaultAsync(p => p.ProductId == id, ct);
            if (row is null)
            {
                row = new ProductRef { ProductId = id };
                db.ProductRef.Add(row);
            }
            else if (row.EventDate > envelope.OccurredUtc)
            {
                return;
            }

            row.Number = Text(data, "number") ?? row.Number;
            row.Name = Text(data, "name") ?? row.Name;
            row.Status = Text(data, "status") ?? row.Status;
            row.Kind = Text(data, "kind") ?? row.Kind;
            row.ShortDescription = Text(data, "shortDescription");
            row.Manufacturer = Text(data, "manufacturer");
            row.ManufacturerNumber = Text(data, "manufacturerNumber");
            row.Category = Text(data, "category");
            row.SalesPrice = Number(data, "salesPrice");
            row.VatRate = Number(data, "vatRate") ?? row.VatRate;
            row.MarginScheme = Bool(data, "marginScheme");
            row.IsUnique = Bool(data, "isUnique");
            row.Condition = Text(data, "condition");
            row.SerialNumber = Text(data, "serialNumber");
            row.ConditionNote = Text(data, "conditionNote");
            row.CompareAtPrice = Number(data, "compareAtPrice");
            row.Handle = Text(data, "handle") ?? row.Handle;
            row.SeoTitle = Text(data, "seoTitle");
            row.SeoDescription = Text(data, "seoDescription");
            row.ParentId = data.TryGetProperty("parentId", out var parent) && parent.ValueKind == JsonValueKind.Number && parent.TryGetInt64(out var parentId) ? parentId : null;
            row.VariantValues = data.TryGetProperty("variantValues", out var values) && values.ValueKind == JsonValueKind.Object ? values.GetRawText() : null;
            row.VariantOptions = data.TryGetProperty("variantOptions", out var options) && options.ValueKind == JsonValueKind.Array ? options.GetRawText() : null;
            row.Gtin = Text(data, "gtin");

            // Older events carry no text or pictures: what is there stays.
            if (data.TryGetProperty("description", out var description) && description.ValueKind is JsonValueKind.String or JsonValueKind.Null)
            {
                row.Description = description.ValueKind == JsonValueKind.String ? description.GetString() : null;
            }

            if (data.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array)
            {
                row.Images = [.. images.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Number).Select(i => i.GetInt64())];
            }

            row.IsDeleted = envelope.Type.EndsWith(".deleted", StringComparison.Ordinal);
            row.EventDate = envelope.OccurredUtc;
            await db.SaveChangesAsync(ct);
            await channels.ProductChangedAsync(row, ct);
            await db.SaveChangesAsync(ct);
            return;
        }

        if (envelope.Type == "stock.movement.booked" && data.TryGetProperty("productId", out var moved) && moved.TryGetInt64(out var movedId))
        {
            await channels.QuantityChangedAsync(movedId, ct);
            return;
        }

        if (envelope.Type == "sales.order.confirmed" && data.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            var number = Text(data, "number") ?? "";
            foreach (var item in items.EnumerateArray())
            {
                if (item.TryGetProperty("productId", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var productId)
                    && await db.ProductRef.AsNoTracking().AnyAsync(r => r.ProductId == productId && r.IsUnique, ct))
                {
                    await channels.EndOthersAsync(productId, null, $"verkauft (Auftrag {number})", ct);
                }
            }

            await db.SaveChangesAsync(ct);
        }
    }

    private static string? Text(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static decimal? Number(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDecimal() : null;

    private static bool Bool(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;
}
