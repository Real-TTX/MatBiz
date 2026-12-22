namespace MatBiz.Contracts.Contacts;

/// <summary>
/// The read contract of the contacts (V-01) for every other module: the document editor, sales, invoices, purchasing, the extensions. Always the
/// contacts of the actor's company. While the module <c>contacts</c> is off, the kernel's empty implementation answers (<see cref="Available"/>
/// false, nothing found) and the caller hides what needs contacts. Documents copy what they need as a snapshot (<see cref="SnapshotAsync"/>);
/// a later change of the contact changes no document.
/// </summary>
public interface IContactReader
{
    /// <summary>Whether the module is on in the actor's company: false for the empty implementation.</summary>
    bool Available { get; }

    /// <summary>A contact in short; null when there is none with this id in the company (or it is deleted).</summary>
    Task<ContactRef?> FindAsync(Guid appId, CancellationToken ct = default);

    /// <summary>
    /// Contacts whose name, number, e-mail, city or VAT id contains <paramref name="text"/> (empty: the first by name), only <see cref="ContactStatus.Active"/>
    /// ones, of <paramref name="role"/> when given, at most <paramref name="max"/>, by name.
    /// </summary>
    Task<IReadOnlyList<ContactRef>> SearchAsync(string? text, ContactRole? role = null, int max = 20, CancellationToken ct = default);

    /// <summary>
    /// What a document copies of the contact: number, name, addition, the chosen contact person (<paramref name="personAppId"/>, else the
    /// main one), e-mail, language, tax data, defaults and the billing and shipping address (the default of the kind, else the main address).
    /// Null when there is no such contact.
    /// </summary>
    Task<ContactSnapshot?> SnapshotAsync(Guid appId, Guid? personAppId = null, CancellationToken ct = default);

    /// <summary>The main address and the further addresses of the contact (main first, then by kind, the default of a kind first).</summary>
    Task<IReadOnlyList<ContactAddressRef>> AddressesAsync(Guid appId, CancellationToken ct = default);

    /// <summary>The contact persons of a company, the main one first.</summary>
    Task<IReadOnlyList<ContactPersonRef>> PersonsAsync(Guid appId, CancellationToken ct = default);

    /// <summary>
    /// Suggestions for a sender or recipient that is not linked yet (an incoming invoice, a bank line): first the contacts with the VAT id
    /// <paramref name="vatId"/>, then those with the IBAN <paramref name="iban"/>, then those whose name equals or contains
    /// <paramref name="name"/>; each contact once, at most ten. Nobody is created.
    /// </summary>
    Task<IReadOnlyList<ContactMatch>> MatchAsync(string? vatId, string? iban, string? name, CancellationToken ct = default);
}

/// <summary>
/// The usage of contacts by documents (V-01, implemented by the modules with documents, V-04): whether a contact may be deleted or must be
/// locked because a document within its retention period names it.
/// </summary>
public interface IContactUsage
{
    /// <summary>The date of the youngest finalised document that names the contact; null when none does.</summary>
    Task<DateOnly?> LastUsedAsync(Guid contactAppId, CancellationToken ct = default);
}

/// <summary>A contact in short.</summary>
/// <param name="AppId">The contact.</param>
/// <param name="Number">Its number.</param>
/// <param name="Name">Its name.</param>
/// <param name="Kind">Company or person.</param>
/// <param name="IsCustomer">A customer.</param>
/// <param name="IsSupplier">A supplier.</param>
/// <param name="Status">Its state.</param>
/// <param name="City">The city of the main address.</param>
/// <param name="Country">The country of the main address.</param>
/// <param name="Group">The key of its group.</param>
public sealed record ContactRef(
    Guid AppId,
    string Number,
    string Name,
    ContactKind Kind,
    bool IsCustomer,
    bool IsSupplier,
    ContactStatus Status,
    string? City,
    string? Country,
    string? Group);

/// <summary>An address of a contact as a document copies it.</summary>
/// <param name="AppId">The further address; null for the main address on the contact.</param>
/// <param name="Kind">Its kind; null for the main address.</param>
/// <param name="Name">The name on the address (the contact's for the main one).</param>
/// <param name="Addition">A second line.</param>
/// <param name="Street">The street.</param>
/// <param name="PostalCode">The postal code.</param>
/// <param name="City">The city.</param>
/// <param name="Country">The ISO code of the country.</param>
/// <param name="IsDefault">The default of its kind (true for the main address).</param>
public sealed record ContactAddressRef(
    Guid? AppId,
    AddressKind? Kind,
    string? Name,
    string? Addition,
    string? Street,
    string? PostalCode,
    string? City,
    string? Country,
    bool IsDefault);

/// <summary>A contact person of a company.</summary>
/// <param name="AppId">The person.</param>
/// <param name="Name">Its name.</param>
/// <param name="Position">The function at the company.</param>
/// <param name="Department">The department at the company.</param>
/// <param name="Email">The e-mail address there (else the person's).</param>
/// <param name="Phone">The phone number there (else the person's).</param>
/// <param name="IsPrimary">The main contact of the company.</param>
public sealed record ContactPersonRef(Guid AppId, string Name, string? Position, string? Department, string? Email, string? Phone, bool IsPrimary);

/// <summary>What a document copies of a contact when it is chosen (ARCHITECTURE 4.3).</summary>
/// <param name="AppId">The contact.</param>
/// <param name="Number">Its number.</param>
/// <param name="Name">Its name.</param>
/// <param name="Addition">A second line of the name.</param>
/// <param name="Person">The contact person: the chosen one, else the main one; null for none.</param>
/// <param name="Email">The e-mail address: of the person when chosen and set, else the contact's.</param>
/// <param name="Language">The language of documents; null for the company's.</param>
/// <param name="IsBusiness">A business customer.</param>
/// <param name="VatId">The VAT id.</param>
/// <param name="TaxNumber">The tax number.</param>
/// <param name="BuyerReference">The buyer reference (Leitweg-ID).</param>
/// <param name="InvoiceEmail">The address of invoices and e-invoices.</param>
/// <param name="PaymentTermDays">The days to pay.</param>
/// <param name="TaxCase">The key of the tax case.</param>
/// <param name="PriceGroup">The price group.</param>
/// <param name="Billing">The billing address: the default of the kind, else the main address.</param>
/// <param name="Shipping">The shipping address: the default of the kind, else the main address.</param>
public sealed record ContactSnapshot(
    Guid AppId,
    string Number,
    string Name,
    string? Addition,
    ContactPersonRef? Person,
    string? Email,
    string? Language,
    bool IsBusiness,
    string? VatId,
    string? TaxNumber,
    string? BuyerReference,
    string? InvoiceEmail,
    int? PaymentTermDays,
    string? TaxCase,
    string? PriceGroup,
    ContactAddressRef Billing,
    ContactAddressRef Shipping);

/// <summary>A suggestion of <see cref="IContactReader.MatchAsync"/>.</summary>
/// <param name="Contact">The contact.</param>
/// <param name="By">What matched: <c>vatId</c>, <c>iban</c> or <c>name</c>.</param>
public sealed record ContactMatch(ContactRef Contact, string By)
{
    /// <summary>Matched by the VAT id.</summary>
    public const string ByVatId = "vatId";

    /// <summary>Matched by the IBAN.</summary>
    public const string ByIban = "iban";

    /// <summary>Matched by the name.</summary>
    public const string ByName = "name";
}
