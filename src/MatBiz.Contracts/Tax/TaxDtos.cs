using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;

namespace MatBiz.Contracts.Tax;

/// <summary>A tax rate the company works with: of its country's profile or one of its own.</summary>
public sealed record RateDto
{
    /// <summary>The company's own rate; null for one of the profile.</summary>
    public Guid? Id { get; init; }

    /// <summary>The country as ISO code.</summary>
    public required string Country { get; init; }

    /// <summary>The name of the country.</summary>
    public required string CountryName { get; init; }

    /// <summary>The key of the class (<c>standard</c>).</summary>
    public required string RateClass { get; init; }

    /// <summary>The name of the class.</summary>
    public required string RateClassName { get; init; }

    public decimal Percent { get; init; }

    /// <summary>The first day of supply it applies to.</summary>
    public DateOnly ValidFrom { get; init; }

    /// <summary>The last one; null for until further notice.</summary>
    public DateOnly? ValidTo { get; init; }

    /// <summary>The revision of the company's own rate; null for one of the profile.</summary>
    public long? Revision { get; init; }
}

/// <summary>A rate of the company (<c>POST rates</c>, <c>PUT rates/{id}</c>). It wins over the profile's rate in its period.</summary>
/// <param name="Country">The country as ISO code.</param>
/// <param name="RateClass">The key of the class.</param>
/// <param name="Percent">0 to 100, two places.</param>
/// <param name="ValidFrom">The first day of supply it applies to.</param>
/// <param name="ValidTo">The last one; null for until further notice.</param>
public sealed record RateInput(string Country, string RateClass, decimal Percent, DateOnly ValidFrom, DateOnly? ValidTo = null);

/// <summary>A tax case as the company uses it. Key, direction and category are fixed.</summary>
public sealed record TaxCaseDto
{
    /// <summary>The key (<c>taxable</c>).</summary>
    public required string Key { get; init; }

    /// <summary>Its name.</summary>
    public required string Name { get; init; }

    public TaxDirection Direction { get; init; }

    public TaxCategory Category { get; init; }

    /// <summary>Whether the company works out the tax of a purchase itself and owes it: the case has fields for the base and the tax too, not only for the input tax.</summary>
    public bool SelfAssessed { get; init; }

    /// <summary>Whether it is offered for new documents.</summary>
    public bool Active { get; init; } = true;

    /// <summary>Whether its documents have a note that can be written differently.</summary>
    public bool HasNote { get; init; }

    /// <summary>The note documents get now, in German; null for none.</summary>
    public string? NoteDe { get; init; }

    /// <summary>The same in English.</summary>
    public string? NoteEn { get; init; }

    /// <summary>Whether the note is the company's own.</summary>
    public bool OwnNote { get; init; }

    /// <summary>The fields of the VAT return per rate; empty when it has none.</summary>
    public IReadOnlyList<TaxCaseFieldsDto> Fields { get; init; } = [];

    /// <summary>Whether the fields are the company's own.</summary>
    public bool OwnFields { get; init; }

    /// <summary>Whether the fields can be changed: only where there is a form, and only of a case that has some.</summary>
    public bool CanChangeFields { get; init; }

    /// <summary>The revision of the company's setting; null while it has none.</summary>
    public long? Revision { get; init; }
}

/// <summary>The fields of a tax case at one rate.</summary>
/// <param name="Percent">The rate; null for every other one.</param>
/// <param name="Base">The number of the base; null for none.</param>
/// <param name="Tax">The number of the tax; null when it stands at the base.</param>
/// <param name="InputTax">The number of the input tax; null for none.</param>
public sealed record TaxCaseFieldsDto(decimal? Percent, string? Base, string? Tax, string? InputTax);

/// <summary>What a company changes at a tax case (<c>PUT cases/{key}</c>).</summary>
/// <param name="Active">Whether it is offered for new documents.</param>
/// <param name="NoteDe">The note on German documents; null or empty takes the standard one.</param>
/// <param name="NoteEn">The note on English documents; null or empty takes the standard one.</param>
/// <param name="Fields">The fields per rate, one for every rate the standard ones name; null or an empty list takes the standard ones.</param>
public sealed record CaseSettingInput(bool Active = true, string? NoteDe = null, string? NoteEn = null, IReadOnlyList<TaxCaseFieldsDto>? Fields = null);

/// <summary>How many documents of a period have a tax case.</summary>
/// <param name="Key">The key of the case.</param>
/// <param name="Name">Its name.</param>
/// <param name="Direction">Sales or purchases.</param>
/// <param name="Category">Its category.</param>
/// <param name="Percent">The rate, under the margin scheme that of the tax in the margin; null when it has none.</param>
/// <param name="Documents">The documents.</param>
/// <param name="Fields">The fields they go to; empty for none.</param>
public sealed record TaxCaseCountDto(string Key, string Name, TaxDirection Direction, TaxCategory Category, decimal? Percent, int Documents, IReadOnlyList<string> Fields);

/// <summary>How many documents of a period are e-invoices.</summary>
/// <param name="Outgoing">The invoices and credit notes issued.</param>
/// <param name="EInvoices">Those that are e-invoices.</param>
/// <param name="Incoming">The approved invoices and credit notes of suppliers; null while the module purchasing is off.</param>
/// <param name="DutyFrom">The day from which every invoice to a business has to be one; null where the country has no such day.</param>
public sealed record EInvoiceShareDto(int Outgoing, int EInvoices, int? Incoming, DateOnly? DutyFrom);

/// <summary>The recapitulative statement of a period.</summary>
public sealed record RecapitulativeDto
{
    /// <summary>The period, <c>2026-11</c> or <c>2026-Q4</c>.</summary>
    public required string Period { get; init; }

    public DateOnly From { get; init; }

    public DateOnly To { get; init; }

    public required string Currency { get; init; }

    /// <summary>A row per VAT ID, goods and services apart.</summary>
    public IReadOnlyList<RecapitulativeRowDto> Rows { get; init; } = [];

    /// <summary>The sum of the goods.</summary>
    public decimal Goods { get; init; }

    /// <summary>The sum of the services.</summary>
    public decimal Services { get; init; }

    /// <summary>How many documents that belong here are left out because they are in another currency.</summary>
    public int OtherCurrency { get; init; }
}

/// <summary>A row of the recapitulative statement.</summary>
/// <param name="VatId">The VAT ID without blanks, a Greek one with <c>EL</c>; empty when the documents name none.</param>
/// <param name="Kind">Goods or service.</param>
/// <param name="Partner">The customer; null for somebody who may not read invoices.</param>
/// <param name="Documents">How many documents it is made of.</param>
/// <param name="Net">The sum of the bases.</param>
/// <param name="Plausible">Whether the VAT ID is written like one.</param>
public sealed record RecapitulativeRowDto(string VatId, RecapitulativeKind Kind, string? Partner, int Documents, decimal Net, bool Plausible);

/// <summary>The overview of the one-stop shop for a quarter.</summary>
public sealed record OssDto
{
    /// <summary>The quarter, <c>2026-Q4</c>.</summary>
    public required string Period { get; init; }

    public DateOnly From { get; init; }

    public DateOnly To { get; init; }

    public required string Currency { get; init; }

    /// <summary>Whether the company takes part (<c>tax.oss.enabled</c>).</summary>
    public bool Enabled { get; init; }

    /// <summary>A row per country and rate.</summary>
    public IReadOnlyList<OssRowDto> Rows { get; init; } = [];

    /// <summary>The sum of the bases.</summary>
    public decimal Net { get; init; }

    /// <summary>The sum of the tax.</summary>
    public decimal Tax { get; init; }

    /// <summary>The distance sales of the year of the quarter against the threshold.</summary>
    public required TaxLimitDto CurrentYear { get; init; }

    /// <summary>Those of the year before.</summary>
    public required TaxLimitDto PreviousYear { get; init; }

    /// <summary>How many distance sales of the two years are left out because they are in another currency.</summary>
    public int OtherCurrency { get; init; }
}

/// <summary>A row of the overview of the one-stop shop.</summary>
/// <param name="Country">The country the goods went to as ISO code; empty when the documents name none.</param>
/// <param name="CountryName">Its name.</param>
/// <param name="Percent">The rate there.</param>
/// <param name="Documents">How many documents it is made of.</param>
/// <param name="Net">The base.</param>
/// <param name="Tax">The tax.</param>
public sealed record OssRowDto(string Country, string CountryName, decimal Percent, int Documents, decimal Net, decimal Tax);

/// <summary>A turnover against its limit.</summary>
/// <param name="Year">The year.</param>
/// <param name="Turnover">The turnover.</param>
/// <param name="Limit">The limit.</param>
/// <param name="Level">Where it stands.</param>
public sealed record TaxLimitDto(int Year, decimal Turnover, decimal Limit, TaxLimitLevel Level)
{
    /// <summary>The exempt sales of a small business, which the turnover leaves out: most of them do not count for the limit, but not every one.</summary>
    public decimal Exempt { get; init; }

    /// <summary>Whether the turnover is over the limit only together with the exempt sales: a tax adviser has to look at it.</summary>
    public bool ExceededWithExempt { get; init; }
}

/// <summary>The turnover of a small business against its limits.</summary>
/// <param name="Applies">Whether the company is a small business and its country has limits; the rest is empty otherwise.</param>
/// <param name="Currency">The currency of the limits.</param>
/// <param name="Gross">Whether turnover and limits are gross (Austria).</param>
/// <param name="PreviousYear">The year before.</param>
/// <param name="CurrentYear">This year.</param>
public sealed record SmallBusinessDto(bool Applies, string Currency, bool Gross, TaxLimitDto? PreviousYear, TaxLimitDto? CurrentYear)
{
    /// <summary>How many invoices and credit notes of the two years are left out because they are in another currency.</summary>
    public int OtherCurrency { get; init; }
}
