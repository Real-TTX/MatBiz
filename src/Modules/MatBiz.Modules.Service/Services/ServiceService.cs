using System.Globalization;
using System.Runtime.CompilerServices;
using MatBiz.Modules.Service.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Service.Services;

public sealed record EquipmentInput
{
    public string Name { get; init; } = "";

    public string? SerialNumber { get; init; }

    public long? CustomerId { get; init; }

    public string? CustomerName { get; init; }

    public string? Location { get; init; }

    public DateOnly? InstalledOn { get; init; }

    public int? IntervalMonths { get; init; }

    public DateOnly? NextMaintenance { get; init; }

    public bool Active { get; init; } = true;

    public string? Notes { get; init; }

    /// <summary>The custom fields; left out, they stay as they are.</summary>
    public System.Text.Json.JsonElement? CustomFields { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }
}

public sealed record TicketInput
{
    public string Title { get; init; } = "";

    public TicketKind Kind { get; init; } = TicketKind.Repair;

    public TicketPriority Priority { get; init; } = TicketPriority.Normal;

    public long? CustomerId { get; init; }

    public string? CustomerName { get; init; }

    public long? EquipmentId { get; init; }

    public long? TechnicianUserId { get; init; }

    public DateOnly? ScheduledDate { get; init; }

    public string? Description { get; init; }

    /// <summary>The custom fields; left out, they stay as they are.</summary>
    public System.Text.Json.JsonElement? CustomFields { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }
}

public sealed record ItemInput(ItemKind Kind, string? Description, decimal Quantity, decimal? UnitPrice, DateOnly? WorkDate = null);

public sealed record TicketItemPayload(string Kind, string Description, decimal Quantity, decimal UnitPrice, decimal Amount);

public sealed record TicketEventPayload(long Id, string Number, string Title, string Kind, string Status, long? CustomerId, string? CustomerName, long? EquipmentId,
    long? TechnicianUserId, string? DoneDate, decimal Hours, decimal Amount, IReadOnlyList<TicketItemPayload> Items);

public sealed record ChangeResult<T>(T? Value, IReadOnlyDictionary<string, string> Errors) where T : class
{
    public bool Succeeded => Value is not null && Errors.Count == 0;

    public static ChangeResult<T> Ok(T value) => new(value, new Dictionary<string, string>());

    public static ChangeResult<T> Fail(IReadOnlyDictionary<string, string> errors) => new(null, errors);

    public static ChangeResult<T> Fail(string field, string message) => new(null, new Dictionary<string, string> { [field] = message });
}

/// <summary>
/// The rules of service: numbering of equipment (A-00001) and tickets (S-00001); the next maintenance follows from the interval; a ticket goes
/// New → Scheduled → In Arbeit → Erledigt → Abgerechnet (or Storniert), scheduling needs a date, completing needs a note what was done; hours and
/// material only while the ticket is open. Completing a maintenance moves the next maintenance of the equipment on by its interval.
/// </summary>
public sealed class ServiceService(ServiceDbContext db, IPlatformContext platform, IUserDirectory users, ISettings settings, TimeProvider clock, ICustomFields customFields)
{
    public DateOnly Today => Fmt.Today(clock);

    public string Currency => settings.Get("products", "currency") ?? "EUR";

    /// <summary>The price of an hour proposed for labor (setting of the module).</summary>
    public decimal HourlyRate
        => decimal.TryParse(settings.Get(ServiceModule.ModuleId, ServiceModule.Settings.HourlyRate), NumberStyles.Number, CultureInfo.InvariantCulture, out var rate) ? rate : 0m;

    /// <summary>How many days ahead a maintenance counts as due.</summary>
    public int DueDays => settings.GetInt(ServiceModule.ModuleId, ServiceModule.Settings.DueDays, 30);

    public IQueryable<Ticket> Tickets() => db.Ticket.AsNoTracking();

    public IQueryable<Equipment> EquipmentQuery() => db.Equipment.AsNoTracking();

    /// <summary>Active equipment whose next maintenance falls within <see cref="DueDays"/> (or is overdue).</summary>
    public IQueryable<Equipment> Due() => db.Equipment.AsNoTracking().Where(e => e.Active && e.NextMaintenance != null && e.NextMaintenance <= Today.AddDays(DueDays));

    public Task<Ticket?> FindAsync(long id, CancellationToken ct = default)
        => db.Ticket.Include(t => t.Equipment).Include(t => t.Items.OrderBy(i => i.WorkDate).ThenBy(i => i.Id)).FirstOrDefaultAsync(t => t.Id == id, ct);

    public Task<Equipment?> FindEquipmentAsync(long id, CancellationToken ct = default) => db.Equipment.FirstOrDefaultAsync(e => e.Id == id, ct);

    public static bool IsOpen(Ticket t) => t.Status is TicketStatus.New or TicketStatus.Scheduled or TicketStatus.InProgress;

    public static decimal Hours(Ticket t) => t.Items.Where(i => i.Kind == ItemKind.Labor).Sum(i => i.Quantity);

    public static decimal Amount(Ticket t) => t.Items.Sum(i => Math.Round(i.Quantity * i.UnitPrice, 2));

    /// <summary>The statuses a ticket may go to from its current one.</summary>
    public static IReadOnlyList<TicketStatus> NextStatuses(TicketStatus status) => status switch
    {
        TicketStatus.New => [TicketStatus.Scheduled, TicketStatus.InProgress, TicketStatus.Done, TicketStatus.Cancelled],
        TicketStatus.Scheduled => [TicketStatus.InProgress, TicketStatus.Done, TicketStatus.Cancelled],
        TicketStatus.InProgress => [TicketStatus.Scheduled, TicketStatus.Done, TicketStatus.Cancelled],
        TicketStatus.Done => [TicketStatus.Billed, TicketStatus.InProgress],
        _ => [],
    };

    public static DateOnly? NextAfter(DateOnly? from, int? months) => from is { } d && months is > 0 ? d.AddMonths(months.Value) : null;

    public async Task<ChangeResult<Equipment>> SaveEquipmentAsync(long? id, EquipmentInput input, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 200)
        {
            errors[nameof(EquipmentInput.Name)] = "Bitte gib einen Namen ein (höchstens 200 Zeichen).";
        }

        if (input.IntervalMonths is < 1 or > 120)
        {
            errors[nameof(EquipmentInput.IntervalMonths)] = "Das Intervall liegt zwischen 1 und 120 Monaten.";
        }

        if (input.InstalledOn is { } installed && installed > Today)
        {
            errors[nameof(EquipmentInput.InstalledOn)] = "Das Datum der Inbetriebnahme liegt in der Zukunft.";
        }

        if (errors.Count > 0)
        {
            return ChangeResult<Equipment>.Fail(errors);
        }

        var equipment = id is { } existing ? await db.Equipment.FirstOrDefaultAsync(e => e.Id == existing, ct) : new Equipment { Number = await NextNumberAsync("equipment", "A-", ct) };
        if (equipment is null)
        {
            return ChangeResult<Equipment>.Fail(string.Empty, "Die Anlage gibt es nicht (mehr).");
        }

        equipment.Name = input.Name.Trim();
        equipment.SerialNumber = Clean(input.SerialNumber, 100);
        equipment.CustomerId = input.CustomerId;
        equipment.CustomerName = Clean(input.CustomerName, 200);
        equipment.Location = Clean(input.Location, 200);
        equipment.InstalledOn = input.InstalledOn;
        equipment.IntervalMonths = input.IntervalMonths;
        equipment.Active = input.Active;
        equipment.Notes = Clean(input.Notes, 2000);
        var custom = await customFields.ValidateAsync(ServiceModule.Records.Equipment, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), equipment.CustomValues, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<Equipment>.Fail(custom.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value));
        }

        equipment.CustomValues = custom.Json;

        // Without an interval nothing is due; a date given wins; otherwise the date follows from the last maintenance (or the start-up).
        equipment.NextMaintenance = input.IntervalMonths is null ? null
            : input.NextMaintenance ?? equipment.NextMaintenance ?? NextAfter(equipment.LastMaintenance ?? equipment.InstalledOn ?? Today, input.IntervalMonths);
        if (id is null)
        {
            db.Equipment.Add(equipment);
        }

        await db.SaveChangesAsync(ct);
        return ChangeResult<Equipment>.Ok(equipment);
    }

    public async Task<ChangeResult<Ticket>> SaveAsync(long? id, TicketInput input, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 200)
        {
            errors[nameof(TicketInput.Title)] = "Bitte gib einen Betreff ein (höchstens 200 Zeichen).";
        }

        Equipment? equipment = null;
        if (input.EquipmentId is { } equipmentId && (equipment = await db.Equipment.AsNoTracking().FirstOrDefaultAsync(e => e.Id == equipmentId, ct)) is null)
        {
            errors[nameof(TicketInput.EquipmentId)] = "Diese Anlage gibt es nicht.";
        }

        if (input.Kind == TicketKind.Maintenance && input.EquipmentId is null)
        {
            errors[nameof(TicketInput.EquipmentId)] = "Eine Wartung gehört zu einer Anlage.";
        }

        if (input.TechnicianUserId is { } technician && (await users.MembersAsync(ct)).All(m => m.Id != technician))
        {
            errors[nameof(TicketInput.TechnicianUserId)] = "Diese Person arbeitet nicht in diesem Mandanten.";
        }

        if (errors.Count > 0)
        {
            return ChangeResult<Ticket>.Fail(errors);
        }

        var ticket = id is { } existing ? await db.Ticket.Include(t => t.Items).FirstOrDefaultAsync(t => t.Id == existing, ct) : new Ticket { Number = await NextNumberAsync("ticket", "S-", ct) };
        if (ticket is null)
        {
            return ChangeResult<Ticket>.Fail(string.Empty, "Den Auftrag gibt es nicht (mehr).");
        }

        if (id is not null && !IsOpen(ticket))
        {
            return ChangeResult<Ticket>.Fail(nameof(TicketInput.Title), "Ein erledigter oder stornierter Auftrag wird nicht mehr geändert.");
        }

        ticket.Title = input.Title.Trim();
        ticket.Kind = input.Kind;
        ticket.Priority = input.Priority;
        ticket.EquipmentId = input.EquipmentId;

        // The customer of the equipment, unless one is given.
        ticket.CustomerId = input.CustomerId ?? equipment?.CustomerId;
        ticket.CustomerName = Clean(input.CustomerName, 200) ?? equipment?.CustomerName;
        ticket.TechnicianUserId = input.TechnicianUserId;
        ticket.ScheduledDate = input.ScheduledDate;
        ticket.Description = Clean(input.Description, 4000);
        var custom = await customFields.ValidateAsync(ServiceModule.Records.Ticket, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), ticket.CustomValues, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<Ticket>.Fail(custom.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value));
        }

        ticket.CustomValues = custom.Json;
        if (id is null && input.ScheduledDate is not null)
        {
            ticket.Status = TicketStatus.Scheduled;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (id is null)
        {
            db.Ticket.Add(ticket);
        }

        await db.SaveChangesAsync(ct);
        if (id is null)
        {
            db.Publish(ServiceModule.Events.TicketCreated, 1, Payload(ticket));
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return ChangeResult<Ticket>.Ok(ticket);
    }

    /// <summary>Opens a maintenance ticket for due equipment, unless one is already open for it.</summary>
    public async Task<ChangeResult<Ticket>> PlanMaintenanceAsync(long equipmentId, CancellationToken ct = default)
    {
        var equipment = await db.Equipment.AsNoTracking().FirstOrDefaultAsync(e => e.Id == equipmentId, ct);
        if (equipment is null)
        {
            return ChangeResult<Ticket>.Fail(string.Empty, "Die Anlage gibt es nicht (mehr).");
        }

        var open = await db.Ticket.AsNoTracking().FirstOrDefaultAsync(t => t.EquipmentId == equipmentId && t.Kind == TicketKind.Maintenance
            && (t.Status == TicketStatus.New || t.Status == TicketStatus.Scheduled || t.Status == TicketStatus.InProgress), ct);
        if (open is not null)
        {
            return ChangeResult<Ticket>.Fail(nameof(TicketInput.EquipmentId), $"Für diese Anlage ist die Wartung {open.Number} schon offen.");
        }

        return await SaveAsync(null, new TicketInput
        {
            Title = $"Wartung {equipment.Name}", Kind = TicketKind.Maintenance, EquipmentId = equipment.Id, ScheduledDate = equipment.NextMaintenance is { } next && next >= Today ? next : null,
        }, ct);
    }

    /// <summary>Moves a ticket on; completing it needs a note what was done, scheduling a date.</summary>
    public async Task<string?> SetStatusAsync(long id, TicketStatus status, string? resolution = null, CancellationToken ct = default)
    {
        var ticket = await db.Ticket.Include(t => t.Items).Include(t => t.Equipment).FirstOrDefaultAsync(t => t.Id == id, ct);
        if (ticket is null)
        {
            return "Den Auftrag gibt es nicht (mehr).";
        }

        if (!NextStatuses(ticket.Status).Contains(status))
        {
            return $"Von „{Labels.Of(ticket.Status)}“ geht es nicht nach „{Labels.Of(status)}“.";
        }

        if (status == TicketStatus.Scheduled && ticket.ScheduledDate is null)
        {
            return "Bitte trage zuerst einen Termin ein.";
        }

        if (!string.IsNullOrWhiteSpace(resolution))
        {
            ticket.Resolution = Clean(resolution, 4000);
        }

        if (status == TicketStatus.Done && ticket.Resolution is null)
        {
            return "Bitte beschreibe, was gemacht wurde.";
        }

        var completed = status == TicketStatus.Done;
        ticket.Status = status;
        ticket.DoneDate = completed ? Today : status == TicketStatus.Billed ? ticket.DoneDate : null;
        if (completed && ticket.Kind == TicketKind.Maintenance && ticket.Equipment is { } equipment)
        {
            equipment.LastMaintenance = Today;
            equipment.NextMaintenance = NextAfter(Today, equipment.IntervalMonths);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        if (completed)
        {
            db.Publish(ServiceModule.Events.TicketCompleted, 1, Payload(ticket));
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return null;
    }

    /// <summary>Books hours (of the signed-in person) or material on an open ticket.</summary>
    public async Task<string?> AddItemAsync(long ticketId, ItemInput input, CancellationToken ct = default)
    {
        var ticket = await db.Ticket.AsNoTracking().FirstOrDefaultAsync(t => t.Id == ticketId, ct);
        if (ticket is null)
        {
            return "Den Auftrag gibt es nicht (mehr).";
        }

        if (!IsOpen(ticket))
        {
            return "Auf einen erledigten oder stornierten Auftrag wird nichts mehr gebucht.";
        }

        var description = Clean(input.Description, 300);
        if (description is null)
        {
            return input.Kind == ItemKind.Labor ? "Bitte beschreibe die Tätigkeit." : "Bitte gib das Material an.";
        }

        if (input.Quantity <= 0 || input.Quantity > 10000 || (input.Kind == ItemKind.Labor && (input.Quantity > 24 || input.Quantity * 4 != decimal.Truncate(input.Quantity * 4))))
        {
            return input.Kind == ItemKind.Labor ? "Stunden in Viertelstunden, mehr als 0 und höchstens 24." : "Die Menge muss größer als 0 sein.";
        }

        if (input.UnitPrice is < 0)
        {
            return "Der Preis kann nicht negativ sein.";
        }

        db.TicketItem.Add(new TicketItem
        {
            TicketId = ticketId, Kind = input.Kind, Description = description, Quantity = input.Quantity, WorkDate = input.WorkDate ?? Today,
            UnitPrice = input.UnitPrice ?? (input.Kind == ItemKind.Labor ? HourlyRate : 0m), UserId = input.Kind == ItemKind.Labor ? platform.UserId : null,
        });
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> RemoveItemAsync(long ticketId, long itemId, CancellationToken ct = default)
    {
        var item = await db.TicketItem.Include(i => i.Ticket).FirstOrDefaultAsync(i => i.Id == itemId && i.TicketId == ticketId, ct);
        if (item is null)
        {
            return "Die Position gibt es nicht (mehr).";
        }

        if (!IsOpen(item.Ticket!))
        {
            return "Der Auftrag ist abgeschlossen.";
        }

        db.TicketItem.Remove(item);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public static TicketEventPayload Payload(Ticket t)
        => new(t.Id, t.Number, t.Title, t.Kind.ToString(), t.Status.ToString(), t.CustomerId, t.CustomerName, t.EquipmentId, t.TechnicianUserId,
            t.DoneDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Hours(t), Amount(t),
            [.. t.Items.Select(i => new TicketItemPayload(i.Kind.ToString(), i.Description, i.Quantity, i.UnitPrice, Math.Round(i.Quantity * i.UnitPrice, 2)))]);

    private static string? Clean(string? text, int max) => string.IsNullOrWhiteSpace(text) ? null : text.Trim() is var t && t.Length > max ? t[..max] : text.Trim();

    private async Task<string> NextNumberAsync(string name, string prefix, CancellationToken ct)
    {
        var tenant = db.CurrentTenantId;
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO service."NumberSequence" ("TenantId", "Name", "NextValue", "CreateDate", "UpdateDate")
            VALUES ({0}, {1}, 1, now(), now())
            ON CONFLICT ("TenantId", "Name") DO NOTHING
            """, [tenant, name], ct);
        var values = await db.Database.SqlQueryRaw<long>(
            """
            UPDATE service."NumberSequence" SET "NextValue" = "NextValue" + 1, "UpdateDate" = now()
            WHERE "TenantId" = {0} AND "Name" = {1}
            RETURNING "NextValue" - 1 AS "Value"
            """, tenant, name).ToListAsync(ct);
        return prefix + values.Single().ToString(CultureInfo.InvariantCulture).PadLeft(5, '0');
    }
}

public static class Labels
{
    public static string Of(TicketStatus status) => status switch
    {
        TicketStatus.New => "Neu",
        TicketStatus.Scheduled => "Geplant",
        TicketStatus.InProgress => "In Arbeit",
        TicketStatus.Done => "Erledigt",
        TicketStatus.Billed => "Abgerechnet",
        _ => "Storniert",
    };

    public static string Tone(TicketStatus status) => status switch
    {
        TicketStatus.New => "accent",
        TicketStatus.Scheduled => "plain",
        TicketStatus.InProgress => "info",
        TicketStatus.Done => "ok",
        TicketStatus.Billed => "ok",
        _ => "error",
    };

    public static string Of(TicketKind kind) => kind switch
    {
        TicketKind.Repair => "Reparatur",
        TicketKind.Maintenance => "Wartung",
        TicketKind.Installation => "Installation",
        _ => "Sonstiges",
    };

    public static string Of(TicketPriority priority) => priority switch
    {
        TicketPriority.Low => "Niedrig",
        TicketPriority.Normal => "Normal",
        TicketPriority.High => "Hoch",
        _ => "Dringend",
    };

    public static string Tone(TicketPriority priority) => priority switch
    {
        TicketPriority.High => "warn",
        TicketPriority.Urgent => "error",
        _ => "plain",
    };

    public static string Of(ItemKind kind) => kind == ItemKind.Labor ? "Arbeitszeit" : "Material";

    /// <summary>The button text to move a ticket to a status.</summary>
    public static string Action(TicketStatus status) => status switch
    {
        TicketStatus.Scheduled => "Einplanen",
        TicketStatus.InProgress => "In Arbeit",
        TicketStatus.Done => "Erledigt",
        TicketStatus.Billed => "Abgerechnet",
        _ => "Stornieren",
    };
}

/// <summary>The tile of the dashboard: open tickets and maintenances due.</summary>
public sealed class ServiceTile(ServiceService service) : IDashboardTile
{
    public string? Permission => ServiceModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var open = await service.Tickets().CountAsync(t => t.Status == TicketStatus.New || t.Status == TicketStatus.Scheduled || t.Status == TicketStatus.InProgress, ct);
        var due = await service.Due().CountAsync(ct);
        return new DashboardTileValue("Offene Serviceaufträge", Fmt.Integer(open), due == 0 ? "Keine Wartung fällig" : $"{due} Wartung(en) fällig", "wrench", "/service?stand=offen",
            due > 0 ? "warn" : null, Order: 19);
    }
}

/// <summary>The count of unassigned new tickets at the menu entry.</summary>
public sealed class NewTicketBadge(ServiceDbContext db, IPlatformContext platform) : IMenuBadge
{
    public string Href => "/service";

    public async Task<NavBadge?> GetAsync(CancellationToken ct)
    {
        if (!platform.Has(ServiceModule.Permissions.Read))
        {
            return null;
        }

        var count = await db.Ticket.CountAsync(t => t.Status == TicketStatus.New, ct);
        return count == 0 ? null : new NavBadge(Fmt.Integer(count), "accent", $"{count} neue Aufträge");
    }
}

public sealed class ServiceSearch(ServiceDbContext db) : ISearchProvider
{
    public string Title => "Service";

    public string? Permission => ServiceModule.Permissions.Read;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var like = SqlLike.Contains(text);
        var tickets = await db.Ticket.AsNoTracking()
            .Where(t => EF.Functions.ILike(t.Title, like, "\\") || EF.Functions.ILike(t.Number, like, "\\") || (t.CustomerName != null && EF.Functions.ILike(t.CustomerName, like, "\\")))
            .OrderByDescending(t => t.Id).Take(max).Select(t => new { t.Id, t.Title, t.Number, t.CustomerName, t.Status }).ToListAsync(ct);
        var equipment = await db.Equipment.AsNoTracking()
            .Where(e => EF.Functions.ILike(e.Name, like, "\\") || EF.Functions.ILike(e.Number, like, "\\") || (e.SerialNumber != null && EF.Functions.ILike(e.SerialNumber, like, "\\")))
            .OrderBy(e => e.Name).Take(max).Select(e => new { e.Id, e.Name, e.Number, e.CustomerName }).ToListAsync(ct);
        return [.. tickets.Select(t => new SearchHit(t.Title, $"{t.Number}{(t.CustomerName is null ? "" : " · " + t.CustomerName)} · {Labels.Of(t.Status)}", "/service/Details?id=" + t.Id, "wrench")),
            .. equipment.Select(e => new SearchHit(e.Name, $"{e.Number}{(e.CustomerName is null ? "" : " · " + e.CustomerName)}", "/service/Equipment?id=" + e.Id, "box"))];
    }
}

/// <summary>All tickets with hours and amount.</summary>
public sealed class TicketExport(ServiceDbContext db, IUserDirectory users) : IExportSource
{
    public string Type => "service.tickets";

    public string Label => "Serviceaufträge";

    public string ModuleId => ServiceModule.ModuleId;

    public string Permission => ServiceModule.Permissions.Read;

    public IReadOnlyList<string> Columns { get; } = ["Nummer", "Betreff", "Art", "Priorität", "Status", "Kunde", "Anlage", "Techniker", "Termin", "Erledigt am", "Stunden", "Betrag"];

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var rows = await db.Ticket.AsNoTracking().Include(t => t.Items).Include(t => t.Equipment).OrderBy(t => t.Number).ToListAsync(ct);
        var names = await users.NamesAsync(rows.Where(t => t.TechnicianUserId is not null).Select(t => t.TechnicianUserId!.Value), ct);
        var de = CultureInfo.GetCultureInfo("de-DE");
        foreach (var t in rows)
        {
            yield return
            [
                t.Number, t.Title, Labels.Of(t.Kind), Labels.Of(t.Priority), Labels.Of(t.Status), t.CustomerName, t.Equipment?.Name,
                t.TechnicianUserId is { } u ? names.GetValueOrDefault(u) : null, t.ScheduledDate is { } s ? Fmt.Date(s) : null, t.DoneDate is { } d ? Fmt.Date(d) : null,
                ServiceService.Hours(t).ToString("0.00", de), ServiceService.Amount(t).ToString("0.00", de),
            ];
        }
    }
}
