using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MatBiz.Modules.Crm.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Crm.Services;

/// <summary>What a person or the API sends to create or change a person.</summary>
public sealed record PersonInput
{
    public string? Salutation { get; init; }

    public string? Title { get; init; }

    public string FirstName { get; init; } = "";

    public string LastName { get; init; } = "";

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public string? Mobile { get; init; }

    public DateOnly? BirthDate { get; init; }

    public string? Remarks { get; init; }

    public JsonElement? CustomFields { get; init; }

    [JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }
}

/// <summary>The link of a person to a company: role, department, business e-mail and phone there, main contact or not.</summary>
public sealed record LinkInput(long CustomerId, string? Position, string? Department, string? Email, string? Phone, bool IsPrimary);

public sealed record PersonCompanyPayload(long CustomerId, string? Position, bool IsPrimary);

public sealed record PersonEventPayload(long Id, string FirstName, string LastName, string? Email, string? Phone, IReadOnlyList<PersonCompanyPayload> Companies,
    JsonElement? CustomFields = null);

/// <summary>
/// The rules of persons: a last name, a valid e-mail, a salutation from its list; links to companies (each company once, one main contact per company).
/// A change of the names reaches every link of the person. Deleting a person removes its links, the companies stay.
/// </summary>
public sealed partial class PersonService(CrmDbContext db, ICustomFields customFields, ILookups lookups)
{
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailPattern();

    public IQueryable<Person> Query() => db.Person.AsNoTracking();

    public Task<Person?> FindAsync(long id, CancellationToken ct = default)
        => db.Person.Include(p => p.Links.OrderByDescending(l => l.IsPrimary)).ThenInclude(l => l.Customer).FirstOrDefaultAsync(p => p.Id == id, ct);

    public async Task<ChangeResult<Person>> SaveAsync(long? id, PersonInput input, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(input.LastName) || input.LastName.Trim().Length > 100)
        {
            errors[nameof(PersonInput.LastName)] = "Bitte gib einen Nachnamen ein (höchstens 100 Zeichen).";
        }

        if ((input.FirstName?.Trim().Length ?? 0) > 100)
        {
            errors[nameof(PersonInput.FirstName)] = "Der Vorname ist zu lang (höchstens 100 Zeichen).";
        }

        if (!string.IsNullOrWhiteSpace(input.Email) && !EmailPattern().IsMatch(input.Email.Trim()))
        {
            errors[nameof(PersonInput.Email)] = "Das ist keine gültige E-Mail-Adresse.";
        }

        if (!string.IsNullOrWhiteSpace(input.Salutation)
            && (await lookups.ValuesAsync(CrmModule.Lists.Salutation, true, ct)).All(v => v.Key != input.Salutation))
        {
            errors[nameof(PersonInput.Salutation)] = "Diese Anrede steht nicht in der Liste.";
        }

        var person = id is { } existing ? await db.Person.Include(p => p.Links).FirstOrDefaultAsync(p => p.Id == existing, ct) : new Person();
        if (person is null)
        {
            return ChangeResult<Person>.Fail(string.Empty, "Die Person gibt es nicht (mehr).");
        }

        var custom = await customFields.ValidateAsync(CrmModule.Records.Person, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), person.CustomValues, ct);
        foreach (var (key, message) in custom.Errors)
        {
            errors[CustomFieldPost.Prefix + key] = message;
        }

        if (errors.Count > 0)
        {
            return ChangeResult<Person>.Fail(errors);
        }

        person.Salutation = Normalize.Text(input.Salutation);
        person.Title = Normalize.Text(input.Title);
        person.FirstName = input.FirstName?.Trim() ?? "";
        person.LastName = input.LastName.Trim();
        person.Email = Normalize.Text(input.Email)?.ToLowerInvariant();
        person.Phone = Normalize.Text(input.Phone);
        person.Mobile = Normalize.Text(input.Mobile);
        person.BirthDate = input.BirthDate;
        person.Remarks = Normalize.Text(input.Remarks);
        person.CustomValues = custom.Json;
        foreach (var link in person.Links)
        {
            link.FirstName = person.FirstName;
            link.LastName = person.LastName;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (id is null)
        {
            db.Person.Add(person);
        }

        await db.SaveChangesAsync(ct);
        db.Publish(id is null ? CrmModule.Events.PersonCreated : CrmModule.Events.PersonUpdated, 1, Payload(person));
        await db.SaveChangesAsync(ct);
        foreach (var customerId in person.Links.Select(l => l.CustomerId).Distinct().ToList())
        {
            await CustomerService.PublishCustomerAsync(db, customerId, ct);
        }

        await tx.CommitAsync(ct);
        return ChangeResult<Person>.Ok(person);
    }

    /// <summary>Links the person to a company, or changes the link it already has there.</summary>
    public async Task<ChangeResult<Contact>> LinkAsync(long personId, LinkInput input, CancellationToken ct = default)
    {
        var person = await db.Person.FirstOrDefaultAsync(p => p.Id == personId, ct);
        if (person is null)
        {
            return ChangeResult<Contact>.Fail(string.Empty, "Die Person gibt es nicht (mehr).");
        }

        if (!await db.Customer.AnyAsync(c => c.Id == input.CustomerId, ct))
        {
            return ChangeResult<Contact>.Fail(nameof(LinkInput.CustomerId), "Bitte wähle eine Firma aus der Liste.");
        }

        if (!string.IsNullOrWhiteSpace(input.Email) && !EmailPattern().IsMatch(input.Email.Trim()))
        {
            return ChangeResult<Contact>.Fail(nameof(LinkInput.Email), "Das ist keine gültige E-Mail-Adresse.");
        }

        var link = await db.Contact.FirstOrDefaultAsync(c => c.PersonId == personId && c.CustomerId == input.CustomerId, ct);
        if (link is null)
        {
            link = new Contact { CustomerId = input.CustomerId, PersonId = personId };
            db.Contact.Add(link);
        }

        Apply(link, person, input.Position, input.Department, input.Email ?? (link.Id == 0 ? person.Email : link.Email), input.Phone ?? (link.Id == 0 ? person.Phone : link.Phone), input.IsPrimary);
        await OnePrimaryAsync(link, ct);
        await db.SaveChangesAsync(ct);
        await PublishAsync(personId, ct);
        await CustomerService.PublishCustomerAsync(db, input.CustomerId, ct);
        return ChangeResult<Contact>.Ok(link);
    }

    public async Task<bool> UnlinkAsync(long personId, long customerId, CancellationToken ct = default)
    {
        var link = await db.Contact.FirstOrDefaultAsync(c => c.PersonId == personId && c.CustomerId == customerId, ct);
        if (link is null)
        {
            return false;
        }

        db.Contact.Remove(link);
        await db.SaveChangesAsync(ct);
        await PublishAsync(personId, ct);
        await CustomerService.PublishCustomerAsync(db, customerId, ct);
        return true;
    }

    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default)
    {
        var person = await db.Person.Include(p => p.Links).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (person is null)
        {
            return false;
        }

        db.Contact.RemoveRange(person.Links);
        db.Person.Remove(person);
        db.Publish(CrmModule.Events.PersonDeleted, 1, Payload(person));
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>The fields of a link; the names always come from the person.</summary>
    internal static void Apply(Contact link, Person person, string? position, string? department, string? email, string? phone, bool isPrimary)
    {
        link.FirstName = person.FirstName;
        link.LastName = person.LastName;
        link.Position = Normalize.Text(position);
        link.Department = Normalize.Text(department);
        link.Email = Normalize.Text(email)?.ToLowerInvariant();
        link.Phone = Normalize.Text(phone);
        link.IsPrimary = isPrimary;
    }

    /// <summary>One main contact per company: choosing a new one takes it from the others.</summary>
    internal async Task OnePrimaryAsync(Contact link, CancellationToken ct)
    {
        if (!link.IsPrimary)
        {
            return;
        }

        foreach (var other in await db.Contact.Where(c => c.CustomerId == link.CustomerId && c.IsPrimary && c.Id != link.Id).ToListAsync(ct))
        {
            other.IsPrimary = false;
        }
    }

    internal async Task PublishAsync(long personId, CancellationToken ct)
    {
        if (await db.Person.Include(p => p.Links).FirstOrDefaultAsync(p => p.Id == personId, ct) is { } person)
        {
            db.Publish(CrmModule.Events.PersonUpdated, 1, Payload(person));
            await db.SaveChangesAsync(ct);
        }
    }

    public static PersonEventPayload Payload(Person p)
        => new(p.Id, p.FirstName, p.LastName, p.Email, p.Phone, [.. p.Links.Select(l => new PersonCompanyPayload(l.CustomerId, l.Position, l.IsPrimary))],
            CustomFieldPost.Element(p.CustomValues));
}

/// <summary>Persons in the global search (and for reference fields that point to persons).</summary>
public sealed class PersonSearch(CrmDbContext db) : ISearchProvider
{
    public string Title => "Personen";

    public string? Permission => CrmModule.Permissions.Read;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var like = SqlLike.Contains(text);
        var rows = await db.Person.AsNoTracking().Include(p => p.Links).ThenInclude(l => l.Customer)
            .Where(p => EF.Functions.ILike(p.LastName, like, "\\") || EF.Functions.ILike(p.FirstName, like, "\\") || (p.Email != null && EF.Functions.ILike(p.Email, like, "\\"))
                || (p.CustomText != null && EF.Functions.ILike(p.CustomText, like, "\\")))
            .OrderBy(p => p.LastName).ThenBy(p => p.FirstName).Take(max).ToListAsync(ct);
        return [.. rows.Select(p => new SearchHit(p.FullName, string.Join(", ", p.Links.Where(l => l.Customer is not null).Select(l => l.Customer!.Name)) is { Length: > 0 } companies
            ? companies : p.Email, "/crm/Persons/Details?id=" + p.Id, "user"))];
    }
}
