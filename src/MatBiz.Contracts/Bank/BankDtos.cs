using System.Text.Json.Serialization;

namespace MatBiz.Contracts.Bank;

/// <summary>Where a movement of a bank account stands.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BankTransactionState>))]
public enum BankTransactionState
{
    /// <summary>Nothing or only a part of it is assigned.</summary>
    Open,

    /// <summary>Every cent of it is assigned.</summary>
    Matched,

    /// <summary>It belongs to no invoice (rent, wages, a transfer between accounts); a note says why.</summary>
    Ignored,
}

/// <summary>The kind of a statement file.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BankStatementFormat>))]
public enum BankStatementFormat
{
    /// <summary>A table as text.</summary>
    Csv,

    /// <summary>ISO 20022 (camt.052, camt.053, camt.054).</summary>
    Camt,

    /// <summary>SWIFT MT940.</summary>
    Mt940,
}

/// <summary>What a movement can pay.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BankItemKind>))]
public enum BankItemKind
{
    /// <summary>An invoice to a customer: money comes in.</summary>
    Invoice,

    /// <summary>An invoice of a supplier (money goes out), or a credit note of one that pays it back (money comes in).</summary>
    Incoming,
}

/// <summary>A bank account whose movements are read (the accounts printed on documents are those of the company).</summary>
public sealed record StatementAccountDto
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    /// <summary>The IBAN without spaces; null until it is known.</summary>
    public string? Iban { get; init; }

    public string? Bic { get; init; }

    public string? BankName { get; init; }

    public required string Currency { get; init; }

    /// <summary>The last closing balance a file named; null for none.</summary>
    public decimal? Balance { get; init; }

    /// <summary>The day of the balance.</summary>
    public DateOnly? BalanceDate { get; init; }

    /// <summary>Whether movements are still read for it.</summary>
    public bool IsActive { get; init; }

    /// <summary>How many of its movements are open.</summary>
    public int OpenCount { get; init; }

    /// <summary>The day of its newest movement; null for none.</summary>
    public DateOnly? LastBooking { get; init; }

    public long Revision { get; init; }
}

/// <summary>A bank account to create or change.</summary>
public sealed record StatementAccountInput
{
    /// <summary>The id a client chose for a new account, so that a call that comes twice creates one; null for a new one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The name (at most 200 characters).</summary>
    public string? Name { get; init; }

    /// <summary>The IBAN; once per company. Empty: the first file that names one sets it.</summary>
    public string? Iban { get; init; }

    public string? Bic { get; init; }

    public string? BankName { get; init; }

    /// <summary>The currency; null for that of the company. Fixed as soon as the account has movements.</summary>
    public string? Currency { get; init; }

    public bool IsActive { get; init; } = true;
}

/// <summary>Which column of a CSV file holds what: the place of the column, from 0; null for none.</summary>
public sealed record CsvMappingDto
{
    /// <summary>The day of the booking.</summary>
    public int? BookingDate { get; init; }

    public int? ValueDate { get; init; }

    /// <summary>One column with a signed amount …</summary>
    public int? Amount { get; init; }

    /// <summary>… or two: money out …</summary>
    public int? Debit { get; init; }

    /// <summary>… and money in.</summary>
    public int? Credit { get; init; }

    /// <summary>A column that says debit or credit for the amount.</summary>
    public int? DebitCreditMark { get; init; }

    /// <summary>The counterparty; the payer when <c>payee</c> has a column of its own.</summary>
    public int? Name { get; init; }

    /// <summary>Who was paid, when the file names both sides in two columns: it is the counterparty of money that goes out.</summary>
    public int? Payee { get; init; }

    /// <summary>The account of the counterparty.</summary>
    public int? Iban { get; init; }

    /// <summary>The purpose: several columns are joined.</summary>
    public IReadOnlyList<int> Purpose { get; init; } = [];

    public int? Currency { get; init; }

    /// <summary>The id the bank gives a booking.</summary>
    public int? Reference { get; init; }

    /// <summary>A column that says whether a booking is final.</summary>
    public int? Status { get; init; }

    /// <summary>Turn every amount around (a credit card statement that writes charges without a sign).</summary>
    public bool InvertSign { get; init; }
}

/// <summary>What a file has against it: a code for programs and a sentence for people.</summary>
/// <param name="Code">The code (<c>missing_columns</c>, <c>bad_date</c>, <c>bad_amount</c>, <c>no_account</c>, <c>unreadable</c>, <c>too_large</c>, <c>too_many_lines</c>, <c>no_lines</c>, <c>wrong_account</c>, <c>several_accounts</c>, <c>wrong_currency</c>).</param>
/// <param name="Text">The sentence in the language of the one who asks.</param>
public sealed record StatementProblemDto(string Code, string Text);

/// <summary>A booking of a file that is not taken over yet.</summary>
/// <param name="BookingDate">The day.</param>
/// <param name="ValueDate">The value date.</param>
/// <param name="Amount">Signed: money that came in is positive.</param>
/// <param name="Currency">The currency.</param>
/// <param name="CounterpartyName">The counterparty.</param>
/// <param name="CounterpartyIban">Its account.</param>
/// <param name="Purpose">The purpose.</param>
/// <param name="IsDuplicate">The account has it already.</param>
public sealed record StatementLineDto(
    DateOnly BookingDate,
    DateOnly? ValueDate,
    decimal Amount,
    string Currency,
    string? CounterpartyName,
    string? CounterpartyIban,
    string? Purpose,
    bool IsDuplicate);

/// <summary>What a file would bring: nothing is stored yet but the file itself, for an hour.</summary>
public sealed record StatementPreviewDto
{
    /// <summary>The name of the file kept for the second step; null when nothing can be taken over.</summary>
    public string? Token { get; init; }

    public string? FileName { get; init; }

    public BankStatementFormat Format { get; init; }

    /// <summary>The headers of a CSV file; empty for the other formats.</summary>
    public IReadOnlyList<string> Headers { get; init; } = [];

    /// <summary>The columns that were used; null for the other formats.</summary>
    public CsvMappingDto? Mapping { get; init; }

    /// <summary>The first bookings.</summary>
    public IReadOnlyList<StatementLineDto> Lines { get; init; } = [];

    /// <summary>How many bookings the file has.</summary>
    public int Total { get; init; }

    /// <summary>How many the account does not have yet.</summary>
    public int Added { get; init; }

    /// <summary>How many it has already.</summary>
    public int Duplicates { get; init; }

    /// <summary>How many of the new ones may be there already from another file: same day, same amount, written differently, or the same batch in one sum or in its parts.</summary>
    public int Similar { get; init; }

    /// <summary>The account the file names; null for none.</summary>
    public string? Iban { get; init; }

    public decimal? Balance { get; init; }

    public DateOnly? BalanceDate { get; init; }

    public IReadOnlyList<StatementProblemDto> Problems { get; init; } = [];

    /// <summary>Whether it can be taken over as it is.</summary>
    public bool CanImport { get; init; }
}

/// <summary>A file that was taken over.</summary>
public sealed record StatementImportDto
{
    public required Guid Id { get; init; }

    public Guid AccountId { get; init; }

    public BankStatementFormat Source { get; init; }

    public string? FileName { get; init; }

    /// <summary>The stored file.</summary>
    public Guid? FileId { get; init; }

    /// <summary>When it was taken over (UTC).</summary>
    public DateTime ImportDate { get; init; }

    /// <summary>The bookings of the file.</summary>
    public int Total { get; init; }

    /// <summary>The new ones.</summary>
    public int Added { get; init; }

    /// <summary>The ones the account had already.</summary>
    public int Duplicates { get; init; }

    /// <summary>The ones that were assigned by themselves.</summary>
    public int Matched { get; init; }
}

/// <summary>A movement of a bank account. It is never changed or deleted; only what it was assigned to changes.</summary>
public sealed record BankTransactionDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    public required Guid AccountId { get; init; }

    public string? AccountName { get; init; }

    public DateOnly BookingDate { get; init; }

    public DateOnly? ValueDate { get; init; }

    /// <summary>Signed: money that came in is positive.</summary>
    public decimal Amount { get; init; }

    public required string Currency { get; init; }

    public string? CounterpartyName { get; init; }

    public string? CounterpartyIban { get; init; }

    public string? Purpose { get; init; }

    public string? EndToEndId { get; init; }

    public BankTransactionState State { get; init; }

    /// <summary>What of it is assigned (without a sign).</summary>
    public decimal Assigned { get; init; }

    /// <summary>What of it is not assigned yet (without a sign).</summary>
    public decimal Rest { get; init; }

    /// <summary>
    /// It is open, and another file brought a movement of the same day and amount, or the same batch in one sum or in its parts: perhaps the same money. It is never assigned without a person.
    /// </summary>
    public bool MaybeDuplicate { get; init; }

    /// <summary>MatBiz assigned it, no person.</summary>
    public bool MatchedAutomatically { get; init; }

    /// <summary>The points of the match when it was assigned from a suggestion.</summary>
    public int? MatchScore { get; init; }

    /// <summary>Why it is ignored.</summary>
    public string? Note { get; init; }

    /// <summary>What it paid, the newest first; also what was taken back.</summary>
    public IReadOnlyList<BankAllocationDto> Allocations { get; init; } = [];
}

/// <summary>What a movement paid.</summary>
public sealed record BankAllocationDto
{
    public required Guid Id { get; init; }

    public BankItemKind Kind { get; init; }

    /// <summary>The invoice; null without the right to see it.</summary>
    public Guid? DocumentId { get; init; }

    /// <summary>Its number; null without the right to see it.</summary>
    public string? DocumentNumber { get; init; }

    /// <summary>What of the movement went to it.</summary>
    public decimal Amount { get; init; }

    /// <summary>The cash discount that settled the rest of the invoice.</summary>
    public decimal Discount { get; init; }

    /// <summary>What of the movement stays as a credit of the customer.</summary>
    public decimal Credit { get; init; }

    /// <summary>The booking at the invoice; null while it is under way.</summary>
    public Guid? PaymentId { get; init; }

    /// <summary>It was taken back: it counts no longer.</summary>
    public bool TakenBack { get; init; }
}

/// <summary>Why a suggestion is one.</summary>
/// <param name="Code">The code (<c>number</c>, <c>exact_amount</c>, <c>only_item_with_amount</c>, <c>cash_discount</c>, <c>partner_iban</c>, <c>partner_name</c>, <c>paid_before_document</c>, <c>other_number</c>).</param>
/// <param name="Text">The words for people.</param>
public sealed record BankMatchReasonDto(string Code, string Text);

/// <summary>An open item a movement could pay.</summary>
public sealed record BankMatchDto
{
    /// <summary>The open item: what an assignment names.</summary>
    public required Guid ItemId { get; init; }

    public BankItemKind Kind { get; init; }

    public required Guid DocumentId { get; init; }

    public string? DocumentNumber { get; init; }

    /// <summary>The number of the supplier; null for own invoices.</summary>
    public string? ExternalNumber { get; init; }

    /// <summary>The customer or the supplier; null without the right to see it.</summary>
    public string? PartnerName { get; init; }

    public DateOnly DocumentDate { get; init; }

    public DateOnly? DueDate { get; init; }

    public required string Currency { get; init; }

    /// <summary>What is open of it (without a sign).</summary>
    public decimal Open { get; init; }

    /// <summary>The cash discount it allows on the day of the movement; zero for none.</summary>
    public decimal DiscountAllowed { get; init; }

    /// <summary>The points; zero for an item that is only listed.</summary>
    public int Score { get; init; }

    public IReadOnlyList<BankMatchReasonDto> Reasons { get; init; } = [];

    /// <summary>The movement settles it and nothing is left over.</summary>
    public bool AmountFits { get; init; }

    /// <summary>Whether it can be paid with this movement: another currency cannot.</summary>
    public bool CanAssign { get; init; }

    /// <summary>What of the movement would go to it.</summary>
    public decimal SuggestedAmount { get; init; }

    /// <summary>The cash discount that would settle the rest of it: to be confirmed by a person.</summary>
    public decimal SuggestedDiscount { get; init; }
}

/// <summary>What of a movement goes to one open item.</summary>
public sealed record BankAllocationInput
{
    /// <summary>The id a client chose, so that a call that comes twice assigns once (<c>id_taken</c> when it was taken back); null for a new one.</summary>
    public Guid? Id { get; init; }

    public BankItemKind Kind { get; init; }

    /// <summary>The open item (<see cref="BankMatchDto.ItemId"/>).</summary>
    public Guid ItemId { get; init; }

    /// <summary>The money: above zero, at most what is open of the item.</summary>
    public decimal Amount { get; init; }

    /// <summary>The cash discount that settles the rest of the item: only within its period and only when nothing stays open.</summary>
    public decimal Discount { get; init; }

    /// <summary>Money the customer paid too much: it stays as a credit at the payment. Only for invoices to customers.</summary>
    public decimal Credit { get; init; }
}

/// <summary>What automatic matching did.</summary>
/// <param name="Checked">The movements it looked at.</param>
/// <param name="Matched">The ones it assigned.</param>
public sealed record AutoMatchDto(int Checked, int Matched);

/// <summary>Bodies of the API of the module.</summary>
/// <param name="Allocations">What of the movement goes where.</param>
public sealed record BankAssignInput(IReadOnlyList<BankAllocationInput> Allocations);

/// <summary>Takes assignments of a movement back.</summary>
/// <param name="AllocationId">One of them; null for all.</param>
/// <param name="Reason">Why; null for the usual words.</param>
public sealed record BankUnassignInput(Guid? AllocationId = null, string? Reason = null);

/// <summary>Sets a movement aside.</summary>
/// <param name="Note">Why it belongs to no invoice.</param>
public sealed record BankIgnoreInput(string? Note);

/// <summary>Starts automatic matching.</summary>
/// <param name="AccountId">Only this account; null for all.</param>
public sealed record AutoMatchInput(Guid? AccountId = null);

/// <summary>The second step of an import: the file of the preview, with the columns a person confirmed.</summary>
/// <param name="Token">The name of the preview.</param>
/// <param name="Mapping">The columns of a CSV file; null for those of the preview.</param>
public sealed record StatementImportInput(string? Token, CsvMappingDto? Mapping = null);
