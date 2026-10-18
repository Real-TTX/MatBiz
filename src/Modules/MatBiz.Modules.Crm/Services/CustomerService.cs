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
}

public sealed record NoteInput(NoteKind Kind, string Text, DateTime? OccurredUtc = null);

/// <summary>The payload of the customer events (version 1). Adding a field is compatible; renaming or removing one needs version 2.</summary>
public sealed record CustomerEventPayload(long Id, string Number, string Name, string Kind, string Status, string? Email, string? City, string? Country,
    string? Street = null, string? PostalCode = null, string? VatId = null, JsonElement? CustomFields = null);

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
public sealed partial class CustomerService(CrmDbContext db, ISettings settings, ICustomFields customFields)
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
        => db.Customer.Include(c => c.Contacts.OrderByDescending(x => x.IsPrimary).ThenBy(x => x.LastName)).FirstOrDefaultAsync(c => c.Id == id, ct);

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
        if (errors.Count > 0)
        {
            return ChangeResult<Customer>.Fail(errors);
        }

        var custom = await customFields.ValidateAsync(CrmModule.Records.Customer, CustomInput(input), null, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<Customer>.Fail(CustomErrors(custom));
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
        var customer = await db.Customer.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (customer is null)
        {
            return ChangeResult<Customer>.Fail(string.Empty, "Den Kunden gibt es nicht (mehr).");
        }

        var errors = Validate(input);
        if (errors.Count > 0)
        {
            return ChangeResult<Customer>.Fail(errors);
        }

        var custom = await customFields.ValidateAsync(CrmModule.Records.Customer, CustomInput(input), customer.CustomValues, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<Customer>.Fail(CustomErrors(custom));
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
        var customer = await db.Customer.Include(c => c.Contacts).Include(c => c.Notes).FirstOrDefaultAsync(c => c.Id == id, ct);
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
        if (errors.Count > 0)
        {
            return ChangeResult<Contact>.Fail(errors);
        }

        var contact = contactId is { } id
            ? await db.Contact.FirstOrDefaultAsync(c => c.Id == id && c.CustomerId == customerId, ct)
            : new Contact { CustomerId = customerId };
        if (contact is null)
        {
            return ChangeResult<Contact>.Fail(string.Empty, "Den Ansprechpartner gibt es nicht (mehr).");
        }

        contact.FirstName = input.FirstName.Trim();
        contact.LastName = input.LastName.Trim();
        contact.Position = Normalize.Text(input.Position);
        contact.Email = Normalize.Text(input.Email)?.ToLowerInvariant();
        contact.Phone = Normalize.Text(input.Phone);
        contact.IsPrimary = input.IsPrimary;
        if (contactId is null)
        {
            db.Contact.Add(contact);
        }

        // One primary contact per customer: choosing a new one takes it from the others.
        if (input.IsPrimary)
        {
            foreach (var other in await db.Contact.Where(c => c.CustomerId == customerId && c.IsPrimary && c.Id != contact.Id).ToListAsync(ct))
            {
                other.IsPrimary = false;
            }
        }

        await db.SaveChangesAsync(ct);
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
        => new(c.Id, c.Number, c.Name, c.Kind.ToString(), c.Status.ToString(), c.Email, c.City, c.Country, c.Street, c.PostalCode, c.VatId, CustomFieldPost.Element(c.CustomValues));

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
