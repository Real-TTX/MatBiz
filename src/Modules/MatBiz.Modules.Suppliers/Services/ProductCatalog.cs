using MatBiz.Modules.Suppliers.Data;
using MatBiz.Sdk.Events;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Suppliers.Services;

/// <summary>
/// Keeps the read model of the articles: receives products.product.created / updated / deleted (version 1) and writes one row per article. It knows
/// the module "products" only by the contract of these events; a later event wins, an older one that arrives late changes nothing, a repeated one
/// writes the same again.
/// </summary>
public sealed class ProductCatalog(SuppliersDbContext db) : IEventHandler
{
    /// <summary>The fields of the payload this module needs (the payload may have more).</summary>
    private sealed record ProductChanged(long Id, string Number, string Name, string? Unit, string? Status);

    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Version != 1 || !SuppliersModule.ProductEvents.Contains(envelope.Type) || envelope.TenantId is null)
        {
            return;
        }

        var product = envelope.DataAs<ProductChanged>();
        var row = await db.ProductRef.FirstOrDefaultAsync(p => p.ProductId == product.Id, ct);
        if (row is null)
        {
            row = new ProductRef { ProductId = product.Id };
            db.ProductRef.Add(row);
        }
        else if (row.EventDate > envelope.OccurredUtc)
        {
            return;
        }

        row.Number = product.Number;
        row.Name = product.Name;
        row.Unit = product.Unit ?? row.Unit;
        row.Status = product.Status ?? row.Status;
        row.IsDeleted = envelope.Type.EndsWith(".deleted", StringComparison.Ordinal);
        row.EventDate = envelope.OccurredUtc;
        await db.SaveChangesAsync(ct);
    }
}
