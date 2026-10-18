using System.Globalization;
using MatBiz.Modules.Purchasing.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Purchasing.Services;

public sealed record OrderInput
{
    public long SupplierId { get; init; }

    public DateOnly? OrderDate { get; init; }

    public DateOnly? ExpectedDate { get; init; }

    public string? SupplierReference { get; init; }

    public string? Notes { get; init; }

    public string? Remarks { get; init; }

    /// <summary>The custom fields; left out, they stay as they are.</summary>
    public System.Text.Json.JsonElement? CustomFields { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }
}

/// <summary>A line as a person or the API sends it. With an article, what is left out comes from the supplier's price (price, article number) and the article (text, unit, VAT).</summary>
public sealed record PurchaseLineInput
{
    public long? ProductId { get; init; }

    public string? Description { get; init; }

    public decimal? Quantity { get; init; }

    public decimal? UnitPrice { get; init; }

    public string? SupplierSku { get; init; }
}

/// <summary>What arrived of one line.</summary>
public sealed record ReceiptLineInput(long LineId, decimal Quantity);

public sealed record ReceiptInput(DateOnly? ReceiptDate, string? DeliveryNote, IReadOnlyList<ReceiptLineInput> Lines);

/// <summary>The payload of the order events (version 1).</summary>
public sealed record PurchaseEventPayload(long Id, string Number, string Status, long SupplierId, string SupplierNumber, string SupplierName,
    decimal NetTotal, decimal GrossTotal, string Currency, string? ExpectedDate);

/// <summary>An article and its quantity in a goods receipt.</summary>
public sealed record ReceivedItem(long? ProductId, string? ProductNumber, string Description, decimal Quantity, string Unit);

/// <summary>The payload of <c>purchasing.goods.received</c> (version 1): one delivery, with the articles and quantities that arrived.</summary>
public sealed record GoodsReceivedPayload(long ReceiptId, long OrderId, string OrderNumber, long SupplierId, string SupplierName, string ReceiptDate,
    string? DeliveryNote, IReadOnlyList<ReceivedItem> Items, bool OrderComplete);

public sealed record ChangeResult<T>(T? Value, IReadOnlyDictionary<string, string> Errors) where T : class
{
    public bool Succeeded => Value is not null && Errors.Count == 0;

    public static ChangeResult<T> Ok(T value) => new(value, new Dictionary<string, string>());

    public static ChangeResult<T> Fail(IReadOnlyDictionary<string, string> errors) => new(null, errors);

    public static ChangeResult<T> Fail(string field, string message) => new(null, new Dictionary<string, string> { [field] = message });
}

/// <summary>
/// The business rules of purchase orders, for the pages and the REST API alike: a blocked supplier gets no order, lines take the supplier's price,
/// an order is sent once and then only received (also in parts, never more than ordered without saying so) or cancelled, the events.
/// </summary>
public sealed class PurchasingService(PurchasingDbContext db, ISettings settings, TimeProvider clock, ICustomFields customFields)
{
    public DateOnly Today => Fmt.Today(clock);

    public string Currency => settings.Get("products", "currency") ?? "EUR";

    public IQueryable<PurchaseOrder> Query() => db.PurchaseOrder.AsNoTracking();

    public Task<PurchaseOrder?> FindAsync(long id, CancellationToken ct = default)
        => db.PurchaseOrder.Include(o => o.Lines.OrderBy(l => l.Position)).FirstOrDefaultAsync(o => o.Id == id, ct);

    public Task<List<GoodsReceipt>> ReceiptsAsync(long orderId, CancellationToken ct = default)
        => db.GoodsReceipt.AsNoTracking().Include(r => r.Lines).Where(r => r.OrderId == orderId).OrderBy(r => r.Id).ToListAsync(ct);

    public Task<List<SupplierRef>> SuppliersAsync(CancellationToken ct = default)
        => db.SupplierRef.AsNoTracking().Where(s => !s.IsDeleted && s.Status == "Active").OrderBy(s => s.Name).ToListAsync(ct);

    /// <summary>The articles to choose for a supplier: the ones with a price of this supplier first (with that price), then all others.</summary>
    public async Task<List<(ProductRef Product, PriceRef? Price)>> ProductsForAsync(long supplierId, CancellationToken ct = default)
    {
        var products = await db.ProductRef.AsNoTracking().Where(p => !p.IsDeleted && p.Status != "Discontinued").OrderBy(p => p.Name).ToListAsync(ct);
        var prices = await db.PriceRef.AsNoTracking().Where(p => p.SupplierId == supplierId).ToDictionaryAsync(p => p.ProductId, ct);
        return [.. products.Select(p => (p, prices.GetValueOrDefault(p.ProductId))).OrderBy(x => x.Item2 is null).ThenBy(x => x.p.Name)];
    }

    public async Task<bool> KnowsCatalogAsync(CancellationToken ct = default) => await db.SupplierRef.AnyAsync(ct);

    public static bool IsEditable(PurchaseOrder o) => o.Status == PurchaseStatus.Draft;

    public static bool CanReceive(PurchaseOrder o) => o.Status is PurchaseStatus.Ordered or PurchaseStatus.PartiallyReceived;

    public static bool CanCancel(PurchaseOrder o) => o.Status is PurchaseStatus.Draft or PurchaseStatus.Ordered or PurchaseStatus.PartiallyReceived;

    // ------------------------------------------------------------------------------------------------ orders

    public async Task<ChangeResult<PurchaseOrder>> CreateAsync(OrderInput input, CancellationToken ct = default)
    {
        var supplier = await db.SupplierRef.AsNoTracking().FirstOrDefaultAsync(s => s.SupplierId == input.SupplierId && !s.IsDeleted, ct);
        if (supplier is null)
        {
            return ChangeResult<PurchaseOrder>.Fail(nameof(OrderInput.SupplierId), "Bitte wähle einen Lieferanten.");
        }

        if (supplier.Status == "Blocked")
        {
            return ChangeResult<PurchaseOrder>.Fail(nameof(OrderInput.SupplierId), $"{supplier.Name} ist gesperrt; bei gesperrten Lieferanten wird nicht bestellt.");
        }

        var order = new PurchaseOrder
        {
            Number = await NextNumberAsync(ct),
            Currency = Currency,
            StatusDate = clock.GetUtcNow().UtcDateTime,
            Notes = settings.Get(PurchasingModule.ModuleId, PurchasingModule.Settings.DeliveryAddress),
        };
        var custom = await customFields.ValidateAsync(PurchasingModule.Records.Order, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), null, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<PurchaseOrder>.Fail(custom.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value));
        }

        order.CustomValues = custom.Json;
        Copy(order, supplier);
        Apply(order, input, isNew: true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.PurchaseOrder.Add(order);
        await db.SaveChangesAsync(ct);
        db.Publish(PurchasingModule.Events.OrderCreated, 1, Payload(order));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<PurchaseOrder>.Ok(order);
    }

    public async Task<ChangeResult<PurchaseOrder>> UpdateAsync(long id, OrderInput input, CancellationToken ct = default)
    {
        var order = await db.PurchaseOrder.FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null)
        {
            return ChangeResult<PurchaseOrder>.Fail(string.Empty, "Die Bestellung gibt es nicht (mehr).");
        }

        if (!IsEditable(order))
        {
            return ChangeResult<PurchaseOrder>.Fail("Status", "Eine bestellte Bestellung kann nicht mehr geändert werden.");
        }

        if (input.SupplierId != order.SupplierId)
        {
            return ChangeResult<PurchaseOrder>.Fail(nameof(OrderInput.SupplierId), "Der Lieferant einer Bestellung bleibt; lege für einen anderen eine neue an.");
        }

        var custom = await customFields.ValidateAsync(PurchasingModule.Records.Order, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), order.CustomValues, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<PurchaseOrder>.Fail(custom.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value));
        }

        order.CustomValues = custom.Json;
        Apply(order, input, isNew: false);
        await db.SaveChangesAsync(ct);
        return ChangeResult<PurchaseOrder>.Ok(order);
    }

    public async Task<string?> DeleteAsync(long id, CancellationToken ct = default)
    {
        var order = await db.PurchaseOrder.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null)
        {
            return "Die Bestellung gibt es nicht (mehr).";
        }

        if (!IsEditable(order))
        {
            return "Nur Entwürfe können gelöscht werden; storniere eine Bestellung stattdessen.";
        }

        db.PurchaseLine.RemoveRange(order.Lines);
        db.PurchaseOrder.Remove(order);
        await db.SaveChangesAsync(ct);
        return null;
    }

    // ------------------------------------------------------------------------------------------------ lines

    public async Task<ChangeResult<PurchaseLine>> AddLineAsync(long orderId, PurchaseLineInput input, CancellationToken ct = default)
    {
        var order = await db.PurchaseOrder.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null)
        {
            return ChangeResult<PurchaseLine>.Fail(string.Empty, "Die Bestellung gibt es nicht (mehr).");
        }

        if (!IsEditable(order))
        {
            return ChangeResult<PurchaseLine>.Fail("Status", "Eine bestellte Bestellung kann nicht mehr geändert werden.");
        }

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        ProductRef? product = null;
        PriceRef? price = null;
        if (input.ProductId is { } productId)
        {
            product = await db.ProductRef.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == productId && !p.IsDeleted, ct);
            price = await db.PriceRef.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == productId && p.SupplierId == order.SupplierId, ct);
            if (product is null)
            {
                errors[nameof(PurchaseLineInput.ProductId)] = "Diesen Artikel gibt es nicht.";
            }
        }

        var description = input.Description?.Trim() is { Length: > 0 } text ? text : product?.Name;
        if (string.IsNullOrWhiteSpace(description))
        {
            errors[nameof(PurchaseLineInput.Description)] = "Bitte wähle einen Artikel oder gib einen Text ein.";
        }

        var quantity = input.Quantity ?? price?.MinQuantity ?? 1m;
        if (quantity <= 0 || quantity > 1_000_000)
        {
            errors[nameof(PurchaseLineInput.Quantity)] = "Die Menge muss größer als 0 sein.";
        }

        var unitPrice = input.UnitPrice ?? price?.Price;
        if (unitPrice is null)
        {
            errors[nameof(PurchaseLineInput.UnitPrice)] = "Dieser Lieferant hat für den Artikel keinen Preis; bitte gib einen ein.";
        }
        else if (unitPrice < 0)
        {
            errors[nameof(PurchaseLineInput.UnitPrice)] = "Der Preis kann nicht negativ sein.";
        }

        if (errors.Count > 0)
        {
            return ChangeResult<PurchaseLine>.Fail(errors);
        }

        var line = new PurchaseLine
        {
            Position = order.Lines.Count == 0 ? 1 : order.Lines.Max(l => l.Position) + 1,
            ProductId = product?.ProductId,
            ProductNumber = product?.Number,
            SupplierSku = input.SupplierSku?.Trim() is { Length: > 0 } sku ? sku : price?.SupplierSku,
            Description = description!.Length > 1000 ? description[..1000] : description,
            Quantity = quantity,
            Unit = product?.Unit is { Length: > 0 } unit ? unit : "Stück",
            UnitPrice = unitPrice!.Value,
            VatRate = product?.VatRate ?? 19m,
        };
        line.NetAmount = Math.Round(line.Quantity * line.UnitPrice, 2, MidpointRounding.AwayFromZero);
        order.Lines.Add(line);
        Totals(order);
        await db.SaveChangesAsync(ct);
        return ChangeResult<PurchaseLine>.Ok(line);
    }

    public async Task<string?> RemoveLineAsync(long orderId, long lineId, CancellationToken ct = default)
    {
        var order = await db.PurchaseOrder.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order?.Lines.FirstOrDefault(l => l.Id == lineId) is not { } line)
        {
            return "Die Position gibt es nicht (mehr).";
        }

        if (!IsEditable(order))
        {
            return "Eine bestellte Bestellung kann nicht mehr geändert werden.";
        }

        order.Lines.Remove(line);
        db.PurchaseLine.Remove(line);
        var position = 1;
        foreach (var rest in order.Lines.OrderBy(l => l.Position))
        {
            rest.Position = position++;
        }

        Totals(order);
        await db.SaveChangesAsync(ct);
        return null;
    }

    // ------------------------------------------------------------------------------------------------ states

    /// <summary>Sends the order (marks it ordered): it needs lines, and the supplier must not be blocked in the meantime.</summary>
    public async Task<ChangeResult<PurchaseOrder>> PlaceAsync(long id, CancellationToken ct = default)
    {
        var order = await db.PurchaseOrder.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null)
        {
            return ChangeResult<PurchaseOrder>.Fail(string.Empty, "Die Bestellung gibt es nicht (mehr).");
        }

        if (order.Status != PurchaseStatus.Draft)
        {
            return ChangeResult<PurchaseOrder>.Fail("Status", "Diese Bestellung ist schon bestellt.");
        }

        if (order.Lines.Count == 0)
        {
            return ChangeResult<PurchaseOrder>.Fail("Lines", "Die Bestellung hat noch keine Positionen.");
        }

        if (await db.SupplierRef.AsNoTracking().AnyAsync(s => s.SupplierId == order.SupplierId && (s.Status == "Blocked" || s.IsDeleted), ct))
        {
            return ChangeResult<PurchaseOrder>.Fail("SupplierId", "Der Lieferant ist inzwischen gesperrt.");
        }

        order.Status = PurchaseStatus.Ordered;
        order.StatusDate = clock.GetUtcNow().UtcDateTime;
        db.Publish(PurchasingModule.Events.OrderPlaced, 1, Payload(order));
        await db.SaveChangesAsync(ct);
        return ChangeResult<PurchaseOrder>.Ok(order);
    }

    public async Task<ChangeResult<PurchaseOrder>> CancelAsync(long id, string? reason, CancellationToken ct = default)
    {
        var order = await db.PurchaseOrder.FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null)
        {
            return ChangeResult<PurchaseOrder>.Fail(string.Empty, "Die Bestellung gibt es nicht (mehr).");
        }

        if (!CanCancel(order))
        {
            return ChangeResult<PurchaseOrder>.Fail("Status", "Diese Bestellung kann nicht mehr storniert werden.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return ChangeResult<PurchaseOrder>.Fail("CancelReason", "Bitte gib an, warum die Bestellung storniert wird.");
        }

        order.Status = PurchaseStatus.Cancelled;
        order.CancelReason = reason.Trim();
        order.StatusDate = clock.GetUtcNow().UtcDateTime;
        db.Publish(PurchasingModule.Events.OrderCancelled, 1, Payload(order));
        await db.SaveChangesAsync(ct);
        return ChangeResult<PurchaseOrder>.Ok(order);
    }

    /// <summary>
    /// Books a delivery: the quantities that arrived per line (0 = nothing of it). More than is still open is refused unless <paramref name="allowOver"/>;
    /// the order is received when every line is, partially received otherwise. The receipt is an event with the articles and quantities.
    /// </summary>
    public async Task<ChangeResult<GoodsReceipt>> ReceiveAsync(long orderId, ReceiptInput input, bool allowOver = false, CancellationToken ct = default)
    {
        var order = await db.PurchaseOrder.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null)
        {
            return ChangeResult<GoodsReceipt>.Fail(string.Empty, "Die Bestellung gibt es nicht (mehr).");
        }

        if (!CanReceive(order))
        {
            return ChangeResult<GoodsReceipt>.Fail("Status", "Für diese Bestellung kann kein Wareneingang gebucht werden.");
        }

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var booked = new List<(PurchaseLine Line, decimal Quantity)>();
        foreach (var item in input.Lines.Where(l => l.Quantity != 0))
        {
            var line = order.Lines.FirstOrDefault(l => l.Id == item.LineId);
            if (line is null)
            {
                errors[$"Line{item.LineId}"] = "Diese Position gehört nicht zur Bestellung.";
            }
            else if (item.Quantity < 0)
            {
                errors[$"Line{item.LineId}"] = $"Position {line.Position}: Die Menge kann nicht negativ sein.";
            }
            else if (!allowOver && line.ReceivedQuantity + item.Quantity > line.Quantity)
            {
                errors[$"Line{item.LineId}"] = $"Position {line.Position}: Offen sind nur {Fmt.Number(line.Quantity - line.ReceivedQuantity, 3).TrimEnd('0').TrimEnd(',')} {line.Unit}.";
            }
            else
            {
                booked.Add((line, item.Quantity));
            }
        }

        if (errors.Count == 0 && booked.Count == 0)
        {
            errors["Lines"] = "Gib bei mindestens einer Position eine Menge ein.";
        }

        if (errors.Count > 0)
        {
            return ChangeResult<GoodsReceipt>.Fail(errors);
        }

        var receipt = new GoodsReceipt
        {
            OrderId = order.Id,
            ReceiptDate = input.ReceiptDate ?? Today,
            DeliveryNote = string.IsNullOrWhiteSpace(input.DeliveryNote) ? null : input.DeliveryNote.Trim(),
            Lines = [.. booked.Select(b => new GoodsReceiptLine { LineId = b.Line.Id, ProductId = b.Line.ProductId, Quantity = b.Quantity })],
        };
        foreach (var (line, quantity) in booked)
        {
            line.ReceivedQuantity += quantity;
        }

        var complete = order.Lines.All(l => l.ReceivedQuantity >= l.Quantity);
        order.Status = complete ? PurchaseStatus.Received : PurchaseStatus.PartiallyReceived;
        order.StatusDate = clock.GetUtcNow().UtcDateTime;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.GoodsReceipt.Add(receipt);
        await db.SaveChangesAsync(ct);
        db.Publish(PurchasingModule.Events.GoodsReceived, 1, new GoodsReceivedPayload(receipt.Id, order.Id, order.Number, order.SupplierId, order.SupplierName,
            receipt.ReceiptDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), receipt.DeliveryNote,
            [.. booked.Select(b => new ReceivedItem(b.Line.ProductId, b.Line.ProductNumber, b.Line.Description, b.Quantity, b.Line.Unit))], complete));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<GoodsReceipt>.Ok(receipt);
    }

    // ------------------------------------------------------------------------------------------------ helpers

    public static IReadOnlyList<(decimal Rate, decimal Net, decimal Vat)> VatGroups(IEnumerable<PurchaseLine> lines)
        => [.. lines.GroupBy(l => l.VatRate).OrderByDescending(g => g.Key)
            .Select(g => (g.Key, g.Sum(l => l.NetAmount), Math.Round(g.Sum(l => l.NetAmount) * g.Key / 100m, 2, MidpointRounding.AwayFromZero)))];

    public static void Totals(PurchaseOrder o)
    {
        var groups = VatGroups(o.Lines);
        o.NetTotal = groups.Sum(g => g.Net);
        o.VatTotal = groups.Sum(g => g.Vat);
        o.GrossTotal = o.NetTotal + o.VatTotal;
    }

    public static PurchaseEventPayload Payload(PurchaseOrder o)
        => new(o.Id, o.Number, o.Status.ToString(), o.SupplierId, o.SupplierNumber, o.SupplierName, o.NetTotal, o.GrossTotal, o.Currency,
            o.ExpectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    private void Apply(PurchaseOrder o, OrderInput input, bool isNew)
    {
        o.OrderDate = input.OrderDate ?? (o.OrderDate == default ? Today : o.OrderDate);
        o.ExpectedDate = input.ExpectedDate;
        o.SupplierReference = Text(input.SupplierReference);
        o.Notes = isNew ? Text(input.Notes) ?? o.Notes : Text(input.Notes);
        o.Remarks = Text(input.Remarks);
    }

    private static void Copy(PurchaseOrder o, SupplierRef s)
    {
        o.SupplierId = s.SupplierId;
        o.SupplierNumber = s.Number;
        o.SupplierName = s.Name;
        o.ContactName = s.ContactName;
        o.Street = s.Street;
        o.PostalCode = s.PostalCode;
        o.City = s.City;
        o.Country = s.Country;
        o.Email = s.Email;
        o.CustomerAccount = s.CustomerAccount;
        o.PaymentTermDays = s.PaymentTermDays;
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task<string> NextNumberAsync(CancellationToken ct)
    {
        var tenant = db.CurrentTenantId;
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO purchasing."NumberSequence" ("TenantId", "Name", "NextValue", "CreateDate", "UpdateDate")
            VALUES ({0}, 'order', 1, now(), now())
            ON CONFLICT ("TenantId", "Name") DO NOTHING
            """, [tenant], ct);
        var values = await db.Database.SqlQueryRaw<long>(
            """
            UPDATE purchasing."NumberSequence" SET "NextValue" = "NextValue" + 1, "UpdateDate" = now()
            WHERE "TenantId" = {0} AND "Name" = 'order'
            RETURNING "NextValue" - 1 AS "Value"
            """, tenant).ToListAsync(ct);
        var prefix = settings.Get(PurchasingModule.ModuleId, PurchasingModule.Settings.NumberPrefix) ?? "B-";
        var digits = Math.Clamp(settings.GetInt(PurchasingModule.ModuleId, PurchasingModule.Settings.NumberDigits, 5), 3, 10);
        return prefix + values.Single().ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
    }
}

public static class Labels
{
    public static string Of(PurchaseStatus status) => status switch
    {
        PurchaseStatus.Draft => "Entwurf",
        PurchaseStatus.Ordered => "Bestellt",
        PurchaseStatus.PartiallyReceived => "Teilweise geliefert",
        PurchaseStatus.Received => "Geliefert",
        _ => "Storniert",
    };

    public static string Tone(PurchaseStatus status) => status switch
    {
        PurchaseStatus.Draft => "plain",
        PurchaseStatus.Ordered => "info",
        PurchaseStatus.PartiallyReceived => "warn",
        PurchaseStatus.Received => "ok",
        _ => "error",
    };
}
