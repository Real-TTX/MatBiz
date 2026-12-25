using System.Text.Json;
using System.Text.Json.Serialization;

namespace MatBiz.Contracts.Contacts;

/// <summary>A contact (a company or a person) as pages and the API see it.</summary>
public sealed record ContactDto
{
    /// <summary>The id of the contact (its <c>AppId</c>).</summary>
    public Guid Id { get; init; }

    /// <summary>The number (<c>K-10057</c>): from the range <c>contacts.contact</c>, or chosen when it was created.</summary>
    public string Number { get; init; } = string.Empty;

    public ContactKind Kind { get; init; }

    public ContactStatus Status { get; init; }

    public bool IsCustomer { get; init; }

    public bool IsSupplier { get; init; }

    /// <summary>The name: of a company as typed, of a person made from title, first and last name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>A second line of the name (department, "c/o").</summary>
    public string? Addition { get; init; }

    /// <summary>A key of the value list <c>contacts.salutation</c>.</summary>
    public string? Salutation { get; init; }

    public string? Title { get; init; }

    public string? FirstName { get; init; }

    public string? LastName { get; init; }

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public string? Mobile { get; init; }

    public string? Website { get; init; }

    public string? Street { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    /// <summary>The ISO code of the country (<c>DE</c>).</summary>
    public string? Country { get; init; }

    /// <summary>The language of documents for the contact (<c>de</c>, <c>en</c>); null for the company's.</summary>
    public string? Language { get; init; }

    /// <summary>A business customer (the default of a company) or a consumer.</summary>
    public bool IsBusiness { get; init; }

    /// <summary>The VAT id, upper case without spaces.</summary>
    public string? VatId { get; init; }

    public string? TaxNumber { get; init; }

    /// <summary>The buyer reference of e-invoices (Leitweg-ID).</summary>
    public string? BuyerReference { get; init; }

    /// <summary>The address invoices and e-invoices go to by e-mail.</summary>
    public string? InvoiceEmail { get; init; }

    public string? Iban { get; init; }

    public string? Bic { get; init; }

    /// <summary>The days to pay, a default for new documents.</summary>
    public int? PaymentTermDays { get; init; }

    /// <summary>The key of a tax case (<c>taxable</c>, <c>reverse-charge</c> …), a default for new documents.</summary>
    public string? TaxCase { get; init; }

    /// <summary>A key of the value list <c>contacts.group</c>: the prices of items for that group.</summary>
    public string? PriceGroup { get; init; }

    /// <summary>A key of the value list <c>contacts.industry</c>.</summary>
    public string? Industry { get; init; }

    /// <summary>A key of the value list <c>contacts.group</c>.</summary>
    public string? Group { get; init; }

    /// <summary>A key of the value list <c>contacts.source</c>.</summary>
    public string? Source { get; init; }

    /// <summary>The parent company (a group of companies).</summary>
    public Guid? ParentId { get; init; }

    /// <summary>
    /// The contact on the other side of the first link (<c>contacts/{id}/persons</c>, <c>contacts/{id}/companies</c>): of a company its main contact
    /// person, of a person the company it mainly works for; null without a link.
    /// </summary>
    public Guid? MainContactId { get; init; }

    /// <summary>The name of <see cref="MainContactId"/>.</summary>
    public string? MainContactName { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public string? Remarks { get; init; }

    /// <summary>The custom fields (<c>{"key": value}</c>).</summary>
    public JsonElement? CustomFields { get; init; }

    /// <summary>The revision: give it back when saving, a newer one in the meantime is a conflict.</summary>
    public long Revision { get; init; }

    /// <summary>When the contact was created (UTC).</summary>
    public DateTime Created { get; init; }

    /// <summary>When the contact last changed (UTC).</summary>
    public DateTime Updated { get; init; }

    /// <summary>
    /// What the save noticed without refusing it: <c>duplicate_suspected</c> when another contact has the same VAT id, or the same name and
    /// postal code. Only on the answer of a create or change.
    /// </summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>One row of the list of contacts.</summary>
/// <param name="Id">The contact.</param>
/// <param name="Number">Its number.</param>
/// <param name="Kind">Company or person.</param>
/// <param name="Status">Its state.</param>
/// <param name="IsCustomer">A customer.</param>
/// <param name="IsSupplier">A supplier.</param>
/// <param name="Name">Its name.</param>
/// <param name="City">The city of the main address.</param>
/// <param name="Country">The country of the main address.</param>
/// <param name="Email">The e-mail address.</param>
/// <param name="Phone">The phone number.</param>
/// <param name="Group">The key of its group.</param>
/// <param name="Revision">Its revision.</param>
public sealed record ContactListItem(
    Guid Id,
    string Number,
    ContactKind Kind,
    ContactStatus Status,
    bool IsCustomer,
    bool IsSupplier,
    string Name,
    string? City,
    string? Country,
    string? Email,
    string? Phone,
    string? Group,
    long Revision)
{
    /// <summary>When the contact last changed (UTC).</summary>
    public DateTime Updated { get; init; }
}

/// <summary>What a page or a client sends to create or change a contact.</summary>
public sealed record ContactInput
{
    /// <summary>The id a client chose for a new contact (<c>POST</c>); null lets the server choose.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision the client saw (<c>PUT</c>, <c>DELETE</c>).</summary>
    public long? Revision { get; init; }

    /// <summary>A number of one's own; empty takes the next of the range <c>contacts.contact</c>. Never changed afterwards.</summary>
    public string? Number { get; init; }

    public ContactKind Kind { get; init; } = ContactKind.Company;

    public ContactStatus Status { get; init; } = ContactStatus.Active;

    public bool IsCustomer { get; init; }

    public bool IsSupplier { get; init; }

    /// <summary>The name of a company (required); of a person it is made from <see cref="Title"/>, <see cref="FirstName"/> and <see cref="LastName"/>.</summary>
    public string? Name { get; init; }

    public string? Addition { get; init; }

    public string? Salutation { get; init; }

    public string? Title { get; init; }

    public string? FirstName { get; init; }

    public string? LastName { get; init; }

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public string? Mobile { get; init; }

    public string? Website { get; init; }

    public string? Street { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    public string? Country { get; init; }

    public string? Language { get; init; }

    /// <summary>A business customer; null takes the default (a company yes, a person no).</summary>
    public bool? IsBusiness { get; init; }

    public string? VatId { get; init; }

    public string? TaxNumber { get; init; }

    public string? BuyerReference { get; init; }

    public string? InvoiceEmail { get; init; }

    public string? Iban { get; init; }

    public string? Bic { get; init; }

    public int? PaymentTermDays { get; init; }

    public string? TaxCase { get; init; }

    /// <summary>A key of the value list <c>contacts.group</c>; any other text is refused (<c>not_in_list</c>).</summary>
    public string? PriceGroup { get; init; }

    public string? Industry { get; init; }

    public string? Group { get; init; }

    public string? Source { get; init; }

    public Guid? ParentId { get; init; }

    public IReadOnlyList<string>? Tags { get; init; }

    public string? Remarks { get; init; }

    /// <summary>The custom fields (<c>{"key": value}</c>); left out, they stay as they are.</summary>
    public JsonElement? CustomFields { get; init; }

    /// <summary>The custom fields of a posted form (key → texts); wins over <see cref="CustomFields"/>.</summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }
}

/// <summary>What a new contact starts with (<c>GET contacts/defaults</c>).</summary>
/// <param name="Country">The ISO code of its country: the setting <c>contacts.defaultCountry</c>, else the country of the company.</param>
public sealed record ContactDefaultsDto(string Country);

/// <summary>What the list of contacts is asked for (the API's <c>q</c>, <c>role</c>, <c>kind</c>, <c>status</c>, <c>group</c>, <c>page</c>).</summary>
/// <param name="Search">A part of name, number, e-mail, city or VAT id.</param>
/// <param name="Role"><c>customer</c>, <c>supplier</c> or <c>lead</c> (neither).</param>
/// <param name="Kind"><c>company</c> or <c>person</c>.</param>
/// <param name="Status"><c>lead</c>, <c>active</c>, <c>inactive</c>, <c>locked</c>.</param>
/// <param name="Group">A key of the value list <c>contacts.group</c>.</param>
/// <param name="Page">The page, from 1.</param>
/// <param name="PageSize">The rows of a page; null for the list's default.</param>
public sealed record ContactQuery(
    string? Search = null,
    string? Role = null,
    string? Kind = null,
    string? Status = null,
    string? Group = null,
    int Page = 1,
    int? PageSize = null)
{
    /// <summary>The value of <see cref="Role"/> for a customer.</summary>
    public const string Customer = "customer";

    /// <summary>The value of <see cref="Role"/> for a supplier.</summary>
    public const string Supplier = "supplier";

    /// <summary>The value of <see cref="Role"/> for a prospect (neither customer nor supplier).</summary>
    public const string Lead = "lead";
}

/// <summary>A further address of a contact.</summary>
/// <param name="Id">The address.</param>
/// <param name="ContactId">The contact.</param>
/// <param name="Kind">Billing, shipping or other.</param>
/// <param name="Name">The name on the address (a warehouse, a person).</param>
/// <param name="Addition">A second line.</param>
/// <param name="Street">The street.</param>
/// <param name="PostalCode">The postal code.</param>
/// <param name="City">The city (always there).</param>
/// <param name="Country">The ISO code of the country.</param>
/// <param name="IsDefault">The default of its kind.</param>
/// <param name="Revision">Its revision.</param>
public sealed record AddressDto(
    Guid Id,
    Guid ContactId,
    AddressKind Kind,
    string? Name,
    string? Addition,
    string? Street,
    string? PostalCode,
    string City,
    string Country,
    bool IsDefault,
    long Revision);

/// <summary>What a page or a client sends to save a further address.</summary>
public sealed record AddressInput
{
    /// <summary>
    /// The address to change; null for a new one. With <c>POST</c> the id a client chose for the new one: sent again, it answers the address that is there.
    /// </summary>
    public Guid? Id { get; init; }

    /// <summary>The revision the client saw (<c>PUT</c>).</summary>
    public long? Revision { get; init; }

    public AddressKind Kind { get; init; } = AddressKind.Billing;

    public string? Name { get; init; }

    public string? Addition { get; init; }

    public string? Street { get; init; }

    public string? PostalCode { get; init; }

    /// <summary>The city (required).</summary>
    public string? City { get; init; }

    /// <summary>The ISO code of the country; empty takes <c>contacts.defaultCountry</c>.</summary>
    public string? Country { get; init; }

    /// <summary>Make it the default of its kind (the first of a kind always is).</summary>
    public bool IsDefault { get; init; }
}

/// <summary>A person as the contact person of a company: the link with role and the ways to reach the person there.</summary>
/// <param name="Id">The link.</param>
/// <param name="PersonId">The person (a contact of kind <see cref="ContactKind.Person"/>).</param>
/// <param name="PersonName">Its name.</param>
/// <param name="CompanyId">The company (a contact of kind <see cref="ContactKind.Company"/>).</param>
/// <param name="CompanyName">Its name.</param>
/// <param name="Position">The function there.</param>
/// <param name="Department">The department there.</param>
/// <param name="Email">The e-mail address there.</param>
/// <param name="Phone">The phone number there.</param>
/// <param name="IsPrimary">The main contact person of the company.</param>
/// <param name="Revision">Its revision.</param>
public sealed record ContactLinkDto(
    Guid Id,
    Guid PersonId,
    string PersonName,
    Guid CompanyId,
    string CompanyName,
    string? Position,
    string? Department,
    string? Email,
    string? Phone,
    bool IsPrimary,
    long Revision);

/// <summary>What links a person to a company (or changes the link it has there).</summary>
public sealed record LinkInput
{
    /// <summary>The person.</summary>
    public Guid PersonId { get; init; }

    /// <summary>The company.</summary>
    public Guid CompanyId { get; init; }

    public string? Position { get; init; }

    public string? Department { get; init; }

    public string? Email { get; init; }

    public string? Phone { get; init; }

    /// <summary>Make the person the main contact of the company (at most one per company).</summary>
    public bool IsPrimary { get; init; }
}

/// <summary>An entry of the history of a contact.</summary>
/// <param name="Id">The entry.</param>
/// <param name="ContactId">The contact.</param>
/// <param name="Kind">Note, call, meeting, e-mail.</param>
/// <param name="OccurredAt">When it happened (UTC).</param>
/// <param name="Text">What happened (at most 4000 characters).</param>
/// <param name="Author">Who wrote it; null for the system.</param>
public sealed record NoteDto(Guid Id, Guid ContactId, NoteKind Kind, DateTime OccurredAt, string Text, string? Author = null);

/// <summary>What a page or a client sends to add an entry to the history.</summary>
public sealed record NoteInput
{
    /// <summary>The id a client chose for the entry: sent again, it answers the entry that is there. Null lets the server choose.</summary>
    public Guid? Id { get; init; }

    public NoteKind Kind { get; init; } = NoteKind.Note;

    /// <summary>When it happened; null for now.</summary>
    public DateTime? OccurredAt { get; init; }

    /// <summary>The text (required, at most 4000 characters).</summary>
    public string? Text { get; init; }
}

/// <summary>The payload of the events <c>contacts.contact.created</c>, <c>.updated</c> and <c>.deleted</c> (version 1).</summary>
/// <param name="AppId">The contact.</param>
/// <param name="Number">Its number.</param>
/// <param name="Kind">Company or person.</param>
/// <param name="Name">Its name.</param>
/// <param name="IsCustomer">A customer.</param>
/// <param name="IsSupplier">A supplier.</param>
/// <param name="Status">Its state.</param>
public sealed record ContactEvent(Guid AppId, string Number, ContactKind Kind, string Name, bool IsCustomer, bool IsSupplier, ContactStatus Status);

/// <summary>The payload of the event <c>contacts.note.added</c> (version 1).</summary>
/// <param name="AppId">The entry.</param>
/// <param name="ContactAppId">The contact.</param>
/// <param name="Kind">Note, call, meeting, e-mail.</param>
/// <param name="Text">The text, at most 200 characters.</param>
public sealed record ContactNoteEvent(Guid AppId, Guid ContactAppId, NoteKind Kind, string Text);
