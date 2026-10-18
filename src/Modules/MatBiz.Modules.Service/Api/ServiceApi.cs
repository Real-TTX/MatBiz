using MatBiz.Modules.Service.Data;
using MatBiz.Modules.Service.Services;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Service.Api;

public sealed record TicketItemDto(long Id, ItemKind Kind, DateOnly WorkDate, string Description, decimal Quantity, decimal UnitPrice, long? UserId);

public sealed record TicketDto(long Id, string Number, string Title, TicketKind Kind, TicketPriority Priority, TicketStatus Status, long? CustomerId, string? CustomerName,
    long? EquipmentId, long? TechnicianUserId, DateOnly? ScheduledDate, DateOnly? DoneDate, string? Description, string? Resolution, decimal Hours, decimal Amount,
    IReadOnlyList<TicketItemDto> Items)
{
    public static TicketDto Of(Ticket t)
        => new(t.Id, t.Number, t.Title, t.Kind, t.Priority, t.Status, t.CustomerId, t.CustomerName, t.EquipmentId, t.TechnicianUserId, t.ScheduledDate, t.DoneDate,
            t.Description, t.Resolution, ServiceService.Hours(t), ServiceService.Amount(t),
            [.. t.Items.Select(i => new TicketItemDto(i.Id, i.Kind, i.WorkDate, i.Description, i.Quantity, i.UnitPrice, i.UserId))]);
}

public sealed record EquipmentDto(long Id, string Number, string Name, string? SerialNumber, long? CustomerId, string? CustomerName, string? Location, DateOnly? InstalledOn,
    int? IntervalMonths, DateOnly? LastMaintenance, DateOnly? NextMaintenance, bool Active)
{
    public static EquipmentDto Of(Equipment e)
        => new(e.Id, e.Number, e.Name, e.SerialNumber, e.CustomerId, e.CustomerName, e.Location, e.InstalledOn, e.IntervalMonths, e.LastMaintenance, e.NextMaintenance, e.Active);
}

public sealed record StatusInput(TicketStatus Status, string? Resolution);

/// <summary>The REST API of service (below <c>/api/v1/service</c>): tickets with their positions, equipment and the maintenances due.</summary>
public static class ServiceApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/tickets", async (ServiceService s, TicketStatus? status, CancellationToken ct) =>
            {
                var query = s.Tickets().Include(t => t.Items).AsQueryable();
                if (status is { } st)
                {
                    query = query.Where(t => t.Status == st);
                }

                return TypedResults.Ok((await query.OrderBy(t => t.Number).ToListAsync(ct)).Select(TicketDto.Of).ToList());
            })
            .RequirePermission(ServiceModule.Permissions.Read).WithName("service.tickets.list").WithSummary("Die Serviceaufträge mit Positionen (status).");

        api.MapGet("/tickets/{id:long}", async Task<Results<Ok<TicketDto>, NotFound>> (long id, ServiceService s, CancellationToken ct)
                => await s.FindAsync(id, ct) is { } t ? TypedResults.Ok(TicketDto.Of(t)) : TypedResults.NotFound())
            .RequirePermission(ServiceModule.Permissions.Read).WithName("service.tickets.get").WithSummary("Ein Serviceauftrag.");

        api.MapPost("/tickets", async Task<Results<Created<TicketDto>, ValidationProblem>> (TicketInput input, ServiceService s, CancellationToken ct) =>
            {
                var result = await s.SaveAsync(null, input, ct);
                return result.Succeeded ? TypedResults.Created($"/api/v1/service/tickets/{result.Value!.Id}", TicketDto.Of(result.Value)) : Invalid(result.Errors);
            })
            .RequirePermission(ServiceModule.Permissions.Write).WithName("service.tickets.create").WithSummary("Einen Serviceauftrag anlegen.");

        api.MapPut("/tickets/{id:long}", async Task<Results<Ok<TicketDto>, ValidationProblem>> (long id, TicketInput input, ServiceService s, CancellationToken ct) =>
            {
                var result = await s.SaveAsync(id, input, ct);
                return result.Succeeded ? TypedResults.Ok(TicketDto.Of((await s.FindAsync(id, ct))!)) : Invalid(result.Errors);
            })
            .RequirePermission(ServiceModule.Permissions.Write).WithName("service.tickets.update").WithSummary("Einen offenen Serviceauftrag ändern (alle Felder).");

        api.MapPost("/tickets/{id:long}/items", async Task<Results<Ok<TicketDto>, ValidationProblem>> (long id, ItemInput input, ServiceService s, CancellationToken ct) =>
                await s.AddItemAsync(id, input, ct) is { } error ? Invalid(new Dictionary<string, string> { [string.Empty] = error }) : TypedResults.Ok(TicketDto.Of((await s.FindAsync(id, ct))!)))
            .RequirePermission(ServiceModule.Permissions.Write).WithName("service.tickets.items.create").WithSummary("Stunden oder Material auf einen offenen Auftrag buchen.");

        api.MapPost("/tickets/{id:long}/status", async Task<Results<Ok<TicketDto>, ValidationProblem>> (long id, StatusInput input, ServiceService s, CancellationToken ct) =>
                await s.SetStatusAsync(id, input.Status, input.Resolution, ct) is { } error
                    ? Invalid(new Dictionary<string, string> { [nameof(StatusInput.Status)] = error })
                    : TypedResults.Ok(TicketDto.Of((await s.FindAsync(id, ct))!)))
            .RequirePermission(ServiceModule.Permissions.Write).WithName("service.tickets.status").WithSummary("Den Status eines Auftrags ändern (Erledigt braucht eine Lösung).");

        api.MapGet("/equipment", async (ServiceService s, bool? due, CancellationToken ct) =>
                TypedResults.Ok((await (due == true ? s.Due() : s.EquipmentQuery()).OrderBy(e => e.Number).ToListAsync(ct)).Select(EquipmentDto.Of).ToList()))
            .RequirePermission(ServiceModule.Permissions.Read).WithName("service.equipment.list").WithSummary("Die Anlagen (due=true: nur fällige Wartungen).");

        api.MapPost("/equipment", async Task<Results<Created<EquipmentDto>, ValidationProblem>> (EquipmentInput input, ServiceService s, CancellationToken ct) =>
            {
                var result = await s.SaveEquipmentAsync(null, input, ct);
                return result.Succeeded ? TypedResults.Created($"/api/v1/service/equipment/{result.Value!.Id}", EquipmentDto.Of(result.Value)) : Invalid(result.Errors);
            })
            .RequirePermission(ServiceModule.Permissions.Equipment).WithName("service.equipment.create").WithSummary("Eine Anlage anlegen.");

        api.MapPut("/equipment/{id:long}", async Task<Results<Ok<EquipmentDto>, ValidationProblem>> (long id, EquipmentInput input, ServiceService s, CancellationToken ct) =>
            {
                var result = await s.SaveEquipmentAsync(id, input, ct);
                return result.Succeeded ? TypedResults.Ok(EquipmentDto.Of(result.Value!)) : Invalid(result.Errors);
            })
            .RequirePermission(ServiceModule.Permissions.Equipment).WithName("service.equipment.update").WithSummary("Eine Anlage ändern (alle Felder).");
    }

    private static ValidationProblem Invalid(IReadOnlyDictionary<string, string> errors)
        => TypedResults.ValidationProblem(errors.ToDictionary(e => e.Key.Length == 0 ? e.Key : char.ToLowerInvariant(e.Key[0]) + e.Key[1..], e => new[] { e.Value }),
            title: "Die Eingaben sind nicht gültig.");
}
