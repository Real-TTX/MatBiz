using System.Text.Json.Serialization;
using MatBiz.Contracts.Lists;
using MatBiz.Domain.Tax.Reporting;

namespace MatBiz.Contracts.Tax;

/// <summary>Where a VAT return stands. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<VatReturnState>))]
public enum VatReturnState
{
    /// <summary>Nothing is kept yet: the figures are those of now.</summary>
    Draft,

    /// <summary>Finalized: the figures stay as they are.</summary>
    Final,

    /// <summary>Finalized, and somebody noted that the tax office has it.</summary>
    Submitted,
}

/// <summary>
/// The VAT return of a period. A draft has the figures of now; a finalized one those it was finalized with, and <see cref="Difference"/> when documents changed them since. In a country
/// MatBiz has no form of it is a list per tax case and rate (<see cref="IsOfficial"/> false), which cannot be finalized.
/// </summary>
public sealed record VatReturnDto
{
    /// <summary>The period, <c>2026-11</c> or <c>2026-Q4</c>.</summary>
    public required string Period { get; init; }

    /// <summary>The first day.</summary>
    public DateOnly From { get; init; }

    /// <summary>The last day.</summary>
    public DateOnly To { get; init; }

    /// <summary>The country of the company as ISO code.</summary>
    public required string Country { get; init; }

    public required string Currency { get; init; }

    /// <summary>Whether the fields are those of the form of a tax office.</summary>
    public bool IsOfficial { get; init; }

    /// <summary>The year of the form; null without one.</summary>
    public int? FormYear { get; init; }

    public VatReturnState State { get; init; }

    /// <summary>The return that was kept; null for a draft.</summary>
    public Guid? ReturnId { get; init; }

    /// <summary>0 for the first return of the period, then the number of the correction.</summary>
    public int Sequence { get; init; }

    /// <summary>When it was finalized (UTC).</summary>
    public DateTime? FinalizedAt { get; init; }

    /// <summary>The day it was given to the tax office, as somebody noted it.</summary>
    public DateOnly? SubmittedDate { get; init; }

    /// <summary>The reference of the tax office, as somebody noted it.</summary>
    public string? Reference { get; init; }

    /// <summary>The day it is due.</summary>
    public DateOnly DueDate { get; init; }

    /// <summary>The groups in the order of the form.</summary>
    public IReadOnlyList<VatGroupDto> Groups { get; init; } = [];

    /// <summary>Every field in the order of the form.</summary>
    public IReadOnlyList<VatFieldDto> Fields { get; init; } = [];

    /// <summary>The tax the company owes.</summary>
    public decimal OutputTax { get; init; }

    /// <summary>The tax it takes off.</summary>
    public decimal InputTax { get; init; }

    /// <summary>What it pays (<see cref="OutputTax"/> less <see cref="InputTax"/>); negative when it gets money back.</summary>
    public decimal Payable { get; init; }

    /// <summary>The number of the amount to pay on the form (<c>83</c>); null without one.</summary>
    public string? PayableNumber { get; init; }

    /// <summary>How many documents have a date in the period now, whether a field has them or not.</summary>
    public int Documents { get; init; }

    /// <summary>What changed since it was finalized; null for a draft and when the figures are the same.</summary>
    public VatDifferenceDto? Difference { get; init; }

    /// <summary>What the figures leave out.</summary>
    public IReadOnlyList<TaxNoticeDto> Notices { get; init; } = [];

    /// <summary>The mark of the figures of now: send it with <see cref="VatFinalizeInput.Stamp"/>, so nobody finalizes others than one saw.</summary>
    public required string Stamp { get; init; }
}

/// <summary>A group of fields.</summary>
/// <param name="Key">Its key.</param>
/// <param name="Label">Its heading.</param>
/// <param name="Side">The sum its tax belongs to.</param>
public sealed record VatGroupDto(string Key, string Label, VatFieldSide Side);

/// <summary>A field of the VAT return with its figure.</summary>
/// <param name="Key">Its key: the number, or case and rate without a form.</param>
/// <param name="Number">The number on the form; null without one.</param>
/// <param name="Group">The key of its group.</param>
/// <param name="Label">Its name.</param>
/// <param name="Content">What it shows.</param>
/// <param name="Documents">How many documents it is made of.</param>
/// <param name="Base">The base.</param>
/// <param name="Tax">The tax.</param>
public sealed record VatFieldDto(string Key, string? Number, string Group, string Label, VatFieldContent Content, int Documents, decimal Base, decimal Tax);

/// <summary>What the figures of now have more or less than the finalized return.</summary>
/// <param name="Fields">The fields that changed; their amounts are the change.</param>
/// <param name="OutputTax">The change of the tax owed.</param>
/// <param name="InputTax">The change of the tax taken off.</param>
/// <param name="Payable">The change of the amount to pay.</param>
public sealed record VatDifferenceDto(IReadOnlyList<VatFieldDto> Fields, decimal OutputTax, decimal InputTax, decimal Payable);

/// <summary>Something the figures leave out.</summary>
/// <param name="Code">What it is (<see cref="TaxNoticeCodes"/>).</param>
/// <param name="Text">One sentence in the language of the reader.</param>
/// <param name="Count">How many documents it is about; 0 when it is about none.</param>
public sealed record TaxNoticeDto(string Code, string Text, int Count)
{
    /// <summary>The page where one can do something about it; null for none, or for somebody who may not open it.</summary>
    public string? Href { get; init; }
}

/// <summary>The codes of <see cref="TaxNoticeDto"/>.</summary>
public static class TaxNoticeCodes
{
    /// <summary>MatBiz has no form for the country: the figures stand per tax case.</summary>
    public const string NoForm = "no_form";

    /// <summary>The margin of sales under the margin scheme (section 25a UStG) is not known: its tax is missing.</summary>
    public const string Margin = "margin";

    /// <summary>There are sales under the margin scheme and the module used is off: the tax in every margin is missing.</summary>
    public const string UsedOff = "used_off";

    /// <summary>Documents in another currency are in no field.</summary>
    public const string Currency = "currency";

    /// <summary>Documents whose tax case or rate has no field are in no field.</summary>
    public const string Unassigned = "unassigned";

    /// <summary>Written off receivables did not lower the tax.</summary>
    public const string WriteOff = "write_off";

    /// <summary>A write-off of an earlier period was taken back: it did not lower the tax, so nothing changes.</summary>
    public const string WriteOffTakenBack = "write_off_taken_back";

    /// <summary>The module purchasing is off: input tax is missing.</summary>
    public const string PurchasingOff = "purchasing_off";

    /// <summary>The module payments is off: cash discount of customers is missing.</summary>
    public const string PaymentsOff = "payments_off";

    /// <summary>What was never a document is missing.</summary>
    public const string OnlyDocuments = "only_documents";
}

/// <summary>
/// What a document adds to a field. Under the margin scheme it is the margin without its tax and the tax in it. With the price on the invoice that tells what the piece had cost, so for somebody
/// without <c>used.margin</c> all of them are one row per rate (<c>Summed</c>).
/// </summary>
public sealed record VatEntryDto
{
    /// <summary>How many documents the row stands for when they are not shown one by one; null for the row of one document.</summary>
    public int? Summed { get; init; }

    /// <summary>The document; for a cash discount the invoice it was taken of; empty for a row that stands for several.</summary>
    public required Guid DocumentId { get; init; }

    public string? DocumentType { get; init; }

    /// <summary>Its number; null for somebody who may neither read it nor make the returns.</summary>
    public string? DocumentNumber { get; init; }

    /// <summary>What the amount comes from.</summary>
    public TaxEntrySource Source { get; init; }

    /// <summary>The day that puts it into the period: of the supply, the arrival, the credit note or the payment.</summary>
    public DateOnly Date { get; init; }

    /// <summary>The customer or the supplier; null like the number.</summary>
    public string? Partner { get; init; }

    /// <summary>The key of the tax case.</summary>
    public required string TaxCase { get; init; }

    /// <summary>Its name.</summary>
    public required string TaxCaseName { get; init; }

    public decimal Percent { get; init; }

    /// <summary>What it adds to the base of the field.</summary>
    public decimal Base { get; init; }

    /// <summary>What it adds to the tax of the field.</summary>
    public decimal Tax { get; init; }

    /// <summary>The page of the document; null for somebody who may not read it.</summary>
    public string? Href { get; init; }
}

/// <summary>The documents a field is made of; over all pages they add up to its figure.</summary>
/// <param name="Period">The period.</param>
/// <param name="Field">The field with its figure.</param>
/// <param name="Documents">A page of them, the oldest first; what stands for several (<c>Summed</c>) before them.</param>
public sealed record VatDocumentsDto(string Period, VatFieldDto Field, PageResult<VatEntryDto> Documents);

/// <summary>A VAT return that was kept (<c>GET vat-returns</c>).</summary>
public sealed record VatReturnListDto
{
    public required Guid Id { get; init; }

    /// <summary>The period, <c>2026-11</c> or <c>2026-Q4</c>.</summary>
    public required string Period { get; init; }

    /// <summary>0 for the first return of the period, then the number of the correction.</summary>
    public int Sequence { get; init; }

    public VatReturnState State { get; init; }

    public required string Currency { get; init; }

    public decimal OutputTax { get; init; }

    public decimal InputTax { get; init; }

    public decimal Payable { get; init; }

    public DateTime FinalizedAt { get; init; }

    public DateOnly? SubmittedDate { get; init; }

    public string? Reference { get; init; }
}

/// <summary>Finalizing a VAT return (<c>POST vat-returns/{period}/finalize</c>).</summary>
/// <param name="Stamp"><see cref="VatReturnDto.Stamp"/> of the figures one saw; others are refused (<c>figures_changed</c>). Null takes those of now.</param>
/// <param name="AcceptOpen">Finalize although the check found something (<c>check_open</c> otherwise).</param>
public sealed record VatFinalizeInput(string? Stamp = null, bool AcceptOpen = false);

/// <summary>Noting that the tax office has a return (<c>POST vat-returns/{id}/submitted</c>).</summary>
/// <param name="Date">The day it went there, not after today.</param>
/// <param name="Reference">The reference of the tax office (at most 100 characters); null for none.</param>
public sealed record VatSubmittedInput(DateOnly Date, string? Reference = null);

/// <summary>What the check of a period found.</summary>
/// <param name="Period">The period.</param>
/// <param name="Passed">Whether every point is fine.</param>
/// <param name="Points">The points in the order of the page.</param>
public sealed record TaxCheckDto(string Period, bool Passed, IReadOnlyList<TaxCheckPointDto> Points);

/// <summary>A point of the check.</summary>
/// <param name="Code">What was checked (<see cref="TaxCheckCodes"/>).</param>
/// <param name="Passed">Whether it is fine.</param>
/// <param name="Title">The result in one short sentence.</param>
/// <param name="Count">How many things were found.</param>
/// <param name="Items">The first of them (at most 20).</param>
public sealed record TaxCheckPointDto(string Code, bool Passed, string Title, int Count, IReadOnlyList<TaxCheckItemDto> Items);

/// <summary>Something the check found.</summary>
/// <param name="Text">What it is: a number, a gap, a customer.</param>
/// <param name="Href">The page of the document; null for none, or for somebody who may not read it.</param>
public sealed record TaxCheckItemDto(string Text, string? Href);

/// <summary>The codes of <see cref="TaxCheckPointDto"/>.</summary>
public static class TaxCheckCodes
{
    /// <summary>The numbers of the period have no gap.</summary>
    public const string Numbers = "numbers";

    /// <summary>Every document of the period still is what it was at its issue, and the numbers were given in that order (S-03).</summary>
    public const string Hashes = "hashes";

    /// <summary>Every document has a tax case with a field.</summary>
    public const string Cases = "cases";

    /// <summary>No draft is dated in the period.</summary>
    public const string Drafts = "drafts";

    /// <summary>The VAT IDs of trade within the EU are written like one.</summary>
    public const string VatIds = "vat_ids";

    /// <summary>No document is missing because of its currency or an unknown margin.</summary>
    public const string Complete = "complete";

    /// <summary>No invoice was written off: whether that lowers the tax a person decides.</summary>
    public const string WriteOff = "write_off";
}
