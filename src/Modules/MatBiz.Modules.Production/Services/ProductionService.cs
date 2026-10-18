using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using MatBiz.Modules.Production.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Events;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Production.Services;

public sealed record BomLineInput(long ComponentId, decimal Quantity);

public sealed record BomInput(IReadOnlyList<BomLineInput> Lines, string? Notes);

public sealed record ProductionOrderInput(long ProductId, decimal Quantity, DateOnly? PlannedStart, DateOnly? DueDate, string? Notes);

public sealed record ProductionCancelInput(string? Reason);

public sealed record ItemPayload(long ProductId, string Number, string Name, decimal Quantity);

public sealed record OrderEventPayload(long Id, string Number, string Status, long ProductId, string ProductNumber, string ProductName, decimal Quantity, string? CompletedDate,
    IReadOnlyList<ItemPayload> Items);

public sealed record ChangeResult<T>(T? Value, IReadOnlyDictionary<string, string> Errors) where T : class
{
    public bool Succeeded => Value is not null && Errors.Count == 0;

    public static ChangeResult<T> Ok(T value) => new(value, new Dictionary<string, string>());

    public static ChangeResult<T> Fail(string field, string message) => new(null, new Dictionary<string, string> { [field] = message });
}

/// <summary>
/// The rules of production: one bill of materials per article (no services, no article in its own tree, every component once, quantities above
/// zero); a production order needs a bill of materials and copies its components times the quantity; Geplant → Gestartet → Abgeschlossen (or
/// Storniert with a reason). The completed order is published with the components used: the stock takes them out and books the article in.
/// </summary>
public sealed class ProductionService(ProductionDbContext db, TimeProvider clock)
{
    public DateOnly Today => Fmt.Today(clock);

    public IQueryable<ProductionOrder> Orders() => db.ProductionOrder.AsNoTracking();

    public IQueryable<ProductRef> Products() => db.ProductRef.AsNoTracking().Where(p => !p.IsDeleted);

    public IQueryable<Bom> Boms() => db.Bom.AsNoTracking().Include(b => b.Lines);

    public Task<ProductionOrder?> FindAsync(long id, CancellationToken ct = default)
        => db.ProductionOrder.Include(o => o.Components.OrderBy(c => c.ComponentNumber)).FirstOrDefaultAsync(o => o.Id == id, ct);

    public Task<Bom?> BomOfAsync(long productId, CancellationToken ct = default)
        => db.Bom.AsNoTracking().Include(b => b.Lines).FirstOrDefaultAsync(b => b.ProductId == productId, ct);

    public static bool IsOpen(ProductionOrder o) => o.Status is OrderStatus.Planned or OrderStatus.Started;

    public async Task<ChangeResult<Bom>> SaveBomAsync(long productId, BomInput input, CancellationToken ct = default)
    {
        var product = await Products().FirstOrDefaultAsync(p => p.ProductId == productId, ct);
        if (product is null)
        {
            return ChangeResult<Bom>.Fail("ProductId", "Diesen Artikel gibt es nicht (oder er ist noch nicht eingelesen).");
        }

        if (product.Kind == "Service")
        {
            return ChangeResult<Bom>.Fail("ProductId", "Eine Dienstleistung wird nicht gefertigt.");
        }

        var lines = input.Lines.Where(l => l.ComponentId != 0).ToList();
        if (lines.Count == 0)
        {
            return ChangeResult<Bom>.Fail("Lines", "Eine Stückliste braucht mindestens eine Komponente.");
        }

        if (lines.Any(l => l.Quantity <= 0 || l.Quantity > 1_000_000))
        {
            return ChangeResult<Bom>.Fail("Lines", "Jede Menge muss größer als 0 sein.");
        }

        if (lines.GroupBy(l => l.ComponentId).Any(g => g.Count() > 1))
        {
            return ChangeResult<Bom>.Fail("Lines", "Jede Komponente steht nur einmal in der Stückliste.");
        }

        var ids = lines.Select(l => l.ComponentId).ToList();
        var known = await Products().Where(p => ids.Contains(p.ProductId)).ToListAsync(ct);
        if (known.Count != ids.Count)
        {
            return ChangeResult<Bom>.Fail("Lines", "Eine Komponente gibt es nicht.");
        }

        if (ids.Contains(productId) || await ContainsAsync(ids, productId, ct))
        {
            return ChangeResult<Bom>.Fail("Lines", "Der Artikel steckte damit in seiner eigenen Stückliste.");
        }

        var bom = await db.Bom.Include(b => b.Lines).FirstOrDefaultAsync(b => b.ProductId == productId, ct);
        if (bom is null)
        {
            bom = new Bom { ProductId = productId };
            db.Bom.Add(bom);
        }
        else
        {
            db.BomLine.RemoveRange(bom.Lines);
            bom.Lines.Clear();
        }

        bom.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim() is { Length: > 2000 } n ? n[..2000] : input.Notes.Trim();
        bom.Lines.AddRange(lines.Select(l => new BomLine { ComponentId = l.ComponentId, Quantity = l.Quantity }));
        await db.SaveChangesAsync(ct);
        return ChangeResult<Bom>.Ok(bom);
    }

    /// <summary>Whether one of the components (or their components, all the way down) is the article.</summary>
    private async Task<bool> ContainsAsync(List<long> components, long productId, CancellationToken ct)
    {
        var boms = await db.Bom.AsNoTracking().Include(b => b.Lines).ToListAsync(ct);
        var children = boms.ToDictionary(b => b.ProductId, b => b.Lines.Select(l => l.ComponentId).ToList());
        var seen = new HashSet<long>();
        var queue = new Queue<long>(components);
        while (queue.TryDequeue(out var id))
        {
            if (id == productId)
            {
                return true;
            }

            if (seen.Add(id) && children.TryGetValue(id, out var below))
            {
                below.ForEach(queue.Enqueue);
            }
        }

        return false;
    }

    public async Task<ChangeResult<ProductionOrder>> CreateOrderAsync(ProductionOrderInput input, CancellationToken ct = default)
    {
        if (input.Quantity <= 0 || input.Quantity > 1_000_000)
        {
            return ChangeResult<ProductionOrder>.Fail(nameof(ProductionOrderInput.Quantity), "Die Menge muss größer als 0 sein.");
        }

        if (input.PlannedStart is { } start && input.DueDate is { } due && due < start)
        {
            return ChangeResult<ProductionOrder>.Fail(nameof(ProductionOrderInput.DueDate), "Der Termin liegt vor dem Start.");
        }

        var product = await Products().FirstOrDefaultAsync(p => p.ProductId == input.ProductId, ct);
        var bom = await BomOfAsync(input.ProductId, ct);
        if (product is null || bom is null || bom.Lines.Count == 0)
        {
            return ChangeResult<ProductionOrder>.Fail(nameof(ProductionOrderInput.ProductId), "Für diesen Artikel gibt es keine Stückliste.");
        }

        var ids = bom.Lines.Select(l => l.ComponentId).ToList();
        var components = await Products().Where(p => ids.Contains(p.ProductId)).ToDictionaryAsync(p => p.ProductId, ct);
        var order = new ProductionOrder
        {
            Number = await NextNumberAsync(ct), ProductId = product.ProductId, ProductNumber = product.Number, ProductName = product.Name, Unit = product.Unit,
            Quantity = input.Quantity, PlannedStart = input.PlannedStart, DueDate = input.DueDate,
            Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim() is { Length: > 2000 } n ? n[..2000] : input.Notes.Trim(),
            Components =
            [
                .. bom.Lines.Select(l => components.GetValueOrDefault(l.ComponentId) is { } c
                    ? new OrderComponent { ComponentId = c.ProductId, ComponentNumber = c.Number, ComponentName = c.Name, Unit = c.Unit, Quantity = Math.Round(l.Quantity * input.Quantity, 3) }
                    : null).OfType<OrderComponent>(),
            ],
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.ProductionOrder.Add(order);
        await db.SaveChangesAsync(ct);
        db.Publish(ProductionModule.Events.OrderCreated, 1, Payload(order));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<ProductionOrder>.Ok(order);
    }

    public async Task<string?> StartAsync(long id, CancellationToken ct = default)
    {
        var order = await db.ProductionOrder.FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null)
        {
            return "Den Fertigungsauftrag gibt es nicht (mehr).";
        }

        if (order.Status != OrderStatus.Planned)
        {
            return "Nur ein geplanter Auftrag wird gestartet.";
        }

        order.Status = OrderStatus.Started;
        order.PlannedStart ??= Today;
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Completes an order: the stock books the components out and the article in (through the event).</summary>
    public async Task<string?> CompleteAsync(long id, CancellationToken ct = default)
    {
        var order = await db.ProductionOrder.Include(o => o.Components).FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null)
        {
            return "Den Fertigungsauftrag gibt es nicht (mehr).";
        }

        if (!IsOpen(order))
        {
            return "Der Auftrag ist schon abgeschlossen oder storniert.";
        }

        order.Status = OrderStatus.Completed;
        order.CompletedDate = Today;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        db.Publish(ProductionModule.Events.OrderCompleted, 1, Payload(order));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return null;
    }

    public async Task<string?> CancelAsync(long id, string? reason, CancellationToken ct = default)
    {
        var order = await db.ProductionOrder.Include(o => o.Components).FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null)
        {
            return "Den Fertigungsauftrag gibt es nicht (mehr).";
        }

        if (!IsOpen(order))
        {
            return "Der Auftrag ist schon abgeschlossen oder storniert.";
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return "Bitte gib einen Grund an.";
        }

        order.Status = OrderStatus.Cancelled;
        order.CancelReason = reason.Trim() is { Length: > 500 } r ? r[..500] : reason.Trim();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        db.Publish(ProductionModule.Events.OrderCancelled, 1, Payload(order));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return null;
    }

    public static OrderEventPayload Payload(ProductionOrder o)
        => new(o.Id, o.Number, o.Status.ToString(), o.ProductId, o.ProductNumber, o.ProductName, o.Quantity, o.CompletedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            [.. o.Components.Select(c => new ItemPayload(c.ComponentId, c.ComponentNumber, c.ComponentName, c.Quantity))]);

    private async Task<string> NextNumberAsync(CancellationToken ct)
    {
        var tenant = db.CurrentTenantId;
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO production."NumberSequence" ("TenantId", "Name", "NextValue", "CreateDate", "UpdateDate")
            VALUES ({0}, 'order', 1, now(), now())
            ON CONFLICT ("TenantId", "Name") DO NOTHING
            """, [tenant], ct);
        var values = await db.Database.SqlQueryRaw<long>(
            """
            UPDATE production."NumberSequence" SET "NextValue" = "NextValue" + 1, "UpdateDate" = now()
            WHERE "TenantId" = {0} AND "Name" = 'order'
            RETURNING "NextValue" - 1 AS "Value"
            """, tenant).ToListAsync(ct);
        return "FA-" + values.Single().ToString(CultureInfo.InvariantCulture).PadLeft(5, '0');
    }
}

public static class Labels
{
    public static string Of(OrderStatus status) => status switch
    {
        OrderStatus.Planned => "Geplant",
        OrderStatus.Started => "Gestartet",
        OrderStatus.Completed => "Abgeschlossen",
        _ => "Storniert",
    };

    public static string Tone(OrderStatus status) => status switch
    {
        OrderStatus.Planned => "plain",
        OrderStatus.Started => "info",
        OrderStatus.Completed => "ok",
        _ => "error",
    };
}

/// <summary>
/// The articles as production knows them, from the events of "products" (version 1). Idempotent: a newer state wins, an older one that arrives
/// late (or once more) changes nothing.
/// </summary>
public sealed class ProductCatalog(ProductionDbContext db) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Version != 1 || envelope.TenantId is null || envelope.Data.ValueKind != JsonValueKind.Object || !envelope.Data.TryGetProperty("id", out var idProperty)
            || !idProperty.TryGetInt64(out var id))
        {
            return;
        }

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

        var data = envelope.Data;
        row.Number = Text(data, "number") ?? row.Number;
        row.Name = Text(data, "name") ?? row.Name;
        row.Unit = Text(data, "unit") ?? row.Unit;
        row.Kind = Text(data, "kind") ?? row.Kind;
        row.Status = Text(data, "status") ?? row.Status;
        row.IsDeleted = envelope.Type.EndsWith(".deleted", StringComparison.Ordinal);
        row.EventDate = envelope.OccurredUtc;
        await db.SaveChangesAsync(ct);
    }

    private static string? Text(JsonElement data, string name) => data.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}

/// <summary>The tile of the dashboard: open production orders, and how many are late.</summary>
public sealed class ProductionTile(ProductionService production) : IDashboardTile
{
    public string? Permission => ProductionModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var today = production.Today;
        var open = production.Orders().Where(o => o.Status == OrderStatus.Planned || o.Status == OrderStatus.Started);
        var count = await open.CountAsync(ct);
        var late = await open.CountAsync(o => o.DueDate != null && o.DueDate < today, ct);
        return new DashboardTileValue("Offene Fertigungsaufträge", Fmt.Integer(count), late == 0 ? "keiner verspätet" : $"{Fmt.Integer(late)} verspätet", "layers",
            "/production?stand=offen", late > 0 ? "warn" : null, Order: 23);
    }
}

public sealed class ProductionSearch(ProductionDbContext db) : ISearchProvider
{
    public string Title => "Fertigung";

    public string? Permission => ProductionModule.Permissions.Read;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var like = SqlLike.Contains(text);
        var rows = await db.ProductionOrder.AsNoTracking()
            .Where(o => EF.Functions.ILike(o.Number, like, "\\") || EF.Functions.ILike(o.ProductName, like, "\\") || EF.Functions.ILike(o.ProductNumber, like, "\\"))
            .OrderByDescending(o => o.Id).Take(max).Select(o => new { o.Id, o.Number, o.ProductName, o.Quantity, o.Unit, o.Status }).ToListAsync(ct);
        return [.. rows.Select(o => new SearchHit($"{o.Number} · {o.ProductName}", $"{Fmt.Number(o.Quantity)} {o.Unit} · {Labels.Of(o.Status)}", "/production/Details?id=" + o.Id, "layers"))];
    }
}

public sealed class OrderExport(ProductionDbContext db) : IExportSource
{
    public string Type => "production.orders";

    public string Label => "Fertigungsaufträge";

    public string ModuleId => ProductionModule.ModuleId;

    public string Permission => ProductionModule.Permissions.Read;

    public IReadOnlyList<string> Columns { get; } = ["Nummer", "Artikelnummer", "Artikel", "Menge", "Einheit", "Status", "Start", "Termin", "Abgeschlossen am"];

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        foreach (var o in await db.ProductionOrder.AsNoTracking().OrderBy(o => o.Number).ToListAsync(ct))
        {
            yield return
            [
                o.Number, o.ProductNumber, o.ProductName, o.Quantity.ToString("0.###", de), o.Unit, Labels.Of(o.Status),
                o.PlannedStart is { } s ? Fmt.Date(s) : null, o.DueDate is { } d ? Fmt.Date(d) : null, o.CompletedDate is { } c ? Fmt.Date(c) : null,
            ];
        }
    }
}
