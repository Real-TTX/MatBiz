using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MatBiz.Modules.Crm.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Crm.Services;

/// <summary>What a person or the API sends to create or change a customer.</summary>
public sealed record CustomerInput
{
    public CustomerKind Kind { get; init; } = CustomerKind.Company;

    public CustomerStatus Status { get; init; } = CustomerStatus.Active;

    public string Name { get; init; } = "";

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public string? Website { get; init; }

    public string? Street { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    public string? Country { get; init; }

    public string? VatId { get; init; }

    public decimal? CreditLimit { get; init; }

    public long? OwnerUserId { get; init; }

    /// <summary>The parent company (a group): never the customer itself or one of its subsidiaries.</summary>
    public long? ParentId { get; init; }

    /// <summary>A key of the value list <c>crm.industry</c>.</summary>
    public string? Industry { get; init; }

    /// <summary>A key of the value list <c>crm.group</c>.</summary>
    public string? Group { get; init; }

    public IReadOnlyList<string>? Tags { get; init; }

    public string? Remarks { get; init; }

    /// <summary>The custom fields (<c>{"industry": "it"}</c>); left out, they stay as they are.</summary>
    public JsonElement? CustomFields { get; init; }

    /// <summary>The custom fields of a posted form (<see cref="CustomFieldPost.Read(Microsoft.AspNetCore.Http.IFormCollection)"/>); wins over <see cref="CustomFields"/>.</summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }
}

public sealed record ContactInput
{
    public string FirstName { get; init; } = "";

    public string LastName { get; init; } = "";

    public string? Position { get; init; }

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public bool IsPrimary { get; init; }

    public string? Department { get; init; }

    /// <summary>An existing person to link (its names win); without it a new person is created from the names.</summary>
    public long? PersonId { get; init; }
}

public sealed record AddressInput(AddressKind Kind, string? Name, string? Street, string? PostalCode, string? City, string? Country, bool IsDefault);

public sealed record NoteInput(NoteKind Kind, string Text, DateTime? OccurredUtc = null);

/// <summary>The payload of the customer events (version 1). Adding a field is compatible; renaming or removing one needs version 2.</summary>
public sealed record CustomerEventPayload(long Id, string Number, string Name, string Kind, string Status, string? Email, string? City, string? Country,
    string? Street = null, string? PostalCode = null, string? VatId = null, JsonElement? CustomFields = null, string? Industry = null, string? Group = null,
    long? ParentId = null, IReadOnlyList<AddressPayload>? Addresses = null, IReadOnlyList<ContactPayload>? Contacts = null);

/// <summary>A contact person in the customer events (the person, its role there, the main contact).</summary>
public sealed record ContactPayload(long Id, long? PersonId, string Name, string? Position, string? Email, string? Phone, bool IsPrimary);

/// <summary>A further address in the customer events (billing, shipping, other; the default of its kind).</summary>
public sealed record AddressPayload(string Kind, string? Name, string? Street, string? PostalCode, string City, string? Country, bool IsDefault);

public sealed record NoteEventPayload(long CustomerId, long NoteId, string Kind, string Text);

/// <summary>The result of a change: the record, or the errors by field (the names of <see cref="CustomerInput"/>).</summary>
public sealed record ChangeResult<T>(T? Value, IReadOnlyDictionary<string, string> Errors) where T : class
{
    public bool Succeeded => Value is not null && Errors.Count == 0;

    public static ChangeResult<T> Ok(T value) => new(value, new Dictionary<string, string>());

    public static ChangeResult<T> Fail(IReadOnlyDictionary<string, string> errors) => new(null, errors);

    public static ChangeResult<T> Fail(string field, string message) => new(null, new Dictionary<string, string> { [field] = message });
}

/// <summary>
/// The business rules of customers, used by the pages and the REST API alike: checks, numbering, the events. Everything happens in the active
/// tenant (the context of the module sees no other).
/// </summary>
public sealed partial class CustomerService(CrmDbContext db, ISettings settings, ICustomFields customFields, PersonService persons, ILookups lookups)
{
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailPattern();

    [GeneratedRegex("^[A-Z]{2}$")]
    private static partial Regex CountryPattern();

    public bool UsesCreditLimit => settings.GetBool(CrmModule.ModuleId, CrmModule.Settings.UseCreditLimit);

    public string DefaultCountry => settings.Get(CrmModule.ModuleId, CrmModule.Settings.DefaultCountry) ?? "DE";

    public decimal? DefaultCreditLimit
        => decimal.TryParse(settings.Get(CrmModule.ModuleId, CrmModule.Settings.DefaultCreditLimit), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;

    public IQueryable<Customer> Query() => db.Customer.AsNoTracking();

    public Task<Customer?> FindAsync(long id, CancellationToken ct = default)
        => db.Customer.Include(c => c.Contacts.OrderByDescending(x => x.IsPrimary).ThenBy(x => x.LastName)).Include(c => c.Parent)
            .Include(c => c.Addresses.OrderBy(a => a.Kind).ThenByDescending(a => a.IsDefault)).FirstOrDefaultAsync(c => c.Id == id, ct);

    /// <summary>The subsidiaries of a company.</summary>
    public Task<List<Customer>> ChildrenAsync(long id, CancellationToken ct = default)
        => db.Customer.AsNoTracking().Where(c => c.ParentId == id).OrderBy(c => c.Name).ToListAsync(ct);

    public Dictionary<string, string> Validate(CustomerInput input)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            errors[nameof(CustomerInput.Name)] = "Bitte gib einen Namen ein.";
        }
        else if (input.Name.Trim().Length > 200)
        {
            errors[nameof(CustomerInput.Name)] = "Der Name ist zu lang (höchstens 200 Zeichen).";
        }

        if (string.IsNullOrWhiteSpace(input.Email))
        {
            if (settings.GetBool(CrmModule.ModuleId, CrmModule.Settings.RequireEmail))
            {
                errors[nameof(CustomerInput.Email)] = "Bitte gib eine E-Mail-Adresse ein.";
            }
        }
        else if (!EmailPattern().IsMatch(input.Email.Trim()))
        {
            errors[nameof(CustomerInput.Email)] = "Das ist keine gültige E-Mail-Adresse.";
        }

        if (!string.IsNullOrWhiteSpace(input.Website)
            && !(Uri.TryCreate(Normalize.Website(input.Website), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"))
        {
            errors[nameof(CustomerInput.Website)] = "Das ist keine gültige Webadresse.";
        }

        if (!string.IsNullOrWhiteSpace(input.Country) && !CountryPattern().IsMatch(input.Country.Trim().ToUpperInvariant()))
        {
            errors[nameof(CustomerInput.Country)] = "Bitte den Ländercode mit zwei Buchstaben (DE, AT, CH …).";
        }

        if (input.CreditLimit is < 0)
        {
            errors[nameof(CustomerInput.CreditLimit)] = "Das Kreditlimit kann nicht negativ sein.";
        }

        return errors;
    }

    public async Task<ChangeResult<Customer>> CreateAsync(CustomerInput input, CancellationToken ct = default)
    {
        var errors = Validate(input);
        foreach (var (field, message) in await LookupErrorsAsync(input, ct))
        {
            errors[field] = message;
        }

        if (errors.Count > 0)
        {
            return ChangeResult<Customer>.Fail(errors);
        }

        var custom = await customFields.ValidateAsync(CrmModule.Records.Customer, CustomInput(input), null, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<Customer>.Fail(CustomErrors(custom));
        }

        if (await ParentErrorAsync(null, input.ParentId, ct) is { } parentError)
        {
            return ChangeResult<Customer>.Fail(nameof(CustomerInput.ParentId), parentError);
        }

        var customer = new Customer { Number = await NextNumberAsync(ct), CustomValues = custom.Json };
        Apply(customer, input);
        if (string.IsNullOrWhiteSpace(customer.Country))
        {
            customer.Country = DefaultCountry;
        }

        // The id is known only after the insert: both saves (the customer, then its event) are one transaction, so the outbox never misses a customer.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Customer.Add(customer);
        await db.SaveChangesAsync(ct);
        db.Publish(CrmModule.Events.CustomerCreated, 1, Payload(customer));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<Customer>.Ok(customer);
    }

    public async Task<ChangeResult<Customer>> UpdateAsync(long id, CustomerInput input, CancellationToken ct = default)
    {
        var customer = await db.Customer.Include(c => c.Addresses).Include(c => c.Contacts).FirstOrDefaultAsync(c => c.Id == id, ct);
        if (customer is null)
        {
            return ChangeResult<Customer>.Fail(string.Empty, "Den Kunden gibt es nicht (mehr).");
        }

        var errors = Validate(input);
        foreach (var (field, message) in await LookupErrorsAsync(input, ct))
        {
            errors[field] = message;
        }

        if (errors.Count > 0)
        {
            return ChangeResult<Customer>.Fail(errors);
        }

        var custom = await customFields.ValidateAsync(CrmModule.Records.Customer, CustomInput(input), customer.CustomValues, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<Customer>.Fail(CustomErrors(custom));
        }

        if (await ParentErrorAsync(id, input.ParentId, ct) is { } parentError)
        {
            return ChangeResult<Customer>.Fail(nameof(CustomerInput.ParentId), parentError);
        }

        customer.CustomValues = custom.Json;
        Apply(customer, input);
        db.Publish(CrmModule.Events.CustomerUpdated, 1, Payload(customer));
        await db.SaveChangesAsync(ct);
        return ChangeResult<Customer>.Ok(customer);
    }

    /// <summary>Deletes softly (the row stays with UpdateState 0); its contacts and notes go with it.</summary>
    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default)
    {
        var customer = await db.Customer.Include(c => c.Contacts).Include(c => c.Notes).Include(c => c.Addresses).FirstOrDefaultAsync(c => c.Id == id, ct);
        if (customer is null)
        {
            return false;
        }

        db.Contact.RemoveRange(customer.Contacts);
        db.CustomerNote.RemoveRange(customer.Notes);
        db.Customer.Remove(customer);
        db.Publish(CrmModule.Events.CustomerDeleted, 1, Payload(customer));
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ------------------------------------------------------------------------------------------------ contacts

    public Task<Contact?> FindContactAsync(long id, CancellationToken ct = default)
        => db.Contact.Include(c => c.Customer).FirstOrDefaultAsync(c => c.Id == id, ct);

    public static Dictionary<string, string> Validate(ContactInput input)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(input.LastName) && string.IsNullOrWhiteSpace(input.FirstName))
        {
            errors[nameof(ContactInput.LastName)] = "Bitte gib einen Namen ein.";
        }

        if (!string.IsNullOrWhiteSpace(input.Email) && !EmailPattern().IsMatch(input.Email.Trim()))
        {
            errors[nameof(ContactInput.Email)] = "Das ist keine gültige E-Mail-Adresse.";
        }

        return errors;
    }

    public async Task<ChangeResult<Contact>> SaveContactAsync(long customerId, long? contactId, ContactInput input, CancellationToken ct = default)
    {
        if (!await db.Customer.AnyAsync(c => c.Id == customerId, ct))
        {
            return ChangeResult<Contact>.Fail(string.Empty, "Den Kunden gibt es nicht (mehr).");
        }

        var errors = Validate(input);
        if (input.PersonId is not null)
        {
            // Linking a person that exists: its names count, not the ones sent.
            errors.Remove(nameof(ContactInput.LastName));
        }

        if (errors.Count > 0)
        {
            return ChangeResult<Contact>.Fail(errors);
        }

        var contact = contactId is { } id
            ? await db.Contact.Include(c => c.Person).FirstOrDefaultAsync(c => c.Id == id && c.CustomerId == customerId, ct)
            : new Contact { CustomerId = customerId };
        if (contact is null)
        {
            return ChangeResult<Contact>.Fail(string.Empty, "Den Ansprechpartner gibt es nicht (mehr).");
        }

        // The person behind the contact: the one chosen, the one it has, or a new one from the names. A change of the names reaches every company of the person.
        var person = input.PersonId is { } personId ? await db.Person.FirstOrDefaultAsync(p => p.Id == personId, ct) : contact.Person;
        if (input.PersonId is not null && person is null)
        {
            return ChangeResult<Contact>.Fail(nameof(ContactInput.PersonId), "Diese Person gibt es nicht (mehr).");
        }

        if (person is not null && await db.Contact.AnyAsync(c => c.PersonId == person.Id && c.CustomerId == customerId && c.Id != contact.Id, ct))
        {
            return ChangeResult<Contact>.Fail(nameof(ContactInput.PersonId), "Diese Person ist dem Kunden schon zugeordnet.");
        }

        if (person is null)
        {
            person = new Person
            {
                FirstName = input.FirstName.Trim(), LastName = input.LastName.Trim(), Email = Normalize.Text(input.Email)?.ToLowerInvariant(), Phone = Normalize.Text(input.Phone),
            };
            db.Person.Add(person);
        }
        else if (input.PersonId is null)
        {
            person.FirstName = input.FirstName.Trim();
            person.LastName = input.LastName.Trim();
            foreach (var other in await db.Contact.Where(c => c.PersonId == person.Id && c.Id != contact.Id).ToListAsync(ct))
            {
                other.FirstName = person.FirstName;
                other.LastName = person.LastName;
            }
        }

        contact.Person = person;
        PersonService.Apply(contact, person, input.Position, input.Department, input.Email ?? (contactId is null ? person.Email : null), input.Phone ?? (contactId is null ? person.Phone : null),
            input.IsPrimary);
        if (contactId is null)
        {
            db.Contact.Add(contact);
        }

        await persons.OnePrimaryAsync(contact, ct);

        await db.SaveChangesAsync(ct);
        await PublishCustomerAsync(db, customerId, ct);
        return ChangeResult<Contact>.Ok(contact);
    }

    public async Task<bool> DeleteContactAsync(long id, CancellationToken ct = default)
    {
        var contact = await db.Contact.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (contact is null)
        {
            return false;
        }

        db.Contact.Remove(contact);
        await db.SaveChangesAsync(ct);
        await PublishCustomerAsync(db, contact.CustomerId, ct);
        return true;
    }

    // ------------------------------------------------------------------------------------------------ history

    public Task<List<CustomerNote>> NotesAsync(long customerId, CancellationToken ct = default)
        => db.CustomerNote.AsNoTracking().Where(n => n.CustomerId == customerId).OrderByDescending(n => n.OccurredDate).ThenByDescending(n => n.Id).ToListAsync(ct);

    public async Task<ChangeResult<CustomerNote>> AddNoteAsync(long customerId, NoteInput input, TimeProvider clock, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Text))
        {
            return ChangeResult<CustomerNote>.Fail(nameof(NoteInput.Text), "Bitte schreib etwas.");
        }

        if (input.Text.Length > 4000)
        {
            return ChangeResult<CustomerNote>.Fail(nameof(NoteInput.Text), "Der Eintrag ist zu lang (höchstens 4000 Zeichen).");
        }

        if (!await db.Customer.AnyAsync(c => c.Id == customerId, ct))
        {
            return ChangeResult<CustomerNote>.Fail(string.Empty, "Den Kunden gibt es nicht (mehr).");
        }

        var note = new CustomerNote
        {
            CustomerId = customerId,
            Kind = input.Kind,
            Text = input.Text.Trim(),
            OccurredDate = input.OccurredUtc?.ToUniversalTime() ?? clock.GetUtcNow().UtcDateTime,
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.CustomerNote.Add(note);
        await db.SaveChangesAsync(ct);
        db.Publish(CrmModule.Events.NoteAdded, 1, new NoteEventPayload(customerId, note.Id, note.Kind.ToString(), note.Text.Length > 200 ? note.Text[..200] : note.Text));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ChangeResult<CustomerNote>.Ok(note);
    }

    // ------------------------------------------------------------------------------------------------ export

    /// <summary>The customers of a query as CSV (semicolon, UTF-8 with BOM for spreadsheets). A cell that starts with = + - @ is made harmless.</summary>
    public static string ToCsv(IEnumerable<Customer> customers)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Nummer;Art;Status;Name;E-Mail;Telefon;Straße;PLZ;Ort;Land;USt-IdNr.;Tags");
        foreach (var c in customers)
        {
            string[] cells =
            [
                c.Number, Labels.Of(c.Kind), Labels.Of(c.Status), c.Name, c.Email ?? "", c.Phone ?? "", c.Street ?? "", c.PostalCode ?? "", c.City ?? "",
                c.Country ?? "", c.VatId ?? "", string.Join(", ", c.Tags),
            ];
            sb.AppendLine(string.Join(';', cells.Select(Cell)));
        }

        return sb.ToString();

        static string Cell(string value)
        {
            if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@')
            {
                value = "'" + value;
            }

            return value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
        }
    }

    public static CustomerEventPayload Payload(Customer c)
        => new(c.Id, c.Number, c.Name, c.Kind.ToString(), c.Status.ToString(), c.Email, c.City, c.Country, c.Street, c.PostalCode, c.VatId, CustomFieldPost.Element(c.CustomValues),
            c.Industry, c.Group, c.ParentId,
            [.. c.Addresses.Select(a => new AddressPayload(a.Kind.ToString(), a.Name, a.Street, a.PostalCode, a.City, a.Country, a.IsDefault))],
            [.. c.Contacts.OrderByDescending(x => x.IsPrimary).ThenBy(x => x.LastName).Select(x => new ContactPayload(x.Id, x.PersonId, x.FullName, x.Position, x.Email, x.Phone, x.IsPrimary))]);

    /// <summary>The custom fields of a change: from a form, from the API, or none sent (then they stay; required ones of a new record still count).</summary>
    private static IReadOnlyDictionary<string, string[]> CustomInput(CustomerInput input) => input.CustomPost ?? CustomFieldPost.Read(input.CustomFields);

    /// <summary>The errors of custom fields under <c>cf.{key}</c>, the name the form gives them.</summary>
    private static Dictionary<string, string> CustomErrors(CustomFieldResult result)
        => result.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value, StringComparer.Ordinal);

    private void Apply(Customer customer, CustomerInput input)
    {
        customer.Kind = input.Kind;
        customer.Status = input.Status;
        customer.Name = input.Name.Trim();
        customer.Email = Normalize.Text(input.Email)?.ToLowerInvariant();
        customer.Phone = Normalize.Text(input.Phone);
        customer.Website = string.IsNullOrWhiteSpace(input.Website) ? null : Normalize.Website(input.Website);
        customer.Street = Normalize.Text(input.Street);
        customer.PostalCode = Normalize.Text(input.PostalCode);
        customer.City = Normalize.Text(input.City);
        customer.Country = Normalize.Text(input.Country)?.ToUpperInvariant();

        // Dependent fields: a VAT id only for a company, a credit limit only where the tenant manages them.
        customer.VatId = input.Kind == CustomerKind.Company ? Normalize.Text(input.VatId)?.ToUpperInvariant() : null;
        if (UsesCreditLimit)
        {
            customer.CreditLimit = input.CreditLimit;
        }

        customer.OwnerUserId = input.OwnerUserId;
        customer.Tags = [.. (input.Tags ?? []).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(20)];
        customer.Remarks = Normalize.Text(input.Remarks);
        customer.ParentId = input.ParentId;
        customer.Industry = Normalize.Text(input.Industry);
        customer.Group = Normalize.Text(input.Group);
    }

    /// <summary>Industry and group must be keys of their value lists.</summary>
    private async Task<Dictionary<string, string>> LookupErrorsAsync(CustomerInput input, CancellationToken ct)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(input.Industry) && (await lookups.ValuesAsync(CrmModule.Lists.Industry, true, ct)).All(v => v.Key != input.Industry.Trim()))
        {
            errors[nameof(CustomerInput.Industry)] = "Diese Branche steht nicht in der Liste.";
        }

        if (!string.IsNullOrWhiteSpace(input.Group) && (await lookups.ValuesAsync(CrmModule.Lists.Group, true, ct)).All(v => v.Key != input.Group.Trim()))
        {
            errors[nameof(CustomerInput.Group)] = "Diese Kundengruppe steht nicht in der Liste.";
        }

        return errors;
    }

    /// <summary>Why a company cannot be the parent: unknown, the customer itself, or one of its subsidiaries (all the way down).</summary>
    private async Task<string?> ParentErrorAsync(long? id, long? parentId, CancellationToken ct)
    {
        if (parentId is not { } parent)
        {
            return null;
        }

        if (parent == id)
        {
            return "Eine Firma ist nicht ihre eigene Mutterfirma.";
        }

        if (!await db.Customer.AnyAsync(c => c.Id == parent, ct))
        {
            return "Diese Mutterfirma gibt es nicht.";
        }

        // Walking up from the parent: meeting the customer means the parent is one of its subsidiaries.
        var seen = new HashSet<long>();
        long? current = parent;
        while (current is { } c && seen.Add(c))
        {
            if (c == id)
            {
                return "Die Mutterfirma ist eine Tochter dieser Firma.";
            }

            current = await db.Customer.Where(x => x.Id == c).Select(x => x.ParentId).FirstOrDefaultAsync(ct);
        }

        return null;
    }

    public async Task<ChangeResult<CustomerAddress>> SaveAddressAsync(long customerId, long? addressId, AddressInput input, CancellationToken ct = default)
    {
        if (!await db.Customer.AnyAsync(c => c.Id == customerId, ct))
        {
            return ChangeResult<CustomerAddress>.Fail(string.Empty, "Den Kunden gibt es nicht (mehr).");
        }

        if (string.IsNullOrWhiteSpace(input.City) || input.City.Trim().Length > 100)
        {
            return ChangeResult<CustomerAddress>.Fail(nameof(AddressInput.City), "Bitte gib einen Ort ein.");
        }

        if (!string.IsNullOrWhiteSpace(input.Country) && !CountryPattern().IsMatch(input.Country.Trim().ToUpperInvariant()))
        {
            return ChangeResult<CustomerAddress>.Fail(nameof(AddressInput.Country), "Bitte den Ländercode mit zwei Buchstaben (DE, AT, CH …).");
        }

        var address = addressId is { } existing
            ? await db.CustomerAddress.FirstOrDefaultAsync(a => a.Id == existing && a.CustomerId == customerId, ct)
            : new CustomerAddress { CustomerId = customerId };
        if (address is null)
        {
            return ChangeResult<CustomerAddress>.Fail(string.Empty, "Die Adresse gibt es nicht (mehr).");
        }

        var others = await db.CustomerAddress.Where(a => a.CustomerId == customerId && a.Kind == input.Kind && a.Id != address.Id).ToListAsync(ct);
        address.Kind = input.Kind;
        address.Name = Normalize.Text(input.Name);
        address.Street = Normalize.Text(input.Street);
        address.PostalCode = Normalize.Text(input.PostalCode);
        address.City = input.City.Trim();
        address.Country = string.IsNullOrWhiteSpace(input.Country) ? DefaultCountry : input.Country.Trim().ToUpperInvariant();

        // One default per kind; the first address of a kind is its default.
        address.IsDefault = input.IsDefault || others.Count == 0;
        if (address.IsDefault)
        {
            others.ForEach(o => o.IsDefault = false);
        }

        if (addressId is null)
        {
            db.CustomerAddress.Add(address);
        }

        await db.SaveChangesAsync(ct);
        await PublishUpdatedAsync(customerId, ct);
        return ChangeResult<CustomerAddress>.Ok(address);
    }

    public async Task<bool> RemoveAddressAsync(long customerId, long addressId, CancellationToken ct = default)
    {
        var address = await db.CustomerAddress.FirstOrDefaultAsync(a => a.Id == addressId && a.CustomerId == customerId, ct);
        if (address is null)
        {
            return false;
        }

        db.CustomerAddress.Remove(address);
        if (address.IsDefault
            && await db.CustomerAddress.Where(a => a.CustomerId == customerId && a.Kind == address.Kind && a.Id != addressId).OrderBy(a => a.Id).FirstOrDefaultAsync(ct) is { } next)
        {
            next.IsDefault = true;
        }

        await db.SaveChangesAsync(ct);
        await PublishUpdatedAsync(customerId, ct);
        return true;
    }

    /// <summary>The addresses travel with the customer: other modules (sales, invoices) learn a change from its event.</summary>
    private Task PublishUpdatedAsync(long customerId, CancellationToken ct) => PublishCustomerAsync(db, customerId, ct);

    /// <summary>A change of an address or a contact is a change of the customer: its event carries all of them (sales and invoices keep them).</summary>
    internal static async Task PublishCustomerAsync(CrmDbContext db, long customerId, CancellationToken ct)
    {
        if (await db.Customer.AsNoTracking().Include(c => c.Addresses).Include(c => c.Contacts).FirstOrDefaultAsync(c => c.Id == customerId, ct) is { } customer)
        {
            db.Publish(CrmModule.Events.CustomerUpdated, 1, Payload(customer));
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>The next customer number of the tenant: prefix and running number, taken with one atomic statement.</summary>
    private async Task<string> NextNumberAsync(CancellationToken ct)
    {
        var tenant = db.CurrentTenantId;
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO crm."NumberSequence" ("TenantId", "Name", "NextValue", "CreateDate", "UpdateDate")
            VALUES ({0}, 'customer', 1, now(), now())
            ON CONFLICT ("TenantId", "Name") DO NOTHING
            """, [tenant], ct);
        var values = await db.Database.SqlQueryRaw<long>(
            """
            UPDATE crm."NumberSequence" SET "NextValue" = "NextValue" + 1, "UpdateDate" = now()
            WHERE "TenantId" = {0} AND "Name" = 'customer'
            RETURNING "NextValue" - 1 AS "Value"
            """, tenant).ToListAsync(ct);
        var number = values.Single();
        var prefix = settings.Get(CrmModule.ModuleId, CrmModule.Settings.NumberPrefix) ?? "K-";
        var digits = Math.Clamp(settings.GetInt(CrmModule.ModuleId, CrmModule.Settings.NumberDigits, 5), 3, 10);
        return prefix + number.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
    }
}

/// <summary>Trims what people type; empty becomes null.</summary>
public static class Normalize
{
    public static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>"example.com" becomes "https://example.com".</summary>
    public static string Website(string value)
    {
        var trimmed = value.Trim();
        return trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? trimmed : "https://" + trimmed;
    }
}

/// <summary>The German words for the enums of the module.</summary>
public static class Labels
{
    public static string Of(CustomerKind kind) => kind == CustomerKind.Company ? "Firma" : "Person";

    public static string Of(AddressKind kind) => kind switch
    {
        AddressKind.Billing => "Rechnungsadresse",
        AddressKind.Shipping => "Lieferadresse",
        _ => "Sonstige Adresse",
    };

    public static string Of(CustomerStatus status) => status switch
    {
        CustomerStatus.Lead => "Interessent",
        CustomerStatus.Active => "Aktiv",
        _ => "Inaktiv",
    };

    public static string Tone(CustomerStatus status) => status switch
    {
        CustomerStatus.Lead => "info",
        CustomerStatus.Active => "ok",
        _ => "plain",
    };

    public static string Of(NoteKind kind) => kind switch
    {
        NoteKind.Call => "Anruf",
        NoteKind.Meeting => "Termin",
        NoteKind.Mail => "E-Mail",
        _ => "Notiz",
    };

    public static string Icon(NoteKind kind) => kind switch
    {
        NoteKind.Call => "phone",
        NoteKind.Meeting => "calendar",
        NoteKind.Mail => "mail",
        _ => "edit",
    };
}
