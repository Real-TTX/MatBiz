using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;

namespace MatBiz.Contacts.Models;

/// <summary>A further address of a contact (billing, shipping, other); at most one default per contact and kind. Its changes show in the contact's history.</summary>
internal sealed class ContactAddress : CompanyEntity, IAuditChild
{
    public long ContactId { get; set; }

    public Contact Contact { get; set; } = null!;

    public AddressKind Kind { get; set; }

    public string? Name { get; set; }

    public string? Addition { get; set; }

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string City { get; set; } = string.Empty;

    public string Country { get; set; } = string.Empty;

    public bool IsDefault { get; set; }

    public RecordRef AuditRoot => new(ContactsRecords.Contact, Contact.AppId);
}

/// <summary>
/// A person as the contact person of a company: (<see cref="PersonId"/>, <see cref="OrganizationId"/>) once, the person of kind
/// <see cref="ContactKind.Person"/>, the company of kind <see cref="ContactKind.Company"/>. Its changes show in the history of the company.
/// </summary>
internal sealed class ContactLink : CompanyEntity, IAuditChild
{
    public long PersonId { get; set; }

    public Contact Person { get; set; } = null!;

    /// <summary>The company (a contact; the package names it <c>CompanyId</c>, which is the column of the tenant here).</summary>
    public long OrganizationId { get; set; }

    public Contact Organization { get; set; } = null!;

    public string? Position { get; set; }

    public string? Department { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public bool IsPrimary { get; set; }

    public RecordRef AuditRoot => new(ContactsRecords.Contact, Organization.AppId);
}

/// <summary>An entry of the history of a contact: never changed, only deleted (softly).</summary>
internal sealed class ContactNote : CompanyEntity, IAuditChild
{
    public const int TextLength = 4000;

    public long ContactId { get; set; }

    public Contact Contact { get; set; } = null!;

    public NoteKind Kind { get; set; } = NoteKind.Note;

    public DateTime OccurredAt { get; set; }

    public string Text { get; set; } = string.Empty;

    public RecordRef AuditRoot => new(ContactsRecords.Contact, Contact.AppId);
}

/// <summary>The kinds of record of the module.</summary>
internal static class ContactsRecords
{
    /// <summary>A contact.</summary>
    public const string Contact = "contacts.contact";
}
