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
    JsonElement? CustomFields = null,
    long? ParentId = null,
    string? Industry = null,
    string? Group = null)
{
    public static CustomerDto Of(Customer c) => new(c.Id, c.Number, c.Kind, c.Status, c.Name, c.Email, c.Phone, c.Website, c.Street, c.PostalCode, c.City, c.Country,
        c.VatId, c.CreditLimit, c.OwnerUserId, c.Tags, c.Remarks, DateTime.SpecifyKind(c.CreateDate, DateTimeKind.Utc), DateTime.SpecifyKind(c.UpdateDate, DateTimeKind.Utc),
        CustomFieldPost.Element(c.CustomValues), c.ParentId, c.Industry, c.Group);
}

public sealed record CustomerPage(IReadOnlyList<CustomerDto> Items, int Page, int PageSize, int Total);

public sealed record ContactDto(long Id, long CustomerId, string FirstName, string LastName, string? Position, string? Email, string? Phone, bool IsPrimary,
    long? PersonId = null, string? Department = null)
{
    public static ContactDto Of(Contact c) => new(c.Id, c.CustomerId, c.FirstName, c.LastName, c.Position, c.Email, c.Phone, c.IsPrimary, c.PersonId, c.Department);
}

public sealed record PersonLinkDto(long CustomerId, string? CustomerName, string? Position, string? Department, string? Email, string? Phone, bool IsPrimary);

public sealed record PersonDto(long Id, string? Salutation, string? Title, string FirstName, string LastName, string? Email, string? Phone, string? Mobile, DateOnly? BirthDate,
    string? Remarks, IReadOnlyList<PersonLinkDto> Companies, JsonElement? CustomFields)
{
    public static PersonDto Of(Person p) => new(p.Id, p.Salutation, p.Title, p.FirstName, p.LastName, p.Email, p.Phone, p.Mobile, p.BirthDate, p.Remarks,
        [.. p.Links.Select(l => new PersonLinkDto(l.CustomerId, l.Customer?.Name, l.Position, l.Department, l.Email, l.Phone, l.IsPrimary))], CustomFieldPost.Element(p.CustomValues));
}

public sealed record AddressDto(long Id, long CustomerId, AddressKind Kind, string? Name, string? Street, string? PostalCode, string City, string? Country, bool IsDefault)
{
    public static AddressDto Of(CustomerAddress a) => new(a.Id, a.CustomerId, a.Kind, a.Name, a.Street, a.PostalCode, a.City, a.Country, a.IsDefault);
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

        api.MapGet("/customers/{id:long}/addresses", async Task<Results<Ok<List<AddressDto>>, ProblemHttpResult>> (long id, CustomerService customers, CancellationToken ct)
                => await customers.FindAsync(id, ct) is { } c ? TypedResults.Ok(c.Addresses.Select(AddressDto.Of).ToList()) : NotFound("Der Kunde"))
            .RequirePermission(CrmModule.Permissions.Read)
            .WithName("crm.addresses.list")
            .WithSummary("Die weiteren Adressen eines Kunden (Rechnung, Lieferung, sonstige).");

        api.MapPost("/customers/{id:long}/addresses", async Task<Results<Created<AddressDto>, ValidationProblem, ProblemHttpResult>> (long id, AddressInput input,
                CustomerService customers, CancellationToken ct) =>
            {
                var result = await customers.SaveAddressAsync(id, null, input, ct);
                return result.Succeeded ? TypedResults.Created($"/api/v1/crm/customers/{id}/addresses", AddressDto.Of(result.Value!))
                    : result.Errors.ContainsKey(string.Empty) ? NotFound("Der Kunde") : Invalid(result.Errors);
            })
            .RequirePermission(CrmModule.Permissions.Write)
            .WithName("crm.addresses.create")
            .WithSummary("Eine Adresse anlegen (die erste ihrer Art wird Standard).");

        api.MapGet("/persons", async (PersonService persons, string? q, CancellationToken ct) =>
            {
                var query = persons.Query().Include(p => p.Links).ThenInclude(l => l.Customer).AsQueryable();
                if (!string.IsNullOrWhiteSpace(q))
                {
                    var like = MatBiz.Sdk.Ui.SqlLike.Contains(q.Trim());
                    query = query.Where(p => EF.Functions.ILike(p.LastName, like) || EF.Functions.ILike(p.FirstName, like) || (p.Email != null && EF.Functions.ILike(p.Email, like)));
                }

                return TypedResults.Ok((await query.OrderBy(p => p.LastName).ThenBy(p => p.FirstName).Take(500).ToListAsync(ct)).Select(PersonDto.Of).ToList());
            })
            .RequirePermission(CrmModule.Permissions.Read)
            .WithName("crm.persons.list")
            .WithSummary("Die Personen mit ihren Firmen (q: Name oder E-Mail; höchstens 500).");

        api.MapGet("/persons/{id:long}", async Task<Results<Ok<PersonDto>, ProblemHttpResult>> (long id, PersonService persons, CancellationToken ct)
                => await persons.FindAsync(id, ct) is { } p ? TypedResults.Ok(PersonDto.Of(p)) : NotFound("Die Person"))
            .RequirePermission(CrmModule.Permissions.Read)
            .WithName("crm.persons.get")
            .WithSummary("Eine Person mit ihren Firmen.");

        api.MapPost("/persons", async Task<Results<Created<PersonDto>, ValidationProblem>> (PersonInput input, PersonService persons, CancellationToken ct) =>
            {
                var result = await persons.SaveAsync(null, input, ct);
                return result.Succeeded
                    ? TypedResults.Created($"/api/v1/crm/persons/{result.Value!.Id}", PersonDto.Of((await persons.FindAsync(result.Value.Id, ct))!))
                    : Invalid(result.Errors);
            })
            .RequirePermission(CrmModule.Permissions.Write)
            .WithName("crm.persons.create")
            .WithSummary("Eine Person anlegen.");

        api.MapPut("/persons/{id:long}", async Task<Results<Ok<PersonDto>, ValidationProblem, ProblemHttpResult>> (long id, PersonInput input, PersonService persons,
                CancellationToken ct) =>
            {
                var result = await persons.SaveAsync(id, input, ct);
                return result.Succeeded ? TypedResults.Ok(PersonDto.Of((await persons.FindAsync(id, ct))!))
                    : result.Errors.ContainsKey(string.Empty) ? NotFound("Die Person") : Invalid(result.Errors);
            })
            .RequirePermission(CrmModule.Permissions.Write)
            .WithName("crm.persons.update")
            .WithSummary("Eine Person ändern (die Namen gelten für alle ihre Firmen).");

        api.MapPost("/persons/{id:long}/companies", async Task<Results<Ok<PersonDto>, ValidationProblem, ProblemHttpResult>> (long id, LinkInput input, PersonService persons,
                CancellationToken ct) =>
            {
                var result = await persons.LinkAsync(id, input, ct);
                return result.Succeeded ? TypedResults.Ok(PersonDto.Of((await persons.FindAsync(id, ct))!))
                    : result.Errors.ContainsKey(string.Empty) ? NotFound("Die Person") : Invalid(result.Errors);
            })
            .RequirePermission(CrmModule.Permissions.Write)
            .WithName("crm.persons.link")
            .WithSummary("Eine Person einer Firma zuordnen oder die Zuordnung ändern (Rolle, Abteilung, dienstliche E-Mail und Telefon, Hauptkontakt).");

        api.MapDelete("/persons/{id:long}/companies/{customerId:long}", async Task<Results<NoContent, ProblemHttpResult>> (long id, long customerId, PersonService persons,
                CancellationToken ct)
                => await persons.UnlinkAsync(id, customerId, ct) ? TypedResults.NoContent() : NotFound("Die Zuordnung"))
            .RequirePermission(CrmModule.Permissions.Write)
            .WithName("crm.persons.unlink")
            .WithSummary("Die Zuordnung einer Person zu einer Firma lösen (die Person bleibt).");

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
