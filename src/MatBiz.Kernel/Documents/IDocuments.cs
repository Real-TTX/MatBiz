using MatBiz.Contracts.Documents;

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

    /// <summary>A page of the documents of a type.</summary>
    Task<DocumentPage> ListAsync(DocumentQuery query, CancellationToken ct = default);

    /// <summary>How many documents match <paramref name="query"/> and what they add up to (its page and order do not matter): tiles and badges, one query.</summary>
    Task<DocumentSummaryDto> SummaryAsync(DocumentQuery query, CancellationToken ct = default);

    /// <summary>A document with lines, totals, notes, problems (of a draft) and the actions allowed now; null when there is none in the company.</summary>
    Task<DocumentDto?> GetAsync(Guid appId, CancellationToken ct = default);

    /// <summary>Creates a draft of <paramref name="typeId"/> (with its number when the type numbers at creation). A draft may have problems.</summary>
    Task<DocumentDto> CreateAsync(string typeId, DocumentInput input, CancellationToken ct = default);

    /// <summary>Replaces a draft by <paramref name="input"/> (the whole document); <c>conflict</c> when <paramref name="revision"/> is not the stored one.</summary>
    Task<DocumentDto> UpdateAsync(Guid appId, DocumentInput input, long? revision, CancellationToken ct = default);

    /// <summary>Deletes a draft and publishes <c>kernel.document.deleted</c>; an issued document is never deleted (<c>document_issued</c>).</summary>
    Task DeleteDraftAsync(Guid appId, long? revision, CancellationToken ct = default);

    /// <summary>What <paramref name="input"/> would give as a document of <paramref name="typeId"/>, without saving anything.</summary>
    Task<DocumentDto> CalculateAsync(string typeId, DocumentInput input, CancellationToken ct = default);

    /// <summary>
    /// Takes the action <paramref name="action"/> (one of <c>DocumentDto.Actions</c>). An issue runs in one transaction: problems, seller,
    /// number, hash, the steps of the issue and the handler of the type; when one of them fails, nothing is saved and no number is used. An
    /// issued counter document is final: an action that cancels is neither offered nor taken for it (<c>action_not_allowed</c>).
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
    /// Whether a document made from this one, directly or through others, is issued and not cancelled: of any type, also one the one who acts
    /// may not read (a handler refuses to cancel an order that is already invoiced). It tells nothing about that document.
    /// </summary>
    Task<bool> HasSuccessorsAsync(Guid appId, CancellationToken ct = default);

    /// <summary>How much of each item line of a document is taken, drafted and still open for documents of <paramref name="targetTypeId"/>.</summary>
    Task<IReadOnlyList<DocumentOpenQuantity>> OpenQuantitiesAsync(Guid appId, string targetTypeId, CancellationToken ct = default);

    /// <summary>Whether the stored content of an issued document still gives its hash.</summary>
    Task<DocumentVerificationDto> VerifyAsync(Guid appId, CancellationToken ct = default);

    /// <summary>Notes that the document was sent on <paramref name="sentAt"/>: the first date once, the last date every time (also after the issue; V-11).</summary>
    Task<DocumentDto> SetSentDatesAsync(Guid appId, DateOnly sentAt, CancellationToken ct = default);
}
