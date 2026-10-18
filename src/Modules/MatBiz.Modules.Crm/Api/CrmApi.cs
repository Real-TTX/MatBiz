using System.Text.Json;
using MatBiz.Modules.Crm.Data;
using MatBiz.Modules.Crm.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Crm.Api;

/// <summary>A customer as the API shows it (version 1 of the contract: fields may be added, never renamed or removed).</summary>
public sealed record CustomerDto(
    long Id,
    string Number,
    CustomerKind Kind,
    CustomerStatus Status,
    string Name,
    string? Email,
    string? Phone,
    string? Website,
    string? Street,
    string? PostalCode,
    string? City,
    string? Country,
    string? VatId,
    decimal? CreditLimit,
    long? OwnerUserId,
    IReadOnlyList<string> Tags,
    string? Remarks,
    DateTime CreateDate,
    DateTime UpdateDate,
    JsonElement? CustomFields = null)
{
    public static CustomerDto Of(Customer c) => new(c.Id, c.Number, c.Kind, c.Status, c.Name, c.Email, c.Phone, c.Website, c.Street, c.PostalCode, c.City, c.Country,
        c.VatId, c.CreditLimit, c.OwnerUserId, c.Tags, c.Remarks, DateTime.SpecifyKind(c.CreateDate, DateTimeKind.Utc), DateTime.SpecifyKind(c.UpdateDate, DateTimeKind.Utc),
        CustomFieldPost.Element(c.CustomValues));
}

public sealed record CustomerPage(IReadOnlyList<CustomerDto> Items, int Page, int PageSize, int Total);

public sealed record ContactDto(long Id, long CustomerId, string FirstName, string LastName, string? Position, string? Email, string? Phone, bool IsPrimary)
{
    public static ContactDto Of(Contact c) => new(c.Id, c.CustomerId, c.FirstName, c.LastName, c.Position, c.Email, c.Phone, c.IsPrimary);
}

public sealed record NoteDto(long Id, long CustomerId, NoteKind Kind, DateTime OccurredDate, string Text, long? CreateUserId)
{
    public static NoteDto Of(CustomerNote n) => new(n.Id, n.CustomerId, n.Kind, DateTime.SpecifyKind(n.OccurredDate, DateTimeKind.Utc), n.Text, n.CreateUserId);
}

/// <summary>
/// The REST API of the CRM (below <c>/api/v1/crm</c>; the platform has put the module's tag, the sign-in and the switch per tenant on the group).
/// Every endpoint names the right it needs; errors are problem details with the field names of the request.
/// </summary>
public static class CrmApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/customers", ListAsync)
            .RequirePermission(CrmModule.Permissions.Read)
            .WithName("crm.customers.list")
            .WithSummary("Kunden suchen und blättern (q, status, kind, page, pageSize).");

        api.MapGet("/customers/{id:long}", GetAsync)
            .RequirePermission(CrmModule.Permissions.Read)
            .WithName("crm.customers.get")
            .WithSummary("Einen Kunden lesen.");

        api.MapPost("/customers", CreateAsync)
            .RequirePermission(CrmModule.Permissions.Write)
            .WithName("crm.customers.create")
            .WithSummary("Einen Kunden anlegen; die Kundennummer vergibt MatBiz.");

        api.MapPut("/customers/{id:long}", UpdateAsync)
            .RequirePermission(CrmModule.Permissions.Write)
            .WithName("crm.customers.update")
            .WithSummary("Einen Kunden ändern (alle Felder).");

        api.MapDelete("/customers/{id:long}", DeleteAsync)
            .RequirePermission(CrmModule.Permissions.Delete)
            .WithName("crm.customers.delete")
            .WithSummary("Einen Kunden löschen (mit Ansprechpartnern und Verlauf).");

        api.MapGet("/customers/{id:long}/contacts", ContactsAsync)
            .RequirePermission(CrmModule.Permissions.Read)
            .WithName("crm.contacts.list")
            .WithSummary("Die Ansprechpartner eines Kunden.");

        api.MapPost("/customers/{id:long}/contacts", AddContactAsync)
            .RequirePermission(CrmModule.Permissions.Write)
            .WithName("crm.contacts.create")
            .WithSummary("Einen Ansprechpartner anlegen.");

        api.MapGet("/customers/{id:long}/notes", NotesAsync)
            .RequirePermission(CrmModule.Permissions.Read)
            .WithName("crm.notes.list")
            .WithSummary("Der Verlauf eines Kunden, neueste zuerst.");

        api.MapPost("/customers/{id:long}/notes", AddNoteAsync)
            .RequirePermission(CrmModule.Permissions.Write)
            .WithName("crm.notes.create")
            .WithSummary("Einen Eintrag in den Verlauf schreiben.");
    }

    private static async Task<Ok<CustomerPage>> ListAsync(CustomerService customers, string? q, CustomerStatus? status, CustomerKind? kind, int? page, int? pageSize, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var number = Math.Max(1, page ?? 1);
        var query = customers.Query();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = "%" + Like.Escape(q.Trim()) + "%";
            query = query.Where(c => EF.Functions.ILike(c.Name, pattern, "\\") || EF.Functions.ILike(c.Number, pattern, "\\") || (c.Email != null && EF.Functions.ILike(c.Email, pattern, "\\")));
        }

        if (status is { } s)
        {
            query = query.Where(c => c.Status == s);
        }

        if (kind is { } k)
        {
            query = query.Where(c => c.Kind == k);
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(c => c.Name).ThenBy(c => c.Id).Skip((number - 1) * size).Take(size).ToListAsync(ct);
        return TypedResults.Ok(new CustomerPage([.. items.Select(CustomerDto.Of)], number, size, total));
    }

    private static async Task<Results<Ok<CustomerDto>, ProblemHttpResult>> GetAsync(long id, CustomerService customers, CancellationToken ct)
        => await customers.FindAsync(id, ct) is { } c ? TypedResults.Ok(CustomerDto.Of(c)) : NotFound("Der Kunde");

    private static async Task<Results<Created<CustomerDto>, ValidationProblem>> CreateAsync(CustomerInput input, CustomerService customers, CancellationToken ct)
    {
        var result = await customers.CreateAsync(input, ct);
        return result.Succeeded
            ? TypedResults.Created($"/api/v1/crm/customers/{result.Value!.Id}", CustomerDto.Of(result.Value))
            : Invalid(result.Errors);
    }

    private static async Task<Results<Ok<CustomerDto>, ValidationProblem, ProblemHttpResult>> UpdateAsync(long id, CustomerInput input, CustomerService customers, CancellationToken ct)
    {
        var result = await customers.UpdateAsync(id, input, ct);
        if (result.Succeeded)
        {
            return TypedResults.Ok(CustomerDto.Of(result.Value!));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound("Der Kunde") : Invalid(result.Errors);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(long id, CustomerService customers, CancellationToken ct)
        => await customers.DeleteAsync(id, ct) ? TypedResults.NoContent() : NotFound("Der Kunde");

    private static async Task<Results<Ok<List<ContactDto>>, ProblemHttpResult>> ContactsAsync(long id, CustomerService customers, CancellationToken ct)
        => await customers.FindAsync(id, ct) is { } c ? TypedResults.Ok(c.Contacts.Select(ContactDto.Of).ToList()) : NotFound("Der Kunde");

    private static async Task<Results<Created<ContactDto>, ValidationProblem, ProblemHttpResult>> AddContactAsync(long id, ContactInput input, CustomerService customers, CancellationToken ct)
    {
        var result = await customers.SaveContactAsync(id, null, input, ct);
        if (result.Succeeded)
        {
            return TypedResults.Created($"/api/v1/crm/customers/{id}/contacts", ContactDto.Of(result.Value!));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound("Der Kunde") : Invalid(result.Errors);
    }

    private static async Task<Results<Ok<List<NoteDto>>, ProblemHttpResult>> NotesAsync(long id, CustomerService customers, CancellationToken ct)
    {
        if (await customers.FindAsync(id, ct) is null)
        {
            return NotFound("Der Kunde");
        }

        return TypedResults.Ok((await customers.NotesAsync(id, ct)).Select(NoteDto.Of).ToList());
    }

    private static async Task<Results<Created<NoteDto>, ValidationProblem, ProblemHttpResult>> AddNoteAsync(long id, NoteInput input, CustomerService customers, TimeProvider clock, CancellationToken ct)
    {
        var result = await customers.AddNoteAsync(id, input, clock, ct);
        if (result.Succeeded)
        {
            return TypedResults.Created($"/api/v1/crm/customers/{id}/notes", NoteDto.Of(result.Value!));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound("Der Kunde") : Invalid(result.Errors);
    }

    private static ProblemHttpResult NotFound(string what) => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: $"{what} wurde nicht gefunden.");

    private static ValidationProblem Invalid(IReadOnlyDictionary<string, string> errors)
        => TypedResults.ValidationProblem(errors.ToDictionary(e => Camel(e.Key), e => new[] { e.Value }), title: "Die Eingaben sind nicht gültig.");

    private static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
