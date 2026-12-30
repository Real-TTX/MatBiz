using System.Text.Json.Serialization;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;

namespace MatBiz.Contracts.Accounting;

// ----------------------------------------------------------------------------------------------------------------- the books

/// <summary>How the company keeps its books, and what is to do.</summary>
public sealed record BooksDto
{
    /// <summary>Whether somebody set them up; nothing is booked before.</summary>
    public bool IsSetUp { get; init; }

    public long Revision { get; init; }

    /// <summary>The chart they were set up with; <see cref="DatevChart.None"/> for accounts of the company's own.</summary>
    public DatevChart Chart { get; init; }

    /// <summary>The charts the company can choose from.</summary>
    public IReadOnlyList<DatevChart> Charts { get; init; } = [];

    /// <summary>The first day that is booked.</summary>
    public DateOnly? BookFrom { get; init; }

    /// <summary>Whether invoices and payments are booked by themselves.</summary>
    public bool AutoPost { get; init; }

    /// <summary>The first day of the fiscal year of today.</summary>
    public DateOnly FiscalYearStart { get; init; }

    /// <summary>The last day of the closed months; null for none.</summary>
    public DateOnly? ClosedUntil { get; init; }

    /// <summary>How much is waiting because it could not be booked.</summary>
    public int Unposted { get; init; }

    /// <summary>The ISO code of the currency.</summary>
    public string Currency { get; init; } = string.Empty;

    /// <summary>Whether there are charts for the country of the company. Without one it makes its own accounts and says itself which one takes what.</summary>
    public bool HasCharts { get; init; }

    /// <summary>Whether the one who asks can take the accounts of a chart for DATEV too; without it a company without accounts cannot be set up with a chart.</summary>
    public bool CanTakeTemplate { get; init; }
}

/// <summary>How the books are kept.</summary>
public sealed record BooksInput
{
    /// <summary>The chart; it stays once it was chosen.</summary>
    public DatevChart Chart { get; init; }

    /// <summary>The first day that is booked; null for the first day of the fiscal year. Once it is set it can only become earlier.</summary>
    public DateOnly? BookFrom { get; init; }

    /// <summary>Whether invoices and payments are booked by themselves.</summary>
    public bool AutoPost { get; init; } = true;

    public long? Revision { get; init; }
}

// ----------------------------------------------------------------------------------------------------------------- accounts

/// <summary>An account of the books.</summary>
public sealed record LedgerAccountDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    public string Number { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public LedgerAccountType Type { get; init; }

    /// <summary>What an amount on it means for the VAT; null for nothing.</summary>
    public LedgerTaxRole? TaxRole { get; init; }

    /// <summary>The tax case; null without <see cref="TaxRole"/>.</summary>
    public string? TaxCase { get; init; }

    /// <summary>The rate; null for every rate of the case.</summary>
    public decimal? TaxPercent { get; init; }

    /// <summary>The VAT in words; null for none.</summary>
    public string? TaxLabel { get; init; }

    /// <summary>Whether it came with the chart: it can be renamed and switched off, but not deleted.</summary>
    public bool IsSystem { get; init; }

    public bool IsActive { get; init; }

    /// <summary>Whether something was booked on it: then its number, kind and VAT stay.</summary>
    public bool IsUsed { get; init; }
}

/// <summary>An account as somebody saves it.</summary>
public sealed record LedgerAccountInput
{
    /// <summary>The id a client chose for a new one, so that a call that comes twice makes one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The number: up to 10 digits, once per company.</summary>
    public string? Number { get; init; }

    public string? Name { get; init; }

    public LedgerAccountType Type { get; init; }

    public LedgerTaxRole? TaxRole { get; init; }

    public string? TaxCase { get; init; }

    public decimal? TaxPercent { get; init; }

    public bool IsActive { get; init; } = true;

    public long? Revision { get; init; }
}

/// <summary>Which account takes a tax. What else is booked goes to the accounts of the DATEV settings (<c>IDatevAccounts</c>).</summary>
public sealed record PostingRuleDto
{
    /// <summary>The place, as one word: <c>SaleTax~taxable~19</c>.</summary>
    public required string Key { get; init; }

    public long Revision { get; init; }

    /// <summary>The place in words.</summary>
    public string Label { get; init; } = string.Empty;

    public LedgerTaxRole Role { get; init; }

    public string TaxCase { get; init; } = string.Empty;

    /// <summary>The rate; null for every rate without an account of its own.</summary>
    public decimal? Percent { get; init; }

    /// <summary>The number of the account; null while there is none.</summary>
    public string? Account { get; init; }

    public string? AccountName { get; init; }
}

/// <summary>The account of a tax.</summary>
/// <param name="Account">The number of an account of the books; empty for none.</param>
/// <param name="Revision">The revision one saw; null checks nothing.</param>
public sealed record PostingRuleInput(string? Account, long? Revision = null);

// ----------------------------------------------------------------------------------------------------------------- the journal

/// <summary>An entry of the journal. It never changes: what was wrong is undone by another one.</summary>
public sealed record JournalEntryDto
{
    public required Guid Id { get; init; }

    public string Number { get; init; } = string.Empty;

    public DateOnly EntryDate { get; init; }

    /// <summary>The day the VAT in it counts.</summary>
    public DateOnly TaxDay { get; init; }

    public string Text { get; init; } = string.Empty;

    public EntrySource Source { get; init; }

    /// <summary>The kind of the record it was made of; null for one by hand.</summary>
    public string? ReferenceType { get; init; }

    public Guid? ReferenceId { get; init; }

    /// <summary>What the record is called: its number.</summary>
    public string? ReferenceLabel { get; init; }

    /// <summary>The entry this one undoes; null for none.</summary>
    public Guid? ReversesId { get; init; }

    public string? ReversesNumber { get; init; }

    /// <summary>The entry that undid this one; null while it stands.</summary>
    public Guid? ReversedById { get; init; }

    public string? ReversedByNumber { get; init; }

    /// <summary>The sum of either side.</summary>
    public decimal Total { get; init; }

    /// <summary>When it was booked (UTC).</summary>
    public DateTime PostedAt { get; init; }

    /// <summary>Who booked it; null for MatBiz itself.</summary>
    public string? PostedBy { get; init; }

    /// <summary>Whether the one who asks can undo it.</summary>
    public bool CanReverse { get; init; }

    /// <summary>Its lines; empty in a list.</summary>
    public IReadOnlyList<JournalLineDto> Lines { get; init; } = [];
}

/// <summary>A line of an entry: one of the two sides is above zero, the other one zero.</summary>
public sealed record JournalLineDto
{
    public required Guid AccountId { get; init; }

    public string Account { get; init; } = string.Empty;

    public string AccountName { get; init; } = string.Empty;

    public decimal Debit { get; init; }

    public decimal Credit { get; init; }

    public LedgerTaxRole? TaxRole { get; init; }

    public string? TaxCase { get; init; }

    public decimal? TaxPercent { get; init; }

    /// <summary>The VAT in words; null for none.</summary>
    public string? TaxLabel { get; init; }
}

/// <summary>An entry by hand.</summary>
public sealed record PostingInput
{
    /// <summary>The id a client chose, so that a call that comes twice books once; null for a new one.</summary>
    public Guid? Id { get; init; }

    public DateOnly? EntryDate { get; init; }

    public string? Text { get; init; }

    public IReadOnlyList<PostingLineInput> Lines { get; init; } = [];

    /// <summary>What of "not booked" this entry settles; null for nothing.</summary>
    public Guid? UnpostedId { get; init; }
}

/// <summary>A line of an entry by hand.</summary>
/// <param name="Account">The number of the account.</param>
/// <param name="Debit">The amount on the debit side; zero for a credit.</param>
/// <param name="Credit">The amount on the credit side; zero for a debit.</param>
public sealed record PostingLineInput(string? Account, decimal Debit = 0m, decimal Credit = 0m);

/// <summary>An entry by hand while it is written: it counts nowhere until it is booked.</summary>
public sealed record EntryDraftDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    public DateOnly EntryDate { get; init; }

    public string Text { get; init; } = string.Empty;

    /// <summary>What of "not booked" it settles; null for nothing.</summary>
    public Guid? UnpostedId { get; init; }

    public string? UnpostedLabel { get; init; }

    public decimal Debit { get; init; }

    public decimal Credit { get; init; }

    /// <summary>What is still missing on the credit side; below zero on the debit side.</summary>
    public decimal Difference { get; init; }

    /// <summary>Whether it can be booked.</summary>
    public bool IsComplete { get; init; }

    public IReadOnlyList<EntryDraftLineDto> Lines { get; init; } = [];
}

/// <summary>A line of an entry that is being written.</summary>
public sealed record EntryDraftLineDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    public string Account { get; init; } = string.Empty;

    public string AccountName { get; init; } = string.Empty;

    public decimal Debit { get; init; }

    public decimal Credit { get; init; }
}

/// <summary>The head of an entry that is being written.</summary>
public sealed record EntryDraftInput
{
    /// <summary>The id a client chose for a new one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The day; null for today.</summary>
    public DateOnly? EntryDate { get; init; }

    public string? Text { get; init; }

    public Guid? UnpostedId { get; init; }

    public long? Revision { get; init; }
}

/// <summary>A line of an entry that is being written.</summary>
public sealed record EntryDraftLineInput
{
    /// <summary>The id a client chose for a new one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The number of the account.</summary>
    public string? Account { get; init; }

    public decimal Debit { get; init; }

    public decimal Credit { get; init; }

    public long? Revision { get; init; }
}

// ----------------------------------------------------------------------------------------------------------------- not booked

/// <summary>Where something that was not booked stands.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<UnpostedState>))]
public enum UnpostedState
{
    /// <summary>Somebody has to do something.</summary>
    Open,

    /// <summary>It was booked since.</summary>
    Booked,

    /// <summary>Somebody decided that it is not booked.</summary>
    Dismissed,
}

/// <summary>A record, or a part of it, that is not in the journal, and why.</summary>
public sealed record UnpostedDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    /// <summary>The day it belongs to.</summary>
    public DateOnly Date { get; init; }

    public string? ReferenceType { get; init; }

    public Guid? ReferenceId { get; init; }

    public string? ReferenceLabel { get; init; }

    /// <summary>What it is about, in words.</summary>
    public string Text { get; init; } = string.Empty;

    public decimal Amount { get; init; }

    public string Currency { get; init; } = string.Empty;

    public LedgerGapCode Code { get; init; }

    /// <summary>What is missing: a place of the accounts, or the number of an account; null for something else.</summary>
    public string? Key { get; init; }

    /// <summary>Why, in words, and what to do.</summary>
    public string Reason { get; init; } = string.Empty;

    public UnpostedState State { get; init; }

    /// <summary>When it was settled (UTC).</summary>
    public DateTime? ResolvedAt { get; init; }

    /// <summary>Why it is not booked, by whoever decided it.</summary>
    public string? Note { get; init; }

    /// <summary>The entry that has it now; null for none.</summary>
    public Guid? EntryId { get; init; }

    /// <summary>Whether MatBiz can book it once the reason is gone; false for what only a person can book.</summary>
    public bool CanRetry { get; init; }
}

/// <summary>Why something is not booked.</summary>
/// <param name="Note">The reason.</param>
/// <param name="Revision">The revision one saw; null checks nothing.</param>
public sealed record DismissInput(string? Note, long? Revision = null);

/// <summary>What another attempt did.</summary>
/// <param name="Booked">How many were booked.</param>
/// <param name="Left">How many are still waiting.</param>
public sealed record RetryResultDto(int Booked, int Left);

// ----------------------------------------------------------------------------------------------------------------- months

/// <summary>What keeps the books of a month open.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BooksPeriodState>))]
public enum BooksPeriodState
{
    /// <summary>It is closed.</summary>
    Closed,

    /// <summary>It can be closed.</summary>
    Ready,

    /// <summary>It is not over yet.</summary>
    Running,

    /// <summary>A month before it is open.</summary>
    Waiting,

    /// <summary>Its documents are not locked yet: something could still be added.</summary>
    NotLocked,

    /// <summary>Something of it is not booked.</summary>
    Unposted,
}

/// <summary>A month of the books.</summary>
public sealed record PeriodDto
{
    public int Year { get; init; }

    public int Month { get; init; }

    public DateOnly From { get; init; }

    public DateOnly To { get; init; }

    public BooksPeriodState State { get; init; }

    /// <summary>How many entries it has.</summary>
    public int Entries { get; init; }

    /// <summary>How much of it is not booked.</summary>
    public int Unposted { get; init; }

    /// <summary>When it was closed (UTC).</summary>
    public DateTime? ClosedAt { get; init; }

    public string? ClosedBy { get; init; }
}

// ----------------------------------------------------------------------------------------------------------------- reports

/// <summary>An account in the list of balances.</summary>
public sealed record AccountBalanceDto
{
    /// <summary>The account; null for the result of the years before.</summary>
    public Guid? AccountId { get; init; }

    public string Number { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public LedgerAccountType Type { get; init; }

    /// <summary>The balance before the first day, above zero on the debit side. Revenue and expenses start every fiscal year at zero.</summary>
    public decimal Opening { get; init; }

    public decimal Debit { get; init; }

    public decimal Credit { get; init; }

    /// <summary>The balance after the last day, above zero on the debit side.</summary>
    public decimal Closing { get; init; }
}

/// <summary>The balances of a time. Over all accounts opening and closing come to zero, and debit is credit.</summary>
public sealed record BalancesDto(DateOnly From, DateOnly To, IReadOnlyList<AccountBalanceDto> Accounts, decimal Debit, decimal Credit);

/// <summary>A line of the sheet of an account.</summary>
public sealed record LedgerLineDto
{
    public required Guid EntryId { get; init; }

    public string EntryNumber { get; init; } = string.Empty;

    public DateOnly Date { get; init; }

    public string Text { get; init; } = string.Empty;

    public string? ReferenceLabel { get; init; }

    public decimal Debit { get; init; }

    public decimal Credit { get; init; }

    /// <summary>The balance after it, above zero on the debit side.</summary>
    public decimal Balance { get; init; }
}

/// <summary>The sheet of an account.</summary>
public sealed record LedgerDto
{
    public required LedgerAccountDto Account { get; init; }

    public DateOnly From { get; init; }

    public DateOnly To { get; init; }

    /// <summary>The balance before the first day, above zero on the debit side.</summary>
    public decimal Opening { get; init; }

    public decimal Debit { get; init; }

    public decimal Credit { get; init; }

    public decimal Closing { get; init; }

    /// <summary>How many lines there are.</summary>
    public int Count { get; init; }

    /// <summary>The first of them; the file has all.</summary>
    public IReadOnlyList<LedgerLineDto> Lines { get; init; } = [];
}

/// <summary>A tax case and rate in the VAT of a time.</summary>
public sealed record VatLineDto
{
    /// <summary><see cref="LedgerTaxRole.SaleTax"/> for what is owed, <see cref="LedgerTaxRole.PurchaseTax"/> for what is taken off.</summary>
    public LedgerTaxRole Role { get; init; }

    public string TaxCase { get; init; } = string.Empty;

    public decimal? Percent { get; init; }

    public string Label { get; init; } = string.Empty;

    /// <summary>Whether it belongs into the return of the one-stop shop (OSS) and so is in no sum but <see cref="VatReportDto.OssTax"/>.</summary>
    public bool IsOss { get; init; }

    /// <summary>What the tax is on; null when the books cannot say it (a tax that was booked by hand).</summary>
    public decimal? Base { get; init; }

    public decimal Tax { get; init; }
}

/// <summary>The VAT of a time as the journal has it, by the day the tax counts. It is no return: that comes from the documents (S-01).</summary>
public sealed record VatReportDto
{
    public DateOnly From { get; init; }

    public DateOnly To { get; init; }

    public IReadOnlyList<VatLineDto> Lines { get; init; } = [];

    /// <summary>The tax that is owed at home.</summary>
    public decimal SaleTax { get; init; }

    /// <summary>The tax that is taken off.</summary>
    public decimal InputTax { get; init; }

    /// <summary>What is to be paid; below zero what comes back.</summary>
    public decimal Payable { get; init; }

    /// <summary>The tax of other EU countries, which goes through the one-stop shop: a return of its own.</summary>
    public decimal OssTax { get; init; }

    /// <summary>Whether there are sales under the margin scheme, whose tax is not in the figures.</summary>
    public bool HasMargin { get; init; }

    /// <summary>How much whose tax counts in the time is not booked.</summary>
    public int Unposted { get; init; }
}

/// <summary>An account in the result.</summary>
/// <param name="AccountId">The account.</param>
/// <param name="Number">Its number.</param>
/// <param name="Name">Its name.</param>
/// <param name="Type">Revenue or expense.</param>
/// <param name="Amount">What it adds to its side.</param>
public sealed record ResultLineDto(Guid AccountId, string Number, string Name, LedgerAccountType Type, decimal Amount);

/// <summary>Revenue less expenses of a time.</summary>
public sealed record ResultDto(DateOnly From, DateOnly To, IReadOnlyList<ResultLineDto> Lines, decimal Revenue, decimal Expense, decimal Result);
