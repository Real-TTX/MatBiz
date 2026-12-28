using MatBiz.Contracts.Documents;
using MatBiz.Domain;

namespace MatBiz.Kernel.Documents.Editing;

/// <summary>
/// What helps to write a document (V-05), for the web editor and the API of the desktop client alike: a new document with its defaults, a contact
/// with its snapshot, terms and tax case, a line from an item with the price that fits, another price mode, a copy, the margin. Nothing here saves:
/// storing, numbering and issuing stay with <see cref="IDocuments"/>. Contacts and items come through their read contracts
/// (<c>IContactReader</c>, <c>IItemReader</c>); while a module is off the editor works with free fields.
/// </summary>
public interface IDocumentEditor
{
    /// <summary>
    /// A new document of <paramref name="typeId"/>: today's date (in the time zone of the one who acts), the default payment term, the price mode,
    /// validity and texts of <paramref name="defaults"/> (net and nothing else without them).
    /// </summary>
    Task<DocumentInput> NewAsync(string typeId, DocumentDefaults? defaults = null, CancellationToken ct = default);

    /// <summary>
    /// <paramref name="input"/> with the contact <paramref name="contactId"/> (generation 2's <c>Copy</c>): its snapshot (billing address: the default
    /// of the kind, else the main address; shipping address apart when it differs; the person <paramref name="personId"/>, else the main one), its
    /// payment term (another contact without one: the default of the company) and its tax case, else the one proposed for what the lines sell (the one
    /// for goods without lines; a line of the other kind gets its own, see <c>SupplyCases</c>). When
    /// <paramref name="input"/> already has this contact, only the person, its e-mail and the e-mail for invoices are taken anew: addresses, tax case,
    /// terms and language stay as they are.
    /// </summary>
    /// <exception cref="Contracts.BizException"><c>not_found</c> (field <c>ContactId</c>): there is no such contact.</exception>
    Task<DocumentInput> ApplyContactAsync(string typeId, DocumentInput input, Guid contactId, Guid? personId = null, CancellationToken ct = default);

    /// <summary>
    /// A line of <paramref name="quantity"/> of the item <paramref name="itemId"/> for <paramref name="input"/> (generation 2's <c>SaveLineAsync</c>):
    /// text, unit and rate class of the item, the price for the quantity, the price group of the contact, the date and the price mode of the
    /// document, then the price sources of the modules that are on (<c>doc.priceRule</c>). A typed price (<paramref name="typed"/>) wins over all.
    /// <c>PriceSource</c> names where the price came from; without any price <c>PriceMissing</c> is set and the price is 0. The line has its own tax case
    /// when it needs another one than the one proposed for the document (a service beside goods for a business abroad).
    /// </summary>
    /// <exception cref="Contracts.BizException"><c>not_found</c> (field <c>ItemId</c>): there is no such item; <c>tax_rate_missing</c> from the item.</exception>
    Task<DocumentLineInput> ResolveLineAsync(string typeId, DocumentInput input, Guid itemId, decimal quantity, decimal? typed = null, CancellationToken ct = default);

    /// <summary>
    /// The tax case MatBiz proposes for what the lines of <paramref name="input"/> sell to its contact: the one for services when all that is known of
    /// them are services, else the one for goods. What is fixed at the contact or chosen in the document does not count.
    /// </summary>
    Task<string> SuggestTaxCaseAsync(string typeId, DocumentInput input, CancellationToken ct = default);

    /// <summary>
    /// <paramref name="after"/> with the own tax cases its lines need for its contact, when it had the contact of <paramref name="before"/> until now: for a
    /// template that stores its lines and follows the case of its customer (a subscription). A line whose case was the one proposed for what it sells gets
    /// the one proposed now, every other case stays. The case of <paramref name="before"/> is null when a person chose it.
    /// </summary>
    Task<DocumentInput> MoveTaxCasesAsync(string typeId, DocumentInput before, DocumentInput after, CancellationToken ct = default);

    /// <summary>
    /// <paramref name="input"/> with the prices that fit now: every line of an item whose price is the editor's (<c>PriceSource</c> set) gets the price
    /// for its quantity, the contact, the date and the price mode, with its source; a typed price (<c>PriceSource</c> null) stays. With
    /// <paramref name="recognise"/> a line without a source whose price is what the item gives now gets its source (a stored draft does not keep it).
    /// A line whose item is gone keeps its price and loses its source.
    /// </summary>
    Task<DocumentInput> RepriceAsync(string typeId, DocumentInput input, bool recognise = false, CancellationToken ct = default);

    /// <summary>
    /// <paramref name="after"/> (a document whose head changed: contact, date, price mode) with the prices that fit now: a line whose price is what the
    /// item gave under <paramref name="before"/> (not typed by hand) gets the price under <paramref name="after"/>; every other line keeps its price.
    /// <see cref="PricesFollowed.Changed"/> names the lines whose price changed. Lines are matched by their id. For another contact the tax cases proposed
    /// for the lines follow too.
    /// </summary>
    Task<PricesFollowed> FollowPricesAsync(string typeId, DocumentInput before, DocumentInput after, CancellationToken ct = default);

    /// <summary>
    /// One line of the draft <paramref name="documentId"/> added, changed, moved or removed (<see cref="LineChange"/>), saved against
    /// <paramref name="revision"/> through <c>IDocuments.UpdateAsync</c>: the same checks and totals as saving the whole document.
    /// </summary>
    /// <exception cref="Contracts.BizConflictException">The document has another revision; nothing is saved.</exception>
    /// <exception cref="Contracts.BizException"><c>not_found</c>: no such document of a type of a module that is on, or no such line (field <c>LineId</c>).</exception>
    Task<DocumentDto> ChangeLineAsync(Guid documentId, long revision, LineChange change, CancellationToken ct = default);

    /// <summary>
    /// <paramref name="input"/> in <paramref name="priceMode"/>: a line of an item whose price is the editor's (<c>PriceSource</c> set, or equal to
    /// what the item gives in the old mode) gets the price in the new one; a line whose item is gone, and every other line keeps its price and is named in <see cref="PriceModeResult.Kept"/>.
    /// </summary>
    Task<PriceModeResult> SwitchPriceModeAsync(string typeId, DocumentInput input, PriceMode priceMode, CancellationToken ct = default);

    /// <summary>A new draft from the document <paramref name="appId"/>: same type, contact, terms and lines, no number, today's date; nothing is saved.</summary>
    /// <exception cref="Contracts.BizException"><c>not_found</c>: there is no such document.</exception>
    Task<DocumentInput> CopyAsync(Guid appId, CancellationToken ct = default);

    /// <summary>What <c>POST prepare</c> answers: a copy (<see cref="PrepareInput.CopyOf"/>, of the same type), else a new document, then the contact.</summary>
    Task<DocumentInput> PrepareAsync(string typeId, PrepareInput prepare, DocumentDefaults? defaults = null, CancellationToken ct = default);

    /// <summary>
    /// The margin of <paramref name="input"/>: its net total less quantity times purchase price of its items; null without the right to see purchase
    /// prices (<c>items.purchase_prices</c>) or without a line of an item with a known purchase price. Lines of items without one are left out of the
    /// cost and counted in <see cref="DocumentMarginDto.MissingCost"/>.
    /// </summary>
    Task<DocumentMarginDto?> MarginAsync(string typeId, DocumentInput input, CancellationToken ct = default);

    /// <summary>
    /// The fields the extensions of lines (K-13) add to each line of <paramref name="input"/>, with their values (one list per line, in the order of
    /// the lines; empty for a line of text). <paramref name="documentId"/> is the saved document, if any.
    /// </summary>
    Task<IReadOnlyList<IReadOnlyList<DocumentLineExtensionField>>> LineFieldsAsync(string typeId, Guid? documentId, DocumentInput input, CancellationToken ct = default);
}
