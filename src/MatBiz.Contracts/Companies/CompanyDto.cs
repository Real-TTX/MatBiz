namespace MatBiz.Contracts.Companies;

/// <summary>
/// The master data of a company (the tenant) as pages, the API, modules and the PDF see it (K-02). The one place for name, sender address,
/// tax numbers, register and bank accounts: no module keeps its own copy in its settings.
/// </summary>
public sealed record CompanyDto
{
    /// <summary>The id of the company (its <c>AppId</c>).</summary>
    public required Guid Id { get; init; }

    /// <summary>The name (<c>Klangwerk HiFi GmbH</c>).</summary>
    public required string Name { get; init; }

    /// <summary>A second line of the name, under it in the sender block (the owner under a trading name).</summary>
    public string? NameLine2 { get; init; }

    /// <summary>The short name, unique in the installation (<c>klangwerk-hifi-gmbh</c>).</summary>
    public required string Slug { get; init; }

    /// <summary>The owner or the managing directors (a line of the footer).</summary>
    public string? Manager { get; init; }

    public string? Street { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    /// <summary>The country as ISO 3166-1 code (<c>DE</c>): the tax engine chooses its profile by it. The name for print comes from the catalogue.</summary>
    public required string Country { get; init; }

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public string? Website { get; init; }

    /// <summary>The contact of the seller for the e-invoice (V-08): a person.</summary>
    public string? ContactName { get; init; }

    /// <summary>The telephone of <see cref="ContactName"/>.</summary>
    public string? ContactPhone { get; init; }

    /// <summary>The e-mail of <see cref="ContactName"/>.</summary>
    public string? ContactEmail { get; init; }

    /// <summary>The tax number ("Steuernummer").</summary>
    public string? TaxNumber { get; init; }

    /// <summary>The VAT id, normalized (<c>DE318204667</c>).</summary>
    public string? VatId { get; init; }

    /// <summary>Court of registration and number (<c>Amtsgericht Hamburg, HRB 148221</c>).</summary>
    public string? Register { get; init; }

    /// <summary>A small business (section 19 UStG); what that means on a document decides the document kernel (V-03, V-04).</summary>
    public bool SmallBusiness { get; init; }

    /// <summary>The currency as ISO 4217 code (<c>EUR</c>).</summary>
    public required string Currency { get; init; }

    /// <summary>The language of the company's documents (<c>de</c>, <c>en</c>).</summary>
    public required string Language { get; init; }

    /// <summary>The IANA time zone "today" is computed in (<c>Europe/Berlin</c>).</summary>
    public required string TimeZone { get; init; }

    /// <summary>False for a company that was taken out of use: it keeps its data, but nobody can choose it.</summary>
    public bool IsActive { get; init; } = true;

    /// <summary>The bank accounts, the default first, then by their order.</summary>
    public IReadOnlyList<BankAccountDto> BankAccounts { get; init; } = [];

    /// <summary>The small line of the sender above the address: name · street · postal code and city.</summary>
    public required string SenderLine { get; init; }

    /// <summary>Whether the company has a logo (<c>ICompanyReader.LogoAsync</c>).</summary>
    public bool HasLogo { get; init; }

    /// <summary>The revision: give it back when saving, a newer one in the meantime is a conflict.</summary>
    public long Revision { get; init; }

    /// <summary>The bank account that documents name: the default; null without any.</summary>
    public BankAccountDto? DefaultBankAccount => BankAccounts.FirstOrDefault(b => b.IsDefault) ?? BankAccounts.FirstOrDefault();

    /// <summary>What saving these master data unchanged would send: the start of a form that changes some of them (<c>dto.ToInput() with { … }</c>).</summary>
    public CompanyInput ToInput() => new()
    {
        Name = Name,
        NameLine2 = NameLine2,
        Slug = Slug,
        Manager = Manager,
        Street = Street,
        PostalCode = PostalCode,
        City = City,
        Country = Country,
        Email = Email,
        Phone = Phone,
        Website = Website,
        ContactName = ContactName,
        ContactPhone = ContactPhone,
        ContactEmail = ContactEmail,
        TaxNumber = TaxNumber,
        VatId = VatId,
        Register = Register,
        SmallBusiness = SmallBusiness,
        Currency = Currency,
        Language = Language,
        TimeZone = TimeZone,
    };
}

/// <summary>
/// What a page or a client sends to create or change a company. Empty texts are stored as nothing; <see cref="Slug"/> empty means "from the
/// name" for a new company and "as it is" for a change; <see cref="Country"/>, <see cref="Currency"/>, <see cref="Language"/> and
/// <see cref="TimeZone"/> empty take their defaults (<c>DE</c>, <c>EUR</c>, <c>de</c>, <c>Europe/Berlin</c>); an empty currency takes the one of the
/// country's tax profile when MatBiz has one (<c>CH</c>: <c>CHF</c>, X-04).
/// </summary>
public sealed record CompanyInput
{
    /// <summary>The name (required, at most 200 characters).</summary>
    public string? Name { get; init; }

    public string? NameLine2 { get; init; }

    /// <summary>The short name: lower case letters, digits, dashes, at most 60 characters, unique.</summary>
    public string? Slug { get; init; }

    public string? Manager { get; init; }

    public string? Street { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    /// <summary>ISO 3166-1, two letters.</summary>
    public string? Country { get; init; }

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public string? Website { get; init; }

    public string? ContactName { get; init; }

    public string? ContactPhone { get; init; }

    public string? ContactEmail { get; init; }

    public string? TaxNumber { get; init; }

    /// <summary>The VAT id in any form (<c>de 318 204 667</c>); stored normalized.</summary>
    public string? VatId { get; init; }

    public string? Register { get; init; }

    public bool SmallBusiness { get; init; }

    /// <summary>ISO 4217, three letters.</summary>
    public string? Currency { get; init; }

    /// <summary><c>de</c> or <c>en</c>.</summary>
    public string? Language { get; init; }

    /// <summary>An IANA time zone.</summary>
    public string? TimeZone { get; init; }
}

/// <summary>A company in the list of all companies (only for an administrator).</summary>
/// <param name="Id">The id of the company.</param>
/// <param name="Name">Its name.</param>
/// <param name="Slug">Its short name.</param>
/// <param name="City">Its city.</param>
/// <param name="Country">Its country (ISO code).</param>
/// <param name="IsActive">False when it was taken out of use.</param>
public sealed record CompanyListItemDto(Guid Id, string Name, string Slug, string? City, string Country, bool IsActive);

/// <summary>Which companies the list of all companies shows.</summary>
/// <param name="Search">Words in the name, the short name or the city; null for all.</param>
/// <param name="Active">Only active (true) or only inactive (false) companies; null for both.</param>
/// <param name="Page">The page.</param>
public sealed record CompanyQuery(string? Search = null, bool? Active = null, Lists.PageQuery? Page = null);

/// <summary>A company a person can choose (the switcher of the shell, <c>GET companies</c>).</summary>
/// <param name="Id">The id of the company.</param>
/// <param name="Name">Its name.</param>
/// <param name="Slug">Its short name.</param>
/// <param name="IsCurrent">Whether it is the company the call works in.</param>
public sealed record CompanyChoiceDto(Guid Id, string Name, string Slug, bool IsCurrent);

/// <summary>A person who works in a company (the names come with K-04).</summary>
/// <param name="PersonId">The person.</param>
/// <param name="LastUsedDate">When the person last chose the company (UTC); null when never.</param>
public sealed record CompanyMemberDto(long PersonId, DateTime? LastUsedDate);

/// <summary>A bank account of the company.</summary>
/// <param name="Id">The id of the account.</param>
/// <param name="Label">The name in lists ("Geschäftskonto").</param>
/// <param name="BankName">The bank.</param>
/// <param name="Iban">The IBAN, normalized (<c>DE34200505501234567890</c>).</param>
/// <param name="Bic">The BIC, normalized; empty when none was given.</param>
/// <param name="AccountHolder">The holder when it is not the company.</param>
/// <param name="IsDefault">The account documents name; exactly one of the accounts of a company.</param>
/// <param name="SortOrder">The order in lists and in the footer.</param>
/// <param name="Revision">The revision.</param>
public sealed record BankAccountDto(Guid Id, string? Label, string? BankName, string Iban, string? Bic, string? AccountHolder, bool IsDefault, int SortOrder, long Revision);

/// <summary>What a page or a client sends to save a bank account.</summary>
/// <param name="Id">The account to change; null for a new one.</param>
/// <param name="Label">The name in lists.</param>
/// <param name="BankName">The bank.</param>
/// <param name="Iban">The IBAN in any form (required, valid check digits, unique in the company).</param>
/// <param name="Bic">The BIC (8 or 11 characters) or nothing.</param>
/// <param name="AccountHolder">The holder when it is not the company.</param>
/// <param name="IsDefault">Make it the default: every other account stops being one. The first account is the default anyway.</param>
/// <param name="SortOrder">The order; null puts a new account last and keeps the place of an existing one.</param>
public sealed record BankAccountInput(Guid? Id, string? Label, string? BankName, string? Iban, string? Bic, string? AccountHolder, bool IsDefault = false, int? SortOrder = null);

/// <summary>The logo of a company.</summary>
/// <param name="Content">The bytes.</param>
/// <param name="ContentType"><c>image/png</c>, <c>image/jpeg</c> or <c>image/svg+xml</c>.</param>
/// <param name="Sha256">The SHA-256 of the bytes in lower case hex (a cache key).</param>
/// <param name="Width">The width in pixels, when known.</param>
/// <param name="Height">The height in pixels, when known.</param>
public sealed record CompanyLogoDto(byte[] Content, string ContentType, string Sha256, int? Width, int? Height);
