using System.Text.Json;
using System.Text.Json.Serialization;
using MatBiz.Contracts.Lists;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;

namespace MatBiz.Contracts.Documents;

/// <summary>How a field of a document type (<c>Fields</c>, <c>LineFields</c>) is entered and stored in its JSON. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DocumentFieldType>))]
public enum DocumentFieldType
{
    /// <summary>A text (a JSON string).</summary>
    Text,

    /// <summary>A number (a JSON number).</summary>
    Number,

    /// <summary>A date (a JSON string <c>yyyy-MM-dd</c>).</summary>
    Date,

    /// <summary>Yes or no (a JSON boolean).</summary>
    Bool,
}

/// <summary>
/// The partner of a document as a snapshot (V-04): what the contact was when the document was written. The document core never reads the
/// contacts module; the page or the module that writes the document fills it (V-05 from <c>IContactReader</c>).
/// </summary>
public sealed record DocumentPartyDto
{
    /// <summary>The number of the contact (<c>K-00042</c>).</summary>
    public string? Number { get; init; }

    /// <summary>The name (a company or a person).</summary>
    public string? Name { get; init; }

    /// <summary>A second line of the name.</summary>
    public string? NameLine2 { get; init; }

    /// <summary>The person to contact at the partner.</summary>
    public string? ContactPerson { get; init; }

    public string? Email { get; init; }

    /// <summary>The country as ISO code (<c>DE</c>); the tax engine reads it. Empty counts as the country of the company.</summary>
    public string? Country { get; init; }

    /// <summary>A business (not a consumer).</summary>
    public bool IsBusiness { get; init; }

    /// <summary>The VAT id.</summary>
    public string? VatId { get; init; }

    /// <summary>The tax number.</summary>
    public string? TaxNumber { get; init; }

    /// <summary>The buyer reference of the e-invoice (Leitweg-ID).</summary>
    public string? BuyerReference { get; init; }

    /// <summary>Where invoices go by mail.</summary>
    public string? InvoiceEmail { get; init; }

    /// <summary>The language of the partner's documents (<c>de</c>, <c>en</c>).</summary>
    public string? Language { get; init; }
}

/// <summary>An address of a document as a snapshot (billing or shipping).</summary>
public sealed record DocumentAddressDto
{
    public string? Name { get; init; }

    public string? NameLine2 { get; init; }

    public string? ContactPerson { get; init; }

    public string? Street { get; init; }

    public string? Street2 { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    /// <summary>The country as ISO code.</summary>
    public string? Country { get; init; }
}

/// <summary>The company as it was when the document was issued (the seller, or on the input side the buyer): set at issue, never after.</summary>
public sealed record DocumentSellerDto
{
    public string? Name { get; init; }

    public string? NameLine2 { get; init; }

    public string? Manager { get; init; }

    public string? Street { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    public string? Country { get; init; }

    public string? Email { get; init; }

    public string? Phone { get; init; }

    public string? Website { get; init; }

    public string? ContactName { get; init; }

    public string? ContactPhone { get; init; }

    public string? ContactEmail { get; init; }

    public string? TaxNumber { get; init; }

    public string? VatId { get; init; }

    public string? Register { get; init; }

    /// <summary>A small business (section 19 UStG).</summary>
    public bool SmallBusiness { get; init; }

    /// <summary>The bank of the default account.</summary>
    public string? BankName { get; init; }

    public string? Iban { get; init; }

    public string? Bic { get; init; }

    public string? AccountHolder { get; init; }
}

/// <summary>A line of a document as a page or a client sends it.</summary>
public sealed record DocumentLineInput
{
    /// <summary>The identity of the line: an existing line keeps it, a new one may bring one (a uuid) or gets one.</summary>
    public Guid? Id { get; init; }

    /// <summary>An item or service, or a line of text (no amount).</summary>
    public DocumentLineKind Kind { get; init; } = DocumentLineKind.Item;

    /// <summary>The item (its id in the module <c>items</c>), as a value: the core never reads the item.</summary>
    public Guid? ItemId { get; init; }

    public string? ItemNumber { get; init; }

    /// <summary>The text of the line (required for an item line).</summary>
    public string? Name { get; init; }

    public string? Description { get; init; }

    /// <summary>The quantity (three places).</summary>
    public decimal Quantity { get; init; }

    public string? Unit { get; init; }

    /// <summary>The price of one unit (four places), net or gross as the document's price mode.</summary>
    public decimal UnitPrice { get; init; }

    /// <summary>The discount of the line in percent (0 to 100).</summary>
    public decimal DiscountPercent { get; init; }

    /// <summary>
    /// The amount the partner wrote for the line on its own paper (W-04; only a type with <c>IsReceived</c> has one): it counts instead of quantity times
    /// price, which may round another way. Sent back unchanged with another quantity, price or discount it is dropped. Null: the amount is worked out.
    /// </summary>
    public decimal? StatedAmount { get; init; }

    /// <summary>The tax case of the line; null takes the case of the document.</summary>
    public string? TaxCase { get; init; }

    /// <summary>The rate class (<c>standard</c>, <c>reduced</c> …); null takes <c>standard</c>.</summary>
    public string? RateClass { get; init; }

    /// <summary>The line of a predecessor this line took its quantity from; set by the core when a successor is made.</summary>
    public Guid? SourceLineId { get; init; }

    /// <summary>The fields of the document type's lines (<c>LineFields</c>), by key.</summary>
    public IReadOnlyDictionary<string, JsonElement>? Fields { get; init; }

    /// <summary>The data of the extensions of lines (K-13), by the id of the extension.</summary>
    public IReadOnlyDictionary<string, JsonElement>? Extensions { get; init; }

    /// <summary>
    /// Where the price came from (V-05): the item, a tier or group price, the label of a price source; a hint of the editor, not stored. The editor
    /// keeps the price of a line with a source up to date with quantity, contact, date and price mode; null is a price typed by hand.
    /// </summary>
    public string? PriceSource { get; init; }

    /// <summary>The item has no price and no source gave one (V-05): <see cref="UnitPrice"/> is 0 only because a number is needed; ask for one. Not stored.</summary>
    public bool PriceMissing { get; init; }
}

/// <summary>What a page or a client sends to create, change or calculate a document: the whole document, always.</summary>
public sealed record DocumentInput
{
    /// <summary>The id the client chose for a new document (a uuid); null lets the server choose.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision the client saw (for <c>PUT</c> and <c>DELETE</c>).</summary>
    public long? Revision { get; init; }

    /// <summary>The date of the document; null is today.</summary>
    public DateOnly? DocumentDate { get; init; }

    /// <summary>The date (or first day) of supply: the tax rate follows it; null takes the date of the document.</summary>
    public DateOnly? SupplyDate { get; init; }

    public DateOnly? SupplyDateTo { get; init; }

    /// <summary>The due date; null is the document date plus the days of the payment term.</summary>
    public DateOnly? DueDate { get; init; }

    /// <summary>Until when a quote holds.</summary>
    public DateOnly? ValidUntil { get; init; }

    /// <summary>The contact (its id in the module <c>contacts</c>), as a value.</summary>
    public Guid? ContactId { get; init; }

    public DocumentPartyDto? Contact { get; init; }

    public DocumentAddressDto? BillingAddress { get; init; }

    public DocumentAddressDto? ShippingAddress { get; init; }

    /// <summary>ISO 4217; null takes the currency of the company.</summary>
    public string? Currency { get; init; }

    public PriceMode PriceMode { get; init; } = PriceMode.Net;

    /// <summary>The tax case of the document; null lets the engine suggest one.</summary>
    public string? TaxCase { get; init; }

    /// <summary>The reason of an exemption (required by some cases).</summary>
    public string? ExemptionReason { get; init; }

    /// <summary>
    /// The e-invoice written at the issue (V-08); null is <see cref="EInvoiceFormat.None"/>, for an invoice what its buyer takes (V-09). Only a type with
    /// <c>SupportsEInvoice</c> takes another.
    /// </summary>
    public EInvoiceFormat? EInvoiceFormat { get; init; }

    /// <summary>
    /// The buyer reference of the e-invoice (Leitweg-ID, at most 100 characters); null takes the one of the contact (<see cref="DocumentPartyDto.BuyerReference"/>).
    /// Sent back unchanged with another contact, the previous contact's reference follows the new contact; one typed by hand stays.
    /// </summary>
    public string? BuyerReference { get; init; }

    /// <summary>The discount of the document in percent; only one of percent and amount.</summary>
    public decimal? DiscountPercent { get; init; }

    /// <summary>The discount of the document as an amount (in the price mode).</summary>
    public decimal? DiscountAmount { get; init; }

    public string? DiscountLabel { get; init; }

    /// <summary>The days until the document is due.</summary>
    public int PaymentTermDays { get; init; }

    /// <summary>The cash discount in percent.</summary>
    public decimal CashDiscountPercent { get; init; }

    /// <summary>The days the cash discount applies.</summary>
    public int CashDiscountDays { get; init; }

    public string? Reference { get; init; }

    public string? Subject { get; init; }

    public string? IntroText { get; init; }

    public string? ClosingText { get; init; }

    /// <summary>The language of the document (<c>de</c>, <c>en</c>); null takes the partner's, else the company's.</summary>
    public string? Language { get; init; }

    /// <summary>The fields of the document type (<c>Fields</c>), by key.</summary>
    public IReadOnlyDictionary<string, JsonElement>? Fields { get; init; }

    /// <summary>The amounts the partner wrote on its own paper (W-04; only a type with <c>IsReceived</c> has them); null: the totals are worked out.</summary>
    public DocumentStatedDto? Stated { get; init; }

    /// <summary>The lines, in their order.</summary>
    public IReadOnlyList<DocumentLineInput> Lines { get; init; } = [];
}

/// <summary>
/// The amounts of a paper somebody else wrote (W-04: the invoice of a supplier): they are what is paid and booked. An e-invoice says net and tax per rate
/// (<see cref="Taxes"/>), a person types the total (<see cref="Gross"/>).
/// </summary>
public sealed record DocumentStatedDto
{
    /// <summary>Net and tax per tax case and rate; empty when only the total is known.</summary>
    public IReadOnlyList<DocumentStatedTaxDto> Taxes { get; init; } = [];

    /// <summary>The total with tax; null when it is not known. With <see cref="Taxes"/> it is their sum, whatever is sent.</summary>
    public decimal? Gross { get; init; }

    /// <summary>What the partner rounded the amount to pay by (BT-114).</summary>
    public decimal Rounding { get; init; }

    /// <summary>What was paid before (BT-113).</summary>
    public decimal Prepaid { get; init; }
}

/// <summary>Net and tax of one case and rate on the paper of a partner.</summary>
/// <param name="TaxCase">The tax case.</param>
/// <param name="Percent">The rate of the case (for a tax the buyer owes itself the rate it owes).</param>
/// <param name="Net">The net amount.</param>
/// <param name="Tax">The tax on the paper.</param>
public sealed record DocumentStatedTaxDto(string TaxCase, decimal Percent, decimal Net, decimal Tax);

/// <summary>A line of a document.</summary>
public sealed record DocumentLineDto
{
    public required Guid Id { get; init; }

    /// <summary>The place of the line, from 1.</summary>
    public int Position { get; init; }

    public DocumentLineKind Kind { get; init; }

    public Guid? ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public required string Name { get; init; }

    public string? Description { get; init; }

    public decimal Quantity { get; init; }

    public string? Unit { get; init; }

    public decimal UnitPrice { get; init; }

    public decimal DiscountPercent { get; init; }

    /// <summary>The tax case the line was decided with (its own or the document's).</summary>
    public string? TaxCase { get; init; }

    /// <summary>The tax case set at the line itself; null when it follows the document (send this back as <c>DocumentLineInput.TaxCase</c>).</summary>
    public string? OwnTaxCase { get; init; }

    public string? RateClass { get; init; }

    /// <summary>The rate of the decision.</summary>
    public decimal TaxPercent { get; init; }

    /// <summary>The category of the e-invoice; null for a line of text or an undecided line.</summary>
    public TaxCategory? TaxCategory { get; init; }

    /// <summary>The amount (net or gross as the price mode); 0 for a line of text.</summary>
    public decimal Amount { get; init; }

    /// <summary>The amount the partner wrote for the line (then it is <see cref="Amount"/>); null when it is worked out.</summary>
    public decimal? StatedAmount { get; init; }

    /// <summary>The line of a predecessor this line took its quantity from.</summary>
    public Guid? SourceLineId { get; init; }

    public IReadOnlyDictionary<string, JsonElement> Fields { get; init; } = new Dictionary<string, JsonElement>();

    public IReadOnlyDictionary<string, JsonElement> Extensions { get; init; } = new Dictionary<string, JsonElement>();
}

/// <summary>A tax line of a document: all lines of one case and rate.</summary>
/// <param name="TaxCase">The case.</param>
/// <param name="Percent">The rate.</param>
/// <param name="Category">The category of the e-invoice.</param>
/// <param name="Net">The net amount.</param>
/// <param name="Tax">The tax shown.</param>
/// <param name="Gross">The gross amount.</param>
/// <param name="SelfAssessedTax">The tax the recipient owes itself (reverse charge), else 0.</param>
/// <param name="Label">The name of the case, in the language of the one who reads.</param>
public sealed record DocumentTaxLineDto(string TaxCase, decimal Percent, TaxCategory Category, decimal Net, decimal Tax, decimal Gross, decimal SelfAssessedTax, string Label);

/// <summary>The cash discount of a document.</summary>
/// <param name="Percent">The percent.</param>
/// <param name="Days">The days.</param>
/// <param name="Amount">What it takes off the gross total.</param>
/// <param name="Payable">What is to be paid with it.</param>
/// <param name="Until">The last day it applies.</param>
public sealed record DocumentCashDiscountDto(decimal Percent, int Days, decimal Amount, decimal Payable, DateOnly Until);

/// <summary>The totals of a document (<c>DocumentMath.Totals</c>).</summary>
/// <param name="LinesTotal">The sum of the lines (in the price mode).</param>
/// <param name="Discount">What the discount of the document took off.</param>
/// <param name="Net">The net total.</param>
/// <param name="Tax">The tax.</param>
/// <param name="Gross">The gross total.</param>
/// <param name="TaxLines">The tax lines.</param>
/// <param name="CashDiscount">The cash discount; null without one.</param>
public sealed record DocumentTotalsDto(
    decimal LinesTotal,
    decimal Discount,
    decimal Net,
    decimal Tax,
    decimal Gross,
    IReadOnlyList<DocumentTaxLineDto> TaxLines,
    DocumentCashDiscountDto? CashDiscount)
{
    /// <summary>What rounding the amount to pay to the smallest cash amount of the currency adds to <see cref="Gross"/> (CHF: 0.05; X-04); 0 for EUR.</summary>
    public decimal Rounding { get; init; }

    /// <summary>What was paid before, as the partner states it on its own paper (W-04); 0 on every document of the company.</summary>
    public decimal Prepaid { get; init; }

    /// <summary>The amount to pay: <see cref="Gross"/> plus <see cref="Rounding"/> less <see cref="Prepaid"/>.</summary>
    public decimal Payable { get; init; }
}

/// <summary>A mandatory note on the document (from the tax cases of its lines).</summary>
/// <param name="Key">The key of the note (<c>tax.note.reverse-charge</c>).</param>
/// <param name="Text">The note in the language of the document.</param>
public sealed record DocumentNoteDto(string Key, string Text)
{
    /// <summary>The tax cases of the lines that ask for it.</summary>
    public IReadOnlyList<string> TaxCases { get; init; } = [];
}

/// <summary>
/// A problem of a document: a draft may have them, issuing is refused while a blocking one is there. <see cref="Code"/> is fixed and English
/// (<c>tax_buyer_vat_id_missing</c>, <c>lines_missing</c>; an extension of lines <c>ext.&lt;Id&gt;.&lt;Key&gt;</c>).
/// </summary>
/// <param name="Code">The code.</param>
/// <param name="Field">The field of the input it is about; null for the whole document.</param>
/// <param name="LineId">The line it is about; null for the head.</param>
/// <param name="Blocking">Whether it stops the issue.</param>
/// <param name="Text">The problem in the language of the one who acts.</param>
public sealed record DocumentProblemDto(string Code, string? Field, Guid? LineId, bool Blocking, string Text);

/// <summary>An action that is allowed now (<c>POST …/{id}/actions/{action}</c>).</summary>
/// <param name="Action">The action.</param>
/// <param name="Label">Its name in the language of the one who acts.</param>
/// <param name="Effect">What it does besides the state.</param>
/// <param name="RequiresReason">Whether it needs a reason.</param>
/// <param name="OffersReason">Whether a client asks for a reason that may stay empty.</param>
public sealed record DocumentActionDto(string Action, string Label, DocumentEffect Effect, bool RequiresReason, bool OffersReason = false);

/// <summary>A document with its lines, totals, notes, problems and the actions allowed now.</summary>
public sealed record DocumentDto
{
    public required Guid Id { get; init; }

    /// <summary>The document type (<c>invoicing.invoice</c>).</summary>
    public required string TypeId { get; init; }

    public DocumentKind Kind { get; init; }

    public DocumentPhase Phase { get; init; }

    /// <summary>The state (a key of the document type).</summary>
    public required string State { get; init; }

    /// <summary>The name of the state in the language of the one who acts.</summary>
    public string? StateLabel { get; init; }

    public DateTime? StateChangedAt { get; init; }

    public string? StateReason { get; init; }

    /// <summary>The number; null until it is taken.</summary>
    public string? Number { get; init; }

    public string? NumberRange { get; init; }

    public DateOnly DocumentDate { get; init; }

    public DateOnly? SupplyDate { get; init; }

    public DateOnly? SupplyDateTo { get; init; }

    public DateOnly? DueDate { get; init; }

    public DateOnly? ValidUntil { get; init; }

    public Guid? ContactId { get; init; }

    public DocumentPartyDto? Contact { get; init; }

    public DocumentAddressDto? BillingAddress { get; init; }

    public DocumentAddressDto? ShippingAddress { get; init; }

    /// <summary>The company as it was at the issue; null for a draft.</summary>
    public DocumentSellerDto? Seller { get; init; }

    public required string Currency { get; init; }

    public PriceMode PriceMode { get; init; }

    public string? TaxCase { get; init; }

    public string? ExemptionReason { get; init; }

    /// <summary>The e-invoice written at the issue (V-08).</summary>
    public EInvoiceFormat EInvoiceFormat { get; init; }

    /// <summary>The buyer reference of the e-invoice (Leitweg-ID) in effect: the contact's or one typed by hand.</summary>
    public string? BuyerReference { get; init; }

    public decimal? DiscountPercent { get; init; }

    public decimal? DiscountAmount { get; init; }

    public string? DiscountLabel { get; init; }

    public int PaymentTermDays { get; init; }

    public decimal CashDiscountPercent { get; init; }

    public int CashDiscountDays { get; init; }

    public string? Reference { get; init; }

    public string? Subject { get; init; }

    public string? IntroText { get; init; }

    public string? ClosingText { get; init; }

    public string? Language { get; init; }

    public IReadOnlyDictionary<string, JsonElement> Fields { get; init; } = new Dictionary<string, JsonElement>();

    /// <summary>The amounts the partner wrote on its own paper (W-04); null when the totals are worked out.</summary>
    public DocumentStatedDto? Stated { get; init; }

    public IReadOnlyList<DocumentLineDto> Lines { get; init; } = [];

    public required DocumentTotalsDto Totals { get; init; }

    public IReadOnlyList<DocumentNoteDto> Notes { get; init; } = [];

    public IReadOnlyList<DocumentProblemDto> Problems { get; init; } = [];

    /// <summary>The actions the one who acts may take now.</summary>
    public IReadOnlyList<DocumentActionDto> Actions { get; init; } = [];

    /// <summary>The document this one takes back (cancellation, correction).</summary>
    public Guid? CounterOfId { get; init; }

    public DateTime? IssuedAt { get; init; }

    /// <summary>The person who issued it.</summary>
    public long? IssuedBy { get; init; }

    /// <summary>The person who made it (W-04: the one who captured an invoice may be kept from approving it); null for the system.</summary>
    public long? CreatedBy { get; init; }

    /// <summary>The hash of the issued document (<c>DocumentHash</c>).</summary>
    public string? ContentHash { get; init; }

    public DateOnly? FirstSentDate { get; init; }

    public DateOnly? LastSentDate { get; init; }

    public long Revision { get; init; }

    public DateTime Created { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>A document in a list. A module's own list adds to it (<c>InvoiceListItem</c>, V-09).</summary>
public record DocumentListItem
{
    public required Guid Id { get; init; }

    public required string TypeId { get; init; }

    public DocumentKind Kind { get; init; }

    public DocumentPhase Phase { get; init; }

    public required string State { get; init; }

    public string? Number { get; init; }

    public DateOnly DocumentDate { get; init; }

    public DateOnly? DueDate { get; init; }

    public DateOnly? ValidUntil { get; init; }

    public Guid? ContactId { get; init; }

    public string? ContactName { get; init; }

    public string? Subject { get; init; }

    /// <summary>The number the partner gave its own paper (W-04: the invoice number of a supplier); null for a document of the company.</summary>
    public string? PartnerNumber { get; init; }

    public decimal NetTotal { get; init; }

    public decimal GrossTotal { get; init; }

    public required string Currency { get; init; }

    /// <summary>The day it went to the customer last (V-11); null while it did not.</summary>
    public DateOnly? LastSentDate { get; init; }

    public long Revision { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>Which documents of a type a list shows; newest first (document date, then number).</summary>
/// <param name="TypeId">The document type.</param>
/// <param name="Search">Words in the number, the number of the partner, the subject, the reference or the name of the partner.</param>
/// <param name="State">Only this state.</param>
/// <param name="Phase">Only this phase.</param>
/// <param name="ContactId">Only documents of this contact.</param>
/// <param name="From">Only documents dated on or after.</param>
/// <param name="To">Only documents dated on or before.</param>
/// <param name="Page">The page.</param>
/// <param name="Sort">The order (V-05): <c>date</c> (the default), <c>number</c>, <c>gross</c> or <c>due</c> (<see cref="DocumentSorts"/>).</param>
/// <param name="Descending">Whether the order runs backwards; null: newest and largest first.</param>
/// <param name="ValidUntilTo">Only documents that hold until this day at most (one without a day is left out).</param>
public sealed record DocumentQuery(
    string TypeId,
    string? Search = null,
    string? State = null,
    DocumentPhase? Phase = null,
    Guid? ContactId = null,
    DateOnly? From = null,
    DateOnly? To = null,
    PageQuery? Page = null,
    string? Sort = null,
    bool? Descending = null,
    DateOnly? ValidUntilTo = null)
{
    /// <summary>Further types in the same list (invoices with their credit notes, V-09); the right to read each of them is needed.</summary>
    public IReadOnlyList<string> AlsoTypes { get; init; } = [];

    /// <summary>Only one of these states; empty for all.</summary>
    public IReadOnlyList<string> States { get; init; } = [];

    /// <summary>Only documents that were due before this day (one without a due date is left out).</summary>
    public DateOnly? DueBefore { get; init; }

    /// <summary>Only documents of this kind (a cancellation, a correction).</summary>
    public DocumentKind? Kind { get; init; }

    /// <summary>
    /// Only issued documents with a line that still has something open for this document type (W-02: delivery notes without an invoice); the right to
    /// read documents of that type is needed.
    /// </summary>
    public string? OpenFor { get; init; }

    /// <summary>Only documents with exactly this reference (E-09).</summary>
    public string? Reference { get; init; }
}

/// <summary>How many documents match a query and what they add up to, per currency (<c>IDocuments.SummaryAsync</c>).</summary>
/// <param name="Count">The documents.</param>
/// <param name="Sums">Their totals, a sum per currency, the largest count first; empty for no document.</param>
public sealed record DocumentSummaryDto(int Count, IReadOnlyList<DocumentSumDto> Sums);

/// <summary>What the documents in one currency add up to.</summary>
/// <param name="Currency">The currency.</param>
/// <param name="Count">The documents in it.</param>
/// <param name="Net">The sum of their net totals.</param>
/// <param name="Gross">The sum of their gross totals.</param>
public sealed record DocumentSumDto(string Currency, int Count, decimal Net, decimal Gross);

/// <summary>The orders of a list of documents (<see cref="DocumentQuery.Sort"/>).</summary>
public static class DocumentSorts
{
    /// <summary>By the date of the document, then the number.</summary>
    public const string Date = "date";

    /// <summary>By the number (documents without one last).</summary>
    public const string Number = "number";

    /// <summary>By the gross total.</summary>
    public const string Gross = "gross";

    /// <summary>By the due date (documents without one last).</summary>
    public const string Due = "due";
}

/// <summary>A page of documents: <see cref="PageResult{T}"/> of <see cref="DocumentListItem"/> under the name of the package V-04.</summary>
/// <param name="Items">The rows of this page.</param>
/// <param name="Total">All documents of the type.</param>
/// <param name="Matching">Those that match the query.</param>
/// <param name="Page">The page, from 1.</param>
/// <param name="PageSize">The rows of a page.</param>
public sealed record DocumentPage(IReadOnlyList<DocumentListItem> Items, int Total, int Matching, int Page, int PageSize)
{
    /// <summary>The pages of the matching rows (at least 1).</summary>
    public int Pages => PageSize <= 0 ? 1 : Math.Max(1, (Matching + PageSize - 1) / PageSize);
}

/// <summary>A document in the chain of another one.</summary>
/// <param name="Id">The document.</param>
/// <param name="TypeId">Its type.</param>
/// <param name="Kind">Regular, cancellation or correction.</param>
/// <param name="Number">Its number, when it has one.</param>
/// <param name="State">Its state.</param>
/// <param name="Phase">Its phase.</param>
/// <param name="DocumentDate">Its date.</param>
/// <param name="Gross">Its gross total.</param>
public sealed record DocumentChainItem(Guid Id, string TypeId, DocumentKind Kind, string? Number, string State, DocumentPhase Phase, DateOnly DocumentDate, decimal Gross)
{
    /// <summary>Whether the type shows prices; without them (a delivery note) <see cref="Gross"/> is 0 and says nothing.</summary>
    public bool HasPrices { get; init; } = true;
}

/// <summary>The chain of a document: the documents before it (all levels), after it (all levels) and the counter documents of it.</summary>
/// <param name="Predecessors">The documents it was made from, nearest first.</param>
/// <param name="Successors">The documents made from it, nearest first.</param>
/// <param name="Counters">The documents that take it back, the oldest first.</param>
public sealed record DocumentChainDto(IReadOnlyList<DocumentChainItem> Predecessors, IReadOnlyList<DocumentChainItem> Successors, IReadOnlyList<DocumentChainItem> Counters);

/// <summary>
/// How much of a line is still open for a document type: <see cref="Taken"/> on issued documents of the type (less counter documents),
/// <see cref="Drafted"/> on drafts, and <see cref="Open"/>: the smallest rest along the line and its predecessors, less what counter documents
/// of its own document took back; nothing when that is cancelled. The quantities of a deduction (a line of -1) are negative, all four of them.
/// </summary>
/// <param name="LineId">The line.</param>
/// <param name="Name">Its text.</param>
/// <param name="Quantity">Its quantity.</param>
/// <param name="Taken">Taken on issued documents.</param>
/// <param name="Drafted">Taken on drafts.</param>
/// <param name="Open">What may still be taken.</param>
public sealed record DocumentOpenQuantity(Guid LineId, string Name, decimal Quantity, decimal Taken, decimal Drafted, decimal Open);

/// <summary>A line of a partial counter document: which line of the original and how much of it.</summary>
/// <param name="LineId">The line of the original.</param>
/// <param name="Quantity">The quantity to take back (positive; the core negates it). For a deduction 1 and -1 both mean one piece of it.</param>
public sealed record CounterLineInput(Guid LineId, decimal Quantity);

/// <summary>What makes a counter document: without lines all of the original (cancellation), with lines those quantities (correction).</summary>
/// <param name="Lines">The lines to take back; null or empty for all of them.</param>
/// <param name="Id">The id the client chose for the counter document.</param>
public sealed record CounterInput(IReadOnlyList<CounterLineInput>? Lines = null, Guid? Id = null);

/// <summary>A line of a successor: which line of a source and how much of it.</summary>
/// <param name="LineId">The line of a source.</param>
/// <param name="Quantity">The quantity; at most what is open. For a deduction 1 and -1 both mean one piece of it.</param>
public sealed record SuccessorLineInput(Guid LineId, decimal Quantity);

/// <summary>What makes a successor (an order from a quote, an invoice from orders): the target type and its sources.</summary>
/// <param name="TypeId">The document type to make.</param>
/// <param name="Sources">The documents to take from (issued, not cancelled, same buyer, currency, price mode, taxes and discount in percent; one with a discount as an amount only alone).</param>
/// <param name="Lines">The lines and quantities to take; null or empty takes every open quantity.</param>
/// <param name="Id">The id the client chose for the new document.</param>
/// <param name="SupplyDate">The day of supply; null takes that of the sources. A type without one keeps none.</param>
/// <param name="Fields">Fields of the type, over those the first source gives.</param>
/// <param name="DocumentDate">The date on the paper of a partner (W-04: the invoice of a supplier); null for today. A document of the company is always made today.</param>
public sealed record SuccessorInput(
    string TypeId,
    IReadOnlyList<Guid> Sources,
    IReadOnlyList<SuccessorLineInput>? Lines = null,
    Guid? Id = null,
    DateOnly? SupplyDate = null,
    IReadOnlyDictionary<string, JsonElement>? Fields = null,
    DateOnly? DocumentDate = null);

/// <summary>What a client sends with an action.</summary>
/// <param name="Revision">The revision it saw.</param>
/// <param name="Reason">The reason, when the action needs one.</param>
public sealed record DocumentActionInput(long? Revision, string? Reason = null);

/// <summary>A state of a document type.</summary>
/// <param name="Key">The key.</param>
/// <param name="Phase">Its phase.</param>
/// <param name="Label">Its name.</param>
/// <param name="Tone">Its colour.</param>
public sealed record DocumentStateDto(string Key, DocumentPhase Phase, string Label, DocumentTone Tone);

/// <summary>A field of a document type (head or line).</summary>
/// <param name="Key">The key in <c>Fields</c>.</param>
/// <param name="Type">How it is entered.</param>
/// <param name="Required">Whether it must be filled before the issue.</param>
/// <param name="Label">Its name.</param>
/// <param name="Fixed">Whether its value stays what it was when the document was made: no form asks for it.</param>
/// <param name="Lookup">The value list (K-10) whose keys the field takes; null for a field that is typed.</param>
/// <param name="Hidden">Whether MatBiz keeps it for itself: it goes along with the document, no page shows it or asks for it.</param>
/// <param name="Multiline">Whether a text holds whole sentences and line breaks.</param>
public sealed record DocumentFieldDto(
    string Key, DocumentFieldType Type, bool Required, string Label, bool Fixed = false, string? Lookup = null, bool Hidden = false, bool Multiline = false);

/// <summary>A document type of a module that is on, as pages and clients see it.</summary>
public sealed record DocumentTypeDto
{
    public required string Id { get; init; }

    public required string ModuleId { get; init; }

    /// <summary>The segment of its API below the module (<c>invoices</c>).</summary>
    public required string ApiSegment { get; init; }

    /// <summary>The name of the type (<c>Rechnung</c>).</summary>
    public required string Name { get; init; }

    /// <summary>The title on the paper.</summary>
    public required string Title { get; init; }

    public TaxDirection Direction { get; init; }

    /// <summary>The role of the contact (<c>customer</c>, <c>supplier</c>).</summary>
    public string? ContactRole { get; init; }

    public NumberAt NumberAt { get; init; }

    /// <summary>Whether its documents show prices. Without them (a delivery note) every price, discount and amount of a document is 0 for everybody.</summary>
    public bool ShowPrices { get; init; } = true;

    public bool MovesGoods { get; init; }

    public IReadOnlyList<DocumentStateDto> States { get; init; } = [];

    public IReadOnlyList<string> Predecessors { get; init; } = [];

    /// <summary>The type of its counter documents (the type itself when null).</summary>
    public string? CounterTypeId { get; init; }

    public IReadOnlyList<DocumentFieldDto> Fields { get; init; } = [];

    public IReadOnlyList<DocumentFieldDto> LineFields { get; init; } = [];

    /// <summary>The keys of the facts in the head of the paper.</summary>
    public IReadOnlyList<string> Facts { get; init; } = [];

    /// <summary>Whether the one who acts may create and change documents of it.</summary>
    public bool CanWrite { get; init; }

    /// <summary>Whether the one who acts may issue documents of it.</summary>
    public bool CanIssue { get; init; }

    /// <summary>Whether its documents can be e-invoices (V-08: invoices and credit notes).</summary>
    public bool SupportsEInvoice { get; init; }

    /// <summary>Whether its issued documents can be sent and shared (V-11).</summary>
    public bool CanBeSent { get; init; }

    /// <summary>Whether its documents have a date or a period of supply.</summary>
    public bool HasSupplyDate { get; init; } = true;

    /// <summary>Whether its documents hold until a day (a quote).</summary>
    public bool HasValidUntil { get; init; } = true;

    /// <summary>Whether its documents fall due (an invoice).</summary>
    public bool HasDueDate { get; init; } = true;

    /// <summary>Whether its documents carry a payment term (a purchase voucher does not: it is paid at once).</summary>
    public bool HasPaymentTerm { get; init; } = true;

    /// <summary>Whether its documents are papers somebody else wrote (W-04): they have no PDF of the company, and their amounts are those of the partner.</summary>
    public bool IsReceived { get; init; }

    /// <summary>Whether its documents take something back (the credit note of a supplier): a quantity typed as 2 is −2.</summary>
    public bool TakesBack { get; init; }

    /// <summary>Whether its documents are only made from another one (a delivery note from an order): no empty one, and no item line of its own.</summary>
    public bool OnlyFromSource { get; init; }

    /// <summary>The kind of record its documents are for other modules (<c>sales.order</c>): search, attachments, tabs and actions; null for none.</summary>
    public string? RecordType { get; init; }

    /// <summary>Where the pages of the type live in the web (<c>/sales/Quotes</c> is the list, <c>…/Edit?id=</c> and <c>…/Details?id=</c>); null for none.</summary>
    public string? PagePath { get; init; }
}

/// <summary>A payment term of the company.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name (<c>14 Tage netto</c>).</param>
/// <param name="NetDays">The days until due.</param>
/// <param name="CashDiscountPercent">The cash discount.</param>
/// <param name="CashDiscountDays">The days of the cash discount.</param>
/// <param name="IsDefault">The term new documents start with.</param>
/// <param name="SortOrder">The order in lists.</param>
/// <param name="Revision">The revision.</param>
public sealed record PaymentTermDto(Guid Id, string Name, int NetDays, decimal CashDiscountPercent, int CashDiscountDays, bool IsDefault, int SortOrder, long Revision);

/// <summary>What a page or a client sends to save a payment term.</summary>
/// <param name="Id">The term to change; null (or an unknown id) for a new one.</param>
/// <param name="Name">The name (required, at most 100 characters).</param>
/// <param name="NetDays">The days until due (0 to 365).</param>
/// <param name="CashDiscountPercent">The cash discount (0 to 100).</param>
/// <param name="CashDiscountDays">The days of the cash discount (0 to the net days).</param>
/// <param name="IsDefault">Make it the default.</param>
/// <param name="SortOrder">The order; null puts a new one last.</param>
/// <param name="Revision">The revision the client saw (for a change).</param>
public sealed record PaymentTermInput(Guid? Id, string? Name, int NetDays, decimal CashDiscountPercent = 0m, int CashDiscountDays = 0, bool IsDefault = false, int? SortOrder = null, long? Revision = null);

/// <summary>The events of the document core.</summary>
public static class DocumentEvents
{
    /// <summary>A draft was deleted (payload <see cref="DocumentDeletedEvent"/>): modules let go of what they reserved for it.</summary>
    public const string Deleted = "kernel.document.deleted";

    /// <summary>A document went out: its mail, or somebody noted another way (payload <see cref="DocumentSentEvent"/>, V-11).</summary>
    public const string Sent = "kernel.document.sent";

    /// <summary>A link to a document was made (payload <see cref="DocumentSharedEvent"/>, V-11).</summary>
    public const string Shared = "kernel.document.shared";

    /// <summary>The version of the payload.</summary>
    public const int Version = 1;
}

/// <summary>The payload of <see cref="DocumentEvents.Deleted"/>.</summary>
/// <param name="AppId">The document.</param>
/// <param name="TypeId">Its type.</param>
/// <param name="Number">Its number, when it had one (a type that numbers at creation).</param>
public sealed record DocumentDeletedEvent(Guid AppId, string TypeId, string? Number);

/// <summary>What <c>IDocuments.VerifyAsync</c> found.</summary>
/// <param name="Id">The document.</param>
/// <param name="IsFixed">Whether it was issued and so has a hash; a draft, also one given up before its issue, has none and is always valid.</param>
/// <param name="IsValid">Whether the stored content gives the stored hash.</param>
/// <param name="StoredHash">The hash stored at the issue.</param>
/// <param name="ComputedHash">The hash of the content as it is stored now.</param>
public sealed record DocumentVerificationDto(Guid Id, bool IsFixed, bool IsValid, string? StoredHash, string? ComputedHash);
