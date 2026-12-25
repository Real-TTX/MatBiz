using MatBiz.Domain.Datev;

namespace MatBiz.Contracts.Tax;

/// <summary>What the export for DATEV needs to know of the tax adviser and the company.</summary>
public sealed record DatevSettingsDto
{
    /// <summary>The number of the tax adviser ("Beraternummer"); null while nobody entered it.</summary>
    public int? Consultant { get; init; }

    /// <summary>The number of the client ("Mandantennummer"); null while nobody entered it.</summary>
    public int? Client { get; init; }

    /// <summary>The month the fiscal year starts in, 1 to 12.</summary>
    public int FiscalYearStartMonth { get; init; }

    /// <summary>How many digits an account has, 4 to 8; an account of a customer or supplier has one more.</summary>
    public int AccountLength { get; init; }

    /// <summary>The chart the file names: that of the template the accounts were taken from (<c>POST datev/accounts/template</c>).</summary>
    public DatevChart Chart { get; init; }

    public DatevPartyMode PartyMode { get; init; }

    /// <summary>The first number customers get when each has its own.</summary>
    public int DebtorFrom { get; init; }

    /// <summary>The first number suppliers get when each has its own.</summary>
    public int CreditorFrom { get; init; }

    /// <summary>Whether a booking names the day its tax counts when that is another one than the date of the document.</summary>
    public bool TaxDayColumns { get; init; }

    /// <summary>How many accounts are entered.</summary>
    public int Accounts { get; init; }

    /// <summary>How many of them come from a template and nobody confirmed them.</summary>
    public int ToCheck { get; init; }

    /// <summary>How many customers and suppliers have a number of their own: while there are some, the length of the accounts stays.</summary>
    public int Parties { get; init; }

    /// <summary>The revision; 0 while nothing was ever saved.</summary>
    public long Revision { get; init; }

    /// <summary>Rises with every change of an account, for <see cref="DatevTemplateInput.Revision"/>.</summary>
    public long AccountsRevision { get; init; }
}

/// <summary>The settings of the export (<c>PUT datev/settings</c>).</summary>
public sealed record DatevSettingsInput
{
    /// <summary>1001 to 9999999; null for none.</summary>
    public int? Consultant { get; init; }

    /// <summary>1 to 99999; null for none.</summary>
    public int? Client { get; init; }

    /// <summary>1 to 12.</summary>
    public int FiscalYearStartMonth { get; init; } = 1;

    /// <summary>4 to 8. The accounts entered already get zeros at their end, or lose them.</summary>
    public int AccountLength { get; init; } = 4;

    public DatevPartyMode PartyMode { get; init; }

    /// <summary>The first number of customers; null for the start of their range.</summary>
    public int? DebtorFrom { get; init; }

    /// <summary>The first number of suppliers; null for the start of their range.</summary>
    public int? CreditorFrom { get; init; }

    public bool TaxDayColumns { get; init; }
}

/// <summary>A place of the assignment with its account, or without one yet.</summary>
public sealed record DatevAccountDto
{
    /// <summary>The place as one word (<c>Revenue~taxable~19~~</c>).</summary>
    public required string Key { get; init; }

    public DatevPurpose Purpose { get; init; }

    /// <summary>What it is for, as people read it.</summary>
    public required string Name { get; init; }

    /// <summary>The key of the tax case; null for every one.</summary>
    public string? CaseKey { get; init; }

    /// <summary>The rate; null for every one.</summary>
    public decimal? Percent { get; init; }

    /// <summary>The key of the cost category; empty for lines without one, null when it is about none.</summary>
    public string? CostCategory { get; init; }

    /// <summary>The key of the method of payment; empty for payments without one, null when it is about none.</summary>
    public string? PaymentMethod { get; init; }

    /// <summary>The account; null while there is none.</summary>
    public string? Account { get; init; }

    /// <summary>DATEV works the tax out from the account itself.</summary>
    public bool Automatic { get; init; }

    /// <summary>The tax key instead of the one of the tax case; null for that one.</summary>
    public string? TaxKey { get; init; }

    /// <summary>The key a booking gets without a <see cref="TaxKey"/>; null when it depends on the tax case, or when nobody knows one.</summary>
    public string? UsualTaxKey { get; init; }

    /// <summary>Whether a person saved it; false for one of a template.</summary>
    public bool Confirmed { get; init; }

    /// <summary>Where the number of the template was read; null for one a person entered.</summary>
    public string? Source { get; init; }

    /// <summary>Whether the export goes on without it: something is left out then, or a wider place has the account.</summary>
    public bool Optional { get; init; }

    /// <summary>The revision; 0 while there never was an account.</summary>
    public long Revision { get; init; }
}

/// <summary>An account to save.</summary>
/// <param name="Key">The place (<see cref="DatevAccountDto.Key"/>).</param>
/// <param name="Account">The account, digits only; null takes it away.</param>
/// <param name="Automatic">DATEV works the tax out from the account itself.</param>
/// <param name="TaxKey">The tax key instead of the one of the tax case; null for that one.</param>
/// <param name="Revision">The revision one saw (<see cref="DatevAccountDto.Revision"/>, 0 when there was no account); null checks nothing.</param>
public sealed record DatevAccountInput(string Key, string? Account, bool Automatic = false, string? TaxKey = null, long? Revision = null);

/// <summary>Which template to take (<c>POST datev/accounts/template</c>).</summary>
/// <param name="Chart">The template; <see cref="DatevChart.None"/> takes every account away.</param>
/// <param name="Revision">The <see cref="DatevSettingsDto.AccountsRevision"/> one saw; null checks nothing.</param>
public sealed record DatevTemplateInput(DatevChart Chart, long? Revision = null);

/// <summary>What to export (<c>POST datev/exports</c>).</summary>
/// <param name="From">The first day.</param>
/// <param name="To">The last day: at most a year.</param>
/// <param name="Sources">What of it; null for everything the one who asks may read.</param>
/// <param name="IncludeExported">Takes what an earlier export has once more.</param>
public sealed record DatevRange(DateOnly From, DateOnly To, IReadOnlyList<DatevSource>? Sources = null, bool IncludeExported = false);

/// <summary>What an export would hold and what is missing for it.</summary>
public sealed record DatevPreviewDto
{
    public DateOnly From { get; init; }

    public DateOnly To { get; init; }

    public required string Currency { get; init; }

    /// <summary>What it takes, per source.</summary>
    public IReadOnlyList<DatevSourceDto> Sources { get; init; } = [];

    /// <summary>How many bookings it has.</summary>
    public int Bookings { get; init; }

    /// <summary>How many records of the period an earlier export has already; they are not taken again.</summary>
    public int Exported { get; init; }

    /// <summary>What is missing: nothing is exported while there is something.</summary>
    public IReadOnlyList<DatevGapDto> Gaps { get; init; } = [];

    /// <summary>What stays out of the file and has to be booked by the tax adviser.</summary>
    public IReadOnlyList<DatevLeftOutDto> LeftOut { get; init; } = [];

    /// <summary>What one should know; it stops nothing.</summary>
    public IReadOnlyList<DatevNoticeDto> Notices { get; init; } = [];

    /// <summary>Whether it can be exported.</summary>
    public bool CanExport { get; init; }
}

/// <summary>What a source gives.</summary>
/// <param name="Source">The source.</param>
/// <param name="Records">How many documents or payments.</param>
/// <param name="Bookings">How many bookings they give.</param>
/// <param name="Total">What the documents add up to, or the money that moved.</param>
public sealed record DatevSourceDto(DatevSource Source, int Records, int Bookings, decimal Total);

/// <summary>Something that is missing.</summary>
/// <param name="Code">What.</param>
/// <param name="Text">The same as a sentence.</param>
/// <param name="Key">The place whose account is missing (<see cref="DatevAccountDto.Key"/>); null for something else.</param>
/// <param name="Count">How many records wait for it.</param>
/// <param name="Examples">The numbers of the first of them.</param>
public sealed record DatevGapDto(DatevGapCode Code, string Text, string? Key, int Count, IReadOnlyList<string> Examples);

/// <summary>Something that is in no file.</summary>
/// <param name="Code"><c>currency</c>, <c>write_off</c>, <c>fee</c>, <c>prepaid</c>, <c>tax</c> (the tax does not fit the rate) or <c>transfer</c> (an offset or an allocation joins two personal accounts; the list in the ZIP names both).</param>
/// <param name="Text">Why, as a sentence.</param>
/// <param name="Count">How many records.</param>
/// <param name="Amount">What they add up to; null for several currencies.</param>
/// <param name="Examples">The numbers of the first of them.</param>
public sealed record DatevLeftOutDto(string Code, string Text, int Count, decimal? Amount, IReadOnlyList<string> Examples);

/// <summary>Something one should know.</summary>
/// <param name="Code"><c>accounts_to_check</c>, <c>tax_differs</c>, <c>paper</c>, <c>tax_day</c>, <c>earlier</c> or <c>earlier_by_hand</c>.</param>
/// <param name="Text">The same as a sentence.</param>
/// <param name="Count">How many it is about.</param>
/// <param name="Examples">The numbers of the first of them.</param>
public sealed record DatevNoticeDto(string Code, string Text, int Count, IReadOnlyList<string> Examples);

/// <summary>An export that was made. It never changes.</summary>
public sealed record DatevExportDto
{
    public required Guid Id { get; init; }

    public DateOnly From { get; init; }

    public DateOnly To { get; init; }

    public IReadOnlyList<DatevSource> Sources { get; init; } = [];

    public int Bookings { get; init; }

    /// <summary>How many documents and payments it has.</summary>
    public int Records { get; init; }

    /// <summary>The name of the file (ZIP).</summary>
    public required string FileName { get; init; }

    /// <summary>Its size in bytes.</summary>
    public long Size { get; init; }

    /// <summary>The SHA-256 of the file, lower case hex.</summary>
    public required string Sha256 { get; init; }

    public DateTime CreatedAt { get; init; }

    /// <summary>The name of the one who made it; null for the system.</summary>
    public string? CreatedBy { get; init; }
}
