using System.Text.Json;
using MatBiz.Modules.Crm.Data;
using MatBiz.Sdk.Events;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Crm.Services;

/// <summary>
/// Which companies of the CRM are also suppliers: kept from the events of "suppliers" (a supplier names its company in the CRM). The CRM never reads
/// the suppliers' tables; a newer state wins, a late or repeated one changes nothing.
/// </summary>
public sealed class SupplierRoles(CrmDbContext db) : IEventHandler
{
    public static readonly string[] Events = ["suppliers.supplier.created", "suppliers.supplier.updated", "suppliers.supplier.deleted"];

    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Version != 1 || envelope.TenantId is null || envelope.Data.ValueKind != JsonValueKind.Object
            || !envelope.Data.TryGetProperty("id", out var idProperty) || !idProperty.TryGetInt64(out var supplierId))
        {
            return;
        }

        var row = await db.SupplierRole.FirstOrDefaultAsync(r => r.SupplierId == supplierId, ct);
        if (row is not null && row.EventDate > envelope.OccurredUtc)
        {
            return;
        }

        var data = envelope.Data;
        long? company = data.TryGetProperty("companyId", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt64(out var value) ? value : null;
        if (row is null)
        {
            row = new SupplierRole { SupplierId = supplierId };
            db.SupplierRole.Add(row);
        }

        row.CustomerId = envelope.Type.EndsWith(".deleted", StringComparison.Ordinal) ? null : company;
        row.Number = data.TryGetProperty("number", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : row.Number;
        row.Name = data.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String ? nm.GetString() ?? "" : row.Name;
        row.EventDate = envelope.OccurredUtc;
        await db.SaveChangesAsync(ct);
    }
}
