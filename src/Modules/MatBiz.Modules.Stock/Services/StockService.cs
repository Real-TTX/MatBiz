using System.Globalization;
using MatBiz.Modules.Stock.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Stock.Services;

/// <summary>The payload of <c>stock.movement.booked</c> (version 1).</summary>
public sealed record MovementEventPayload(long MovementId, long ProductId, string? ProductNumber, string WarehouseCode, string Kind, decimal Quantity, decimal Balance,
    string? ReferenceType, long? ReferenceId);

/// <summary>The payload of <c>stock.level.low</c> (version 1): the article, what is left in all warehouses, the reorder point.</summary>
public sealed record LowStockPayload(long ProductId, string? ProductNumber, string? Name, decimal OnHand, decimal MinQuantity);

/// <summary>One article in the overview: on hand in all warehouses, reserved for confirmed orders, available, the reorder point.</summary>
public sealed class StockRow
{
    public long ProductId { get; init; }

    public string Number { get; init; } = "";

    public string Name { get; init; } = "";

    public string Unit { get; init; } = "";

    public decimal OnHand { get; init; }

    public decimal Reserved { get; init; }

    public decimal Available => OnHand - Reserved;

    public decimal? MinQuantity { get; init; }

    public bool IsLow => MinQuantity is { } min && OnHand < min;
}

/// <summary>A movement to book: the article, the warehouse (null = the default one), how much (positive in, negative out), why.</summary>
public sealed record Booking(long ProductId, long? WarehouseId, MovementKind Kind, decimal Quantity, DateOnly? Date = null, string? ReferenceType = null,
    long? ReferenceId = null, string? ReferenceLabel = null, string? Note = null, Guid? EventId = null);

/// <summary>
/// The rules of the stock: every change is a movement in the journal and an atomic change of the level (no lost update when two bookings meet);
/// manual issues may not take more than there is, issues of completed orders may (the stock then shows the shortfall); falling below the reorder
/// point publishes <c>stock.level.low</c> once, until the article is above it again.
/// </summary>
public sealed class StockService(StockDbContext db, TimeProvider clock)
{
    public DateOnly Today => Fmt.Today(clock);

    public IQueryable<StockRow> Rows()
        => db.ProductRef.AsNoTracking()
            .Where(p => !p.IsDeleted && p.Kind != "Service")
            .Select(p => new StockRow
            {
                ProductId = p.ProductId,
                Number = p.Number,
                Name = p.Name,
                Unit = p.Unit,
                OnHand = db.StockLevel.Where(l => l.ProductId == p.ProductId).Sum(l => (decimal?)l.Quantity) ?? 0,
                Reserved = db.StockReservation.Where(r => r.ProductId == p.ProductId).Sum(r => (decimal?)r.Quantity) ?? 0,
                MinQuantity = db.StockSetting.Where(s => s.ProductId == p.ProductId).Select(s => s.MinQuantity).FirstOrDefault(),
            });

    public Task<StockRow?> RowAsync(long productId, CancellationToken ct = default) => Rows().FirstOrDefaultAsync(r => r.ProductId == productId, ct);

    /// <summary>The quantity of an article in every warehouse (also those without it), the default one first.</summary>
    public async Task<List<(Warehouse Warehouse, decimal Quantity)>> LevelsAsync(long productId, CancellationToken ct = default)
    {
        var warehouses = await WarehousesAsync(ct);
        var levels = await db.StockLevel.AsNoTracking().Where(l => l.ProductId == productId).ToDictionaryAsync(l => l.WarehouseId, l => l.Quantity, ct);
        return [.. warehouses.Select(w => (w, levels.GetValueOrDefault(w.Id)))];
    }

    public IQueryable<StockMovement> Movements() => db.StockMovement.AsNoTracking();

    public Task<List<StockReservation>> ReservationsAsync(long productId, CancellationToken ct = default)
        => db.StockReservation.AsNoTracking().Where(r => r.ProductId == productId).OrderBy(r => r.OrderNumber).ToListAsync(ct);

    public Task<Dictionary<long, ProductRef>> ProductsAsync(IEnumerable<long> ids, CancellationToken ct = default)
    {
        var list = ids.Distinct().ToList();
        return db.ProductRef.AsNoTracking().Where(p => list.Contains(p.ProductId)).ToDictionaryAsync(p => p.ProductId, ct);
    }

    public Task<List<Warehouse>> WarehousesAsync(CancellationToken ct = default)
        => db.Warehouse.AsNoTracking().OrderByDescending(w => w.IsDefault).ThenBy(w => w.Code).ToListAsync(ct);

    public async Task<bool> KnowsProductsAsync(CancellationToken ct = default) => await db.ProductRef.AnyAsync(ct);

    /// <summary>The default warehouse; the first one ("HL", Hauptlager) is made when it is needed.</summary>
    public async Task<Warehouse> DefaultWarehouseAsync(CancellationToken ct = default)
    {
        if (await db.Warehouse.OrderByDescending(w => w.IsDefault).ThenBy(w => w.Id).FirstOrDefaultAsync(ct) is { } existing)
        {
            return existing;
        }

        var warehouse = new Warehouse { Code = "HL", Name = "Hauptlager", IsDefault = true };
        db.Warehouse.Add(warehouse);
        await db.SaveChangesAsync(ct);
        return warehouse;
    }

    // ------------------------------------------------------------------------------------------------ bookings

    /// <summary>Books one movement (see the class). Returns the movement, or an error text.</summary>
    public async Task<(StockMovement? Movement, string? Error)> BookAsync(Booking booking, bool allowNegative, CancellationToken ct = default)
    {
        if (booking.Quantity == 0)
        {
            return (null, "Die Menge ist 0.");
        }

        if (Math.Abs(booking.Quantity) > 10_000_000)
        {
            return (null, "Die Menge ist zu groß.");
        }

        var warehouse = booking.WarehouseId is { } wid ? await db.Warehouse.FirstOrDefaultAsync(w => w.Id == wid, ct) : await DefaultWarehouseAsync(ct);
        if (warehouse is null)
        {
            return (null, "Dieses Lager gibt es nicht.");
        }

        if (booking.EventId is { } eventId && await db.StockMovement.AnyAsync(m => m.EventId == eventId && m.ProductId == booking.ProductId && m.WarehouseId == warehouse.Id, ct))
        {
            return (null, null);
        }

        var tenant = db.CurrentTenantId;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!allowNegative && booking.Quantity < 0)
        {
            var current = await db.StockLevel.Where(l => l.ProductId == booking.ProductId && l.WarehouseId == warehouse.Id).Select(l => (decimal?)l.Quantity).FirstOrDefaultAsync(ct) ?? 0;
            if (current + booking.Quantity < 0)
            {
                return (null, $"Im Lager {warehouse.Code} sind nur {Quantity(current)} vorhanden.");
            }
        }

        var balances = await db.Database.SqlQueryRaw<decimal>(
            """
            INSERT INTO stock."StockLevel" ("TenantId", "ProductId", "WarehouseId", "Quantity", "CreateDate", "UpdateDate")
            VALUES ({0}, {1}, {2}, {3}, now(), now())
            ON CONFLICT ("TenantId", "ProductId", "WarehouseId") DO UPDATE SET "Quantity" = stock."StockLevel"."Quantity" + EXCLUDED."Quantity", "UpdateDate" = now()
            RETURNING "Quantity" AS "Value"
            """, tenant, booking.ProductId, warehouse.Id, booking.Quantity).ToListAsync(ct);

        var movement = new StockMovement
        {
            ProductId = booking.ProductId,
            WarehouseId = warehouse.Id,
            Kind = booking.Kind,
            Quantity = booking.Quantity,
            Balance = balances.Single(),
            MovementDate = booking.Date ?? Today,
            ReferenceType = booking.ReferenceType,
            ReferenceId = booking.ReferenceId,
            ReferenceLabel = booking.ReferenceLabel is { Length: > 200 } label ? label[..200] : booking.ReferenceLabel,
            Note = booking.Note is { Length: > 500 } note ? note[..500] : booking.Note,
            EventId = booking.EventId,
        };
        db.StockMovement.Add(movement);
        await db.SaveChangesAsync(ct);
        var product = await db.ProductRef.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == booking.ProductId, ct);
        db.Publish(StockModule.Events.MovementBooked, 1, new MovementEventPayload(movement.Id, movement.ProductId, product?.Number, warehouse.Code, movement.Kind.ToString(),
            movement.Quantity, movement.Balance, movement.ReferenceType, movement.ReferenceId));
        await WatchAsync(booking.ProductId, product, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (movement, null);
    }

    /// <summary>An inventory count: books the difference between what is counted and what the warehouse shows.</summary>
    public async Task<(StockMovement? Movement, string? Error)> CountAsync(long productId, long? warehouseId, decimal counted, string? note, CancellationToken ct = default)
    {
        if (counted < 0)
        {
            return (null, "Gezählt wird ab 0.");
        }

        var warehouse = warehouseId is { } wid ? await db.Warehouse.FirstOrDefaultAsync(w => w.Id == wid, ct) : await DefaultWarehouseAsync(ct);
        if (warehouse is null)
        {
            return (null, "Dieses Lager gibt es nicht.");
        }

        var current = await db.StockLevel.Where(l => l.ProductId == productId && l.WarehouseId == warehouse.Id).Select(l => (decimal?)l.Quantity).FirstOrDefaultAsync(ct) ?? 0;
        if (current == counted)
        {
            return (null, "Der Bestand stimmt schon; es gibt nichts zu buchen.");
        }

        return await BookAsync(new Booking(productId, warehouse.Id, MovementKind.Adjustment, counted - current, Note: note ?? "Inventur"), allowNegative: true, ct);
    }

    /// <summary>Moves a quantity from one warehouse to another (two movements; the source may not go below zero).</summary>
    public async Task<string?> TransferAsync(long productId, long fromId, long toId, decimal quantity, string? note, CancellationToken ct = default)
    {
        if (fromId == toId)
        {
            return "Quelle und Ziel sind dasselbe Lager.";
        }

        if (quantity <= 0)
        {
            return "Die Menge muss größer als 0 sein.";
        }

        var to = await db.Warehouse.FirstOrDefaultAsync(w => w.Id == toId, ct);
        if (to is null)
        {
            return "Das Ziellager gibt es nicht.";
        }

        var (_, error) = await BookAsync(new Booking(productId, fromId, MovementKind.Transfer, -quantity, ReferenceLabel: "nach " + to.Code, Note: note), allowNegative: false, ct);
        if (error is not null)
        {
            return error;
        }

        var from = await db.Warehouse.AsNoTracking().FirstAsync(w => w.Id == fromId, ct);
        (_, error) = await BookAsync(new Booking(productId, toId, MovementKind.Transfer, quantity, ReferenceLabel: "von " + from.Code, Note: note), allowNegative: true, ct);
        return error;
    }

    /// <summary>Sets the reorder point of an article (null = not watched).</summary>
    public async Task<string?> SetMinimumAsync(long productId, decimal? minimum, CancellationToken ct = default)
    {
        if (minimum is < 0)
        {
            return "Der Meldebestand kann nicht negativ sein.";
        }

        var setting = await db.StockSetting.FirstOrDefaultAsync(s => s.ProductId == productId, ct);
        if (setting is null)
        {
            setting = new StockSetting { ProductId = productId };
            db.StockSetting.Add(setting);
        }

        setting.MinQuantity = minimum;
        await db.SaveChangesAsync(ct);
        await WatchAsync(productId, await db.ProductRef.AsNoTracking().FirstOrDefaultAsync(p => p.ProductId == productId, ct), ct);
        await db.SaveChangesAsync(ct);
        return null;
    }

    // ------------------------------------------------------------------------------------------------ reservations

    /// <summary>Holds the quantities of a confirmed order (replacing what it held before).</summary>
    public async Task ReserveAsync(long orderId, string orderNumber, IEnumerable<(long ProductId, decimal Quantity)> items, CancellationToken ct = default)
    {
        await db.StockReservation.Where(r => r.OrderId == orderId).ExecuteDeleteAsync(ct);
        foreach (var group in items.GroupBy(i => i.ProductId))
        {
            db.StockReservation.Add(new StockReservation { OrderId = orderId, OrderNumber = orderNumber, ProductId = group.Key, Quantity = group.Sum(i => i.Quantity) });
        }

        await db.SaveChangesAsync(ct);
    }

    public Task ReleaseAsync(long orderId, CancellationToken ct = default) => db.StockReservation.Where(r => r.OrderId == orderId).ExecuteDeleteAsync(ct);

    // ------------------------------------------------------------------------------------------------ warehouses

    public async Task<string?> SaveWarehouseAsync(long? id, string? code, string? name, string? address, bool isDefault, CancellationToken ct = default)
    {
        code = code?.Trim().ToUpperInvariant() ?? string.Empty;
        name = name?.Trim() ?? string.Empty;
        if (code.Length is 0 or > 20 || !code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            return "Das Kürzel hat 1 bis 20 Buchstaben, Ziffern, - oder _.";
        }

        if (name.Length is 0 or > 100)
        {
            return "Bitte gib einen Namen ein (höchstens 100 Zeichen).";
        }

        if (await db.Warehouse.AnyAsync(w => w.Code == code && w.Id != id, ct))
        {
            return "Dieses Kürzel gibt es schon.";
        }

        var warehouse = id is { } existing ? await db.Warehouse.FirstOrDefaultAsync(w => w.Id == existing, ct) : new Warehouse();
        if (warehouse is null)
        {
            return "Das Lager gibt es nicht (mehr).";
        }

        warehouse.Code = code;
        warehouse.Name = name;
        warehouse.Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
        if (isDefault || !await db.Warehouse.AnyAsync(w => w.IsDefault && w.Id != id, ct))
        {
            await db.Warehouse.Where(w => w.IsDefault && w.Id != id).ExecuteUpdateAsync(s => s.SetProperty(w => w.IsDefault, false), ct);
            warehouse.IsDefault = true;
        }

        if (id is null)
        {
            db.Warehouse.Add(warehouse);
        }

        await db.SaveChangesAsync(ct);
        return null;
    }

    public static string Quantity(decimal value) => Fmt.Number(value, value == decimal.Truncate(value) ? 0 : 3);

    /// <summary>Publishes <c>stock.level.low</c> when an article falls below its reorder point, and clears the mark when it is above it again.</summary>
    private async Task WatchAsync(long productId, ProductRef? product, CancellationToken ct)
    {
        var setting = await db.StockSetting.FirstOrDefaultAsync(s => s.ProductId == productId, ct);
        if (setting?.MinQuantity is not { } min)
        {
            if (setting is { IsLow: true })
            {
                setting.IsLow = false;
            }

            return;
        }

        var onHand = await db.StockLevel.Where(l => l.ProductId == productId).SumAsync(l => (decimal?)l.Quantity, ct) ?? 0;
        var low = onHand < min;
        if (low && !setting.IsLow)
        {
            db.Publish(StockModule.Events.LevelLow, 1, new LowStockPayload(productId, product?.Number, product?.Name, onHand, min));
        }

        setting.IsLow = low;
    }
}

public static class Labels
{
    public static string Of(MovementKind kind) => kind switch
    {
        MovementKind.Receipt => "Zugang",
        MovementKind.Issue => "Abgang",
        MovementKind.Adjustment => "Inventur",
        _ => "Umbuchung",
    };

    public static string Icon(MovementKind kind) => kind switch
    {
        MovementKind.Receipt => "download",
        MovementKind.Issue => "upload",
        MovementKind.Adjustment => "check-square",
        _ => "arrow-right",
    };

    public static string Signed(decimal value) => (value > 0 ? "+" : "") + StockService.Quantity(value);

    public static string Format(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
