using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;

namespace MatBiz.Kernel.Documents;

/// <summary>
/// The document core (V-04): drafts, the issue with number and hash, counter documents, successors and the chain, for every document type of
/// the modules that are on. Every method checks the right of the type at the one who acts (<c>forbidden</c>) and whether the module of the type
/// is on (<c>module_off</c>). A module makes a document of another module's type through here, never by referencing that module.
/// </summary>
public interface IDocuments
{
    /// <summary>The document types of the modules that are on whose documents the one who acts may read.</summary>
    Task<IReadOnlyList<DocumentTypeDto>> TypesAsync(CancellationToken ct = default);

    /// <summary>A page of the documents of a type (or of several, <see cref="DocumentQuery.AlsoTypes"/>).</summary>
    Task<DocumentPage> ListAsync(DocumentQuery query, CancellationToken ct = default);

    /// <summary>How many documents match <paramref name="query"/> and what they add up to (its page and order do not matter): tiles and badges, one query.</summary>
    Task<DocumentSummaryDto> SummaryAsync(DocumentQuery query, CancellationToken ct = default);

    /// <summary>
    /// The tax lines of the issued documents <paramref name="query"/> finds, added up per currency, case and rate: a turnover without reading the documents themselves (S-01).
    /// </summary>
    Task<IReadOnlyList<IssuedTax>> IssuedTaxesAsync(IssuedDocumentQuery query, CancellationToken ct = default);

    /// <summary>The numbers of the issued documents of <paramref name="typeIds"/> dated in a period, both days included, and nothing else of them: for a check of a range (S-01).</summary>
    Task<IReadOnlyList<IssuedNumber>> IssuedNumbersAsync(IReadOnlyList<string> typeIds, DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>A document with lines, totals, notes, problems (of a draft) and the actions allowed now; null when there is none in the company.</summary>
    Task<DocumentDto?> GetAsync(Guid appId, CancellationToken ct = default);

    /// <summary>Creates a draft of <paramref name="typeId"/> (with its number when the type numbers at creation). A draft may have problems.</summary>
    Task<DocumentDto> CreateAsync(string typeId, DocumentInput input, CancellationToken ct = default);

    /// <summary>Replaces a draft by <paramref name="input"/> (the whole document); <c>conflict</c> when <paramref name="revision"/> is not the stored one.</summary>
    Task<DocumentDto> UpdateAsync(Guid appId, DocumentInput input, long? revision, CancellationToken ct = default);

    /// <summary>Deletes a draft and publishes <c>kernel.document.deleted</c>; an issued document is never deleted (<c>document_issued</c>).</summary>
    Task DeleteDraftAsync(Guid appId, long? revision, CancellationToken ct = default);

    /// <summary>
    /// What <paramref name="input"/> would give as a document of <paramref name="typeId"/>, without saving anything. The id of a stored draft makes it
    /// that draft with this input: a counter document keeps the prices of its original, a bill is held against what is open of its order.
    /// </summary>
    Task<DocumentDto> CalculateAsync(string typeId, DocumentInput input, CancellationToken ct = default);

    /// <summary>
    /// Takes the action <paramref name="action"/> (one of <c>DocumentDto.Actions</c>). An issue runs in one transaction: problems, seller,
    /// number, hash, the steps of the issue and the handler of the type; when one of them fails, nothing is saved and no number is used. An
    /// issued counter document is final: an action that cancels is neither offered nor taken for it (<c>action_not_allowed</c>). An action with the
    /// effect <c>Counter</c> (an invoice is cancelled) makes the counter document of everything still open and issues it in the same transaction; a
    /// draft of a counter document that is still there refuses it (<c>counter_drafts</c>). The answer is the document itself, the counter document
    /// stands in its chain.
    /// </summary>
    Task<DocumentDto> TransitionAsync(Guid appId, string action, long? revision, string? reason = null, CancellationToken ct = default);

    /// <summary>
    /// Makes a counter document of an issued regular document as a draft: without lines a cancellation of all of it, with lines a correction of
    /// those quantities; never more than is still open (<c>quantity_exceeds_open</c>).
    /// </summary>
    Task<DocumentDto> CreateCounterAsync(Guid appId, CounterInput input, CancellationToken ct = default);

    /// <summary>
    /// Makes a draft of a successor from issued sources with their open quantities (<c>sources_differ</c>, <c>quantity_exceeds_open</c>). Several
    /// sources belong to one buyer and have the same percent as their discount; one with a discount as an amount is taken alone.
    /// </summary>
    Task<DocumentDto> CreateSuccessorAsync(SuccessorInput input, CancellationToken ct = default);

    /// <summary>
    /// Says which issued documents the draft of a received paper is for (<see cref="DocumentTypeDefinition.IsReceived"/>, W-04: the orders and goods receipts of
    /// a supplier's invoice that was not made from them): they replace those named before, but for the ones its lines were taken from. They stand in its chain
    /// and are held with it by every change of either. The rights to write the draft and to read those documents are needed.
    /// </summary>
    Task<DocumentDto> LinkSourcesAsync(Guid appId, IReadOnlyCollection<Guid> sources, long? revision, CancellationToken ct = default);

    /// <summary>
    /// Holds a draft and lets the module of its type write what belongs to it in the transaction of the core (W-04: a person says which line of an order a
    /// line of an invoice is for), without a change of the draft itself. Needs the right to write the type (<c>document_issued</c> for an issued one).
    /// </summary>
    Task<DocumentDto> FollowDraftAsync(Guid appId, long? revision, Func<DocumentDraftContext, CancellationToken, Task> follow, CancellationToken ct = default);

    /// <summary>
    /// Refuses an id the client chose for a new document when a document has it already, also a deleted one (<c>invalid</c>). Every way that makes a
    /// document asks it itself; a module asks before a step of its own that comes first.
    /// </summary>
    Task RequireFreeIdAsync(Guid? id, CancellationToken ct = default);

    /// <summary>
    /// The predecessors, successors and counter documents of a document, as far as the one who acts may read their types and their modules are
    /// on. A rule that needs to know whether anything was made from the document asks <see cref="HasSuccessorsAsync"/>.
    /// </summary>
    Task<DocumentChainDto> ChainAsync(Guid appId, CancellationToken ct = default);

    /// <summary>
    /// Where documents come from: what each was made from, back to the first one (the nearest first: an invoice names its delivery notes, then their order),
    /// and, for a counter document, the document it takes back, with their numbers. Of any type, also one the one who acts may not read or whose module is
    /// off, for a paper names them anyway: a module puts them into its events and facts; a page links only what <see cref="ChainAsync"/> shows.
    /// </summary>
    Task<IReadOnlyList<DocumentOrigin>> OriginsAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default);

    /// <summary>
    /// Whether a document made from this one, directly or through others, is issued and not cancelled: of any type, also one the one who acts
    /// may not read (a handler refuses to cancel an order that is already invoiced). What was made from a cancelled one does not count: a delivery note is
    /// only cancelled when nothing of it is billed any more. It tells nothing about that document.
    /// </summary>
    Task<bool> HasSuccessorsAsync(Guid appId, CancellationToken ct = default);

    /// <summary>
    /// Whether something of this document is billed (or delivered) now: an issued document has pieces of its lines, directly or through others, that no
    /// issued counter document took back. Unlike <see cref="HasSuccessorsAsync"/> it is false again once a credit note took back all of them, although the
    /// invoice still stands for other documents. Of any type, also one the one who acts may not read; it tells nothing about it.
    /// </summary>
    Task<bool> IsTakenAsync(Guid appId, CancellationToken ct = default);

    /// <summary>How much of each item line of a document is taken, drafted and still open for documents of <paramref name="targetTypeId"/>.</summary>
    Task<IReadOnlyList<DocumentOpenQuantity>> OpenQuantitiesAsync(Guid appId, string targetTypeId, CancellationToken ct = default);

    /// <summary>
    /// The item lines of every document of a type in some states with what is taken of each for another type (W-03: what purchase orders still expect), in
    /// the order of the documents. The rights to read both types are needed; no price is among it. A few queries, however many documents there are.
    /// </summary>
    Task<IReadOnlyList<DocumentOpenLine>> OpenLinesAsync(OpenLinesQuery query, CancellationToken ct = default);

    /// <summary>
    /// Which issued documents of a type (not cancelled) took directly from <paramref name="lineIds"/>, the oldest first (W-04: the goods receipts of the lines
    /// of an order). The right to read the type is needed; no price is among it.
    /// </summary>
    Task<IReadOnlyList<DocumentTaking>> TakingsAsync(IReadOnlyCollection<Guid> lineIds, string typeId, CancellationToken ct = default);

    /// <summary>Whether the stored content of an issued document still gives its hash.</summary>
    Task<DocumentVerificationDto> VerifyAsync(Guid appId, CancellationToken ct = default);

    /// <summary>
    /// Holds an issued (or cancelled) document and what it goes back to and lets the module of its type write what belongs to it in the transaction of the
    /// core (V-09: what is paid of an invoice); the state named with <see cref="DocumentFollowContext.MoveTo"/> is saved with it. Never called from a handler:
    /// that one has a transaction already. Needs the right to write the type (<c>not_issued</c> for a draft).
    /// </summary>
    Task<DocumentDto> FollowAsync(Guid appId, Func<DocumentFollowContext, CancellationToken, Task> follow, CancellationToken ct = default);

    /// <summary>
    /// <see cref="FollowAsync(Guid, Func{DocumentFollowContext, CancellationToken, Task}, CancellationToken)"/> for several documents that change together (W-04:
    /// a credit note is offset with an invoice): all of them are held at once, in the order everybody takes them, and saved together or not at all.
    /// </summary>
    /// <param name="appIds">The documents, each once; the contexts come in this order.</param>
    /// <param name="follow">What the module writes.</param>
    /// <param name="ct">The cancellation.</param>
    Task<IReadOnlyList<DocumentDto>> FollowAsync(
        IReadOnlyList<Guid> appIds, Func<IReadOnlyList<DocumentFollowContext>, CancellationToken, Task> follow, CancellationToken ct = default);

    /// <summary>
    /// The issued documents of a period (or with the given ids), whole, also those cancelled since: for the readers of a module that add them up. In
    /// the order they were issued; a type whose module is off or whom the one who acts may not read is left out.
    /// </summary>
    Task<IReadOnlyList<DocumentDto>> IssuedAsync(IssuedDocumentQuery query, CancellationToken ct = default);

    /// <summary>
    /// Makes and issues documents together with what a module writes itself (E-04: the invoice of a date and the step of its subscription): while
    /// <paramref name="work"/> runs, <see cref="CreateAsync"/>, <see cref="CreateSuccessorAsync"/>, <see cref="UpdateAsync"/> (E-07) and <see cref="TransitionAsync"/> of this service save in one transaction, which
    /// <paramref name="work"/> gets for the tables of the module (<c>JoinAsync</c>). It is committed when <paramref name="work"/> returned; else nothing is there
    /// and no number is used. A refusal of a call inside ends it: <paramref name="work"/> passes it on. Everything else of this service that writes has a
    /// transaction of its own and is not called inside. Hold the rows of the module first, then make the document.
    /// </summary>
    Task<T> TogetherAsync<T>(Func<DocumentWorkContext, CancellationToken, Task<T>> work, CancellationToken ct = default);

    /// <summary>Notes that the document was sent on <paramref name="sentAt"/>: the first date once, the last date every time (also after the issue; V-11).</summary>
    Task<DocumentDto> SetSentDatesAsync(Guid appId, DateOnly sentAt, CancellationToken ct = default);
}

/// <summary>The transaction of <see cref="IDocuments.TogetherAsync"/>.</summary>
/// <param name="Connection">Its connection.</param>
/// <param name="Transaction">The transaction: only the core commits it.</param>
public sealed record DocumentWorkContext(System.Data.Common.DbConnection Connection, System.Data.Common.DbTransaction Transaction);

/// <summary>A document another one comes from (<see cref="IDocuments.OriginsAsync"/>).</summary>
/// <param name="DocumentId">The document that was asked for.</param>
/// <param name="Id">The document it comes from.</param>
/// <param name="TypeId">The type of that one.</param>
/// <param name="Number">The number of that one.</param>
/// <param name="DocumentDate">The date of that one.</param>
/// <param name="IsCountered">Whether <paramref name="DocumentId"/> takes it back; else it was made from it.</param>
public sealed record DocumentOrigin(Guid DocumentId, Guid Id, string TypeId, string? Number, DateOnly DocumentDate, bool IsCountered)
{
    /// <summary>The last day of supply of a document that is taken back (its date when it names none); null for one something was made from.</summary>
    public DateOnly? SupplyDay { get; init; }
}

/// <summary>Which lines <see cref="IDocuments.OpenLinesAsync"/> reads.</summary>
/// <param name="TypeId">The type of the documents.</param>
/// <param name="TargetTypeId">The type of the documents that take from them.</param>
/// <param name="States">Only documents in one of these states.</param>
/// <param name="ItemIds">Only lines of these items; null for every item line.</param>
public sealed record OpenLinesQuery(string TypeId, string TargetTypeId, IReadOnlyList<string> States, IReadOnlyCollection<Guid>? ItemIds = null)
{
    /// <summary>Only documents of this contact; null for those of all.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>Only these documents; null for all.</summary>
    public IReadOnlyCollection<Guid>? DocumentIds { get; init; }

    /// <summary>Only documents dated on this day or after; null for all.</summary>
    public DateOnly? Since { get; init; }
}

/// <summary>What an issued document took from a line of another one (<see cref="IDocuments.TakingsAsync"/>).</summary>
/// <param name="SourceLineId">The line it was taken from.</param>
/// <param name="DocumentId">The document that took it.</param>
/// <param name="Number">Its number.</param>
/// <param name="Day">Its day of supply; the date of the document when it has none.</param>
/// <param name="LineId">Its line.</param>
/// <param name="Quantity">The quantity.</param>
public sealed record DocumentTaking(Guid SourceLineId, Guid DocumentId, string? Number, DateOnly Day, Guid LineId, decimal Quantity);

/// <summary>An item line of a document with what is taken of it (<see cref="IDocuments.OpenLinesAsync"/>).</summary>
public sealed record DocumentOpenLine
{
    /// <summary>The document.</summary>
    public required Guid DocumentId { get; init; }

    /// <summary>Its number; null for a draft that has none.</summary>
    public string? Number { get; init; }

    /// <summary>Its state.</summary>
    public required string State { get; init; }

    public DocumentPhase Phase { get; init; }

    public DateOnly DocumentDate { get; init; }

    public Guid? ContactId { get; init; }

    public string? ContactName { get; init; }

    /// <summary>The fields of the type at the document.</summary>
    public IReadOnlyDictionary<string, JsonElement> Fields { get; init; } = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

    /// <summary>The line.</summary>
    public required Guid LineId { get; init; }

    public int Position { get; init; }

    public Guid? ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? Unit { get; init; }

    /// <summary>The fields of the type at the line.</summary>
    public IReadOnlyDictionary<string, JsonElement> LineFields { get; init; } = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

    public decimal Quantity { get; init; }

    /// <summary>Taken on issued documents.</summary>
    public decimal Taken { get; init; }

    /// <summary>Taken on drafts.</summary>
    public decimal Drafted { get; init; }

    /// <summary>What may still be taken.</summary>
    public decimal Open { get; init; }
}

/// <summary>The number of an issued document.</summary>
/// <param name="TypeId">Its type.</param>
/// <param name="Number">The number.</param>
/// <param name="DocumentDate">Its date.</param>
/// <param name="NumberRange">The number range it was taken from; null when nobody knows.</param>
/// <param name="Pattern">The pattern that range has now; null while the range is off.</param>
public sealed record IssuedNumber(string TypeId, string Number, DateOnly DocumentDate, string? NumberRange, string? Pattern)
{
    /// <summary>The counter the number was made of; null for a document from before it was stored (R-07).</summary>
    public long? Counter { get; init; }

    /// <summary>The period of that counter (<c>2026</c>, <c>2026-10</c>, empty for one that never starts again); null like <see cref="Counter"/>.</summary>
    public string? Period { get; init; }
}

/// <summary>What issued documents have of one tax case and rate in one currency.</summary>
/// <param name="Currency">The currency.</param>
/// <param name="TaxCase">The key of the tax case.</param>
/// <param name="Percent">The rate.</param>
/// <param name="Net">The sum of the net amounts.</param>
/// <param name="Tax">The sum of the tax.</param>
public sealed record IssuedTax(string Currency, string TaxCase, decimal Percent, decimal Net, decimal Tax);

/// <summary>Which issued documents <see cref="IDocuments.IssuedAsync"/> reads.</summary>
/// <param name="TypeIds">The document types.</param>
/// <param name="From">Only documents dated on or after.</param>
/// <param name="To">Only documents dated on or before.</param>
/// <param name="BySupply">The date is the last day of supply (the date of the document when it has none), not the date of the document.</param>
/// <param name="Ids">Only these documents; null for all.</param>
/// <param name="ByTaxDay">The date is the day the tax of a sale counts (<see cref="MatBiz.Domain.Tax.Reporting.TaxDay.OfSale"/>); it goes before <paramref name="BySupply"/>.</param>
public sealed record IssuedDocumentQuery(
    IReadOnlyList<string> TypeIds, DateOnly? From = null, DateOnly? To = null, bool BySupply = false, IReadOnlyCollection<Guid>? Ids = null, bool ByTaxDay = false)
{
    /// <summary>Only documents of this contact; null for those of all.</summary>
    public Guid? ContactId { get; init; }
}
