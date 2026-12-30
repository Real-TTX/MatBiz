using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Modules;

namespace MatBiz.Kernel.Documents;

/// <summary>A field of a document type, in the head (<see cref="DocumentTypeDefinition.Fields"/>) or at its lines (<see cref="DocumentTypeDefinition.LineFields"/>).</summary>
/// <param name="Key">The key in the JSON of the fields.</param>
/// <param name="Type">How it is entered and stored.</param>
/// <param name="Required">Whether it must be filled before the issue (a draft may leave it empty).</param>
/// <param name="LabelKey">The text key of its name.</param>
/// <param name="OnlyThisDocument">Whether it belongs to this one document (a promised day, the number of a confirmation): a copy starts without it.</param>
/// <param name="Fixed">
/// Whether its value stays what it was when the document was made (W-04: the file an invoice was read from): a later input neither changes nor drops it, no
/// form asks for it, and a copy starts without it.
/// </param>
/// <param name="Lookup">The value list (K-10) a text field takes one key of; the form offers its values instead of a line to type in.</param>
/// <param name="Hidden">
/// Whether MatBiz keeps it for itself (W-04: where the days to pay come from): the form carries it, no page shows it. Only for the head of a type that is
/// received (<see cref="DocumentTypeDefinition.IsReceived"/>).
/// </param>
/// <param name="Multiline">Whether a text field holds whole sentences and line breaks (E-01: the declaration on a purchase voucher).</param>
/// <param name="TextKey">
/// The text key of its standard text: while a field says that in any language, it is said in the language of the contact as soon as there is one (E-01). Null: no
/// standard text.
/// </param>
public sealed record DocumentFieldDefinition(
    string Key, DocumentFieldType Type, bool Required, string LabelKey, bool OnlyThisDocument = false, bool Fixed = false, string? Lookup = null, bool Hidden = false,
    bool Multiline = false, string? TextKey = null);

/// <summary>
/// A document type (V-04): a module declares it in its manifest with <see cref="DocumentManifest.DocumentType"/> and gets the document core
/// for it: storage, totals, tax, number, issue with hash, counter documents and the chain. The <see cref="Id"/> is
/// <c>&lt;module&gt;.&lt;name&gt;</c> and contract; the API is <c>/api/apps/v1/&lt;module&gt;/&lt;ApiSegment&gt;</c> (<c>DocumentApi.MapDocumentType</c>).
/// </summary>
public sealed record DocumentTypeDefinition
{
    /// <summary><c>&lt;module&gt;.&lt;name&gt;</c> (<c>invoicing.invoice</c>).</summary>
    public required string Id { get; init; }

    /// <summary>The module; set by the manifest.</summary>
    public string ModuleId { get; init; } = string.Empty;

    /// <summary>The segment of its API below the module (<c>invoices</c>).</summary>
    public required string ApiSegment { get; init; }

    /// <summary>The text key of its name (<c>Rechnung</c>).</summary>
    public required string NameKey { get; init; }

    /// <summary>The text key of the title on the paper.</summary>
    public required string TitleKey { get; init; }

    /// <summary>The text key of the title of a document that takes another one back in full ("Stornorechnung"); null for <see cref="TitleKey"/>.</summary>
    public string? CancellationTitleKey { get; init; }

    /// <summary>The text key of the title of a document of <paramref name="kind"/>, on its paper, its files and in its mail.</summary>
    public string TitleKeyOf(DocumentKind kind) => kind == DocumentKind.Cancellation ? CancellationTitleKey ?? TitleKey : TitleKey;

    /// <summary>Sales (output tax) or purchases (input tax).</summary>
    public TaxDirection Direction { get; init; } = TaxDirection.Output;

    /// <summary>The role of the contact (<c>customer</c>, <c>supplier</c>), for the page that picks it.</summary>
    public string? ContactRole { get; init; }

    /// <summary>The number range (declared with the type when the module does not declare it itself).</summary>
    public required string NumberRange { get; init; }

    /// <summary>The pattern a company starts the range with (<c>RE-{YYYY}-{NNNN}</c>).</summary>
    public required string DefaultPattern { get; init; }

    /// <summary>When the number is taken: at the issue (gapless, the default) or when the draft is made.</summary>
    public NumberAt NumberAt { get; init; } = NumberAt.Issued;

    /// <summary>A setting of the module that says <see cref="NumberAt"/> for the company (its values are the names of <see cref="Domain.Documents.NumberAt"/>); null for none.</summary>
    public string? NumberAtSetting { get; init; }

    /// <summary>
    /// Whether documents of the type show prices (a delivery note does not, W-02). Without them no price, discount, tax or amount of a document leaves
    /// the core, for nobody: not in a DTO, a list, the chain or the audit log, and an input cannot name one. The core keeps what the document before
    /// had, so a bill made from it has the agreed prices.
    /// </summary>
    public bool ShowPrices { get; init; } = true;

    /// <summary>
    /// Whether the audit log names the prices of the type. False for a type whose prices are guarded by its own <see cref="ReadPermission"/> (a purchase voucher, E-01):
    /// the audit log is read with a right of its own. The document itself and its hash keep them.
    /// </summary>
    public bool AuditPrices { get; init; } = true;

    /// <summary>Whether a price of the type may stand in the audit log.</summary>
    internal bool PricesAudited => ShowPrices && AuditPrices;

    /// <summary>
    /// A setting of the module (yes or no) that puts prices on the paper of a type without <see cref="ShowPrices"/>, for customers who want them; null
    /// for none. Who does not have <see cref="PaperPricesPermission"/> gets the paper without them all the same.
    /// </summary>
    public string? PaperPricesSetting { get; init; }

    /// <summary>The right to see the prices <see cref="PaperPricesSetting"/> puts on the paper.</summary>
    public string? PaperPricesPermission { get; init; }

    /// <summary>Whether <paramref name="actor"/> may see the prices on the paper of the type, when there are any.</summary>
    internal bool ReadsPaperPrices(Hosting.BizActor actor) => ShowPrices || PaperPricesPermission is not { } right || actor.Has(right);

    /// <summary>Whether the paper shows prices in this company: <see cref="ShowPrices"/>, or <see cref="PaperPricesSetting"/> is on.</summary>
    internal bool PaperPrices { get; init; }

    /// <summary>
    /// Whether documents of the type are only made from another one (<see cref="Predecessors"/>): no empty document, no item line of its own, and buyer,
    /// item and unit stay those of the document before.
    /// </summary>
    public bool OnlyFromSource { get; init; }

    /// <summary>A setting of the module (yes or no) that lets a line take more than its source line has open; null: never.</summary>
    public string? AllowOverSetting { get; init; }

    /// <summary>
    /// Whether a line may take more than its source line has open: for every document of the type (a supplier bills what it bills, W-04) or in this company
    /// (<see cref="AllowOverSetting"/>).
    /// </summary>
    public bool AllowOver { get; init; }

    /// <summary>
    /// Whether its documents are papers somebody else wrote (W-04: the invoice of a supplier). The core draws no PDF of them, rounds no amount to pay to the
    /// coins of a country and asks for no address; their amounts are the partner's when it stated them (<c>DocumentInput.Stated</c>,
    /// <c>DocumentLineInput.StatedAmount</c>), and a difference to what the lines give is named, never changed in silence (<c>StatedTotals</c>).
    /// </summary>
    public bool IsReceived { get; init; }

    /// <summary>
    /// Whether its regular documents take something back (W-04: the credit note of a supplier): their quantities are negative, and the pages turn a quantity
    /// typed as 2 into −2.
    /// </summary>
    public bool TakesBack { get; init; }

    /// <summary>The field of the head (<see cref="Fields"/>) with the number the partner gave its own paper: lists show it and the search finds it. Null for none.</summary>
    public string? PartnerNumberField { get; init; }

    /// <summary>
    /// The field of the head (<see cref="Fields"/>, a date) with the day a paper of a partner came in: it says in which month the paper is booked, whatever date the partner wrote on it (S-03). Null:
    /// the date of the document says it; so does it when the field is empty.
    /// </summary>
    public string? BookingDateField { get; init; }

    /// <summary>
    /// The field of the head (<see cref="Fields"/>, a date, <see cref="DocumentFieldDefinition.Fixed"/>) with the day a paper is booked whose month was closed before its issue (S-03): the core writes the day of
    /// the issue there and says so, and the day in <see cref="BookingDateField"/> stays true. Null: such a paper is not issued.
    /// </summary>
    public string? LateBookingField { get; init; }

    /// <summary>
    /// Whether the document is a voucher although the company neither bills with it nor receives it (S-03: the purchase voucher of a private seller): a draft of it is named when its month is closed, and it is
    /// kept as long as an invoice. Bills and papers of a partner are vouchers without it.
    /// </summary>
    public bool IsVoucher { get; init; }

    /// <summary>Whether the document moves goods (delivery note, goods receipt); extensions of lines ask it (K-13).</summary>
    public bool MovesGoods { get; init; }

    /// <summary>The states (<see cref="DocumentFlow"/>: exactly one of phase Draft).</summary>
    public required IReadOnlyList<DocumentState> States { get; init; }

    /// <summary>The transitions.</summary>
    public required IReadOnlyList<DocumentTransition> Transitions { get; init; }

    /// <summary>The state a document takes when counter documents took it back completely; null keeps the state (only the phase becomes Cancelled).</summary>
    public string? CancelledState { get; init; }

    /// <summary>The types a document of this type may be made from (<c>IDocuments.CreateSuccessorAsync</c>).</summary>
    public IReadOnlyList<string> Predecessors { get; init; } = [];

    /// <summary>The type of the counter documents; null: this type itself.</summary>
    public string? CounterTypeId { get; init; }

    /// <summary>The fields of the head (stored in <c>Fields</c>, fixed with the document and in its hash).</summary>
    public IReadOnlyList<DocumentFieldDefinition> Fields { get; init; } = [];

    /// <summary>The fields of the lines.</summary>
    public IReadOnlyList<DocumentFieldDefinition> LineFields { get; init; } = [];

    /// <summary>The keys of the facts in the head of the paper (V-07).</summary>
    public IReadOnlyList<string> Facts { get; init; } = [];

    /// <summary>
    /// Whether its documents can be e-invoices after EN 16931 (V-08): only then a document takes an <c>EInvoiceFormat</c> other than <c>None</c>,
    /// and the issue writes the XML. Invoices and credit notes set it (V-09).
    /// </summary>
    public bool SupportsEInvoice { get; init; }

    /// <summary>
    /// Whether a document that names no format takes the one of its buyer (V-09): a business the company's <c>doc.einvoice.defaultFormat</c>, a buyer
    /// with a Leitweg-ID the XRechnung, a private person none. Off: a document without a format is no e-invoice.
    /// </summary>
    public bool EInvoiceByContact { get; init; }

    /// <summary>
    /// Whether the issue fills a missing date of supply with the date of the document (V-09): an invoice has to name one (§ 14 (4) no. 6 UStG), and
    /// the tax was worked out for that day.
    /// </summary>
    public bool SupplyDateAtIssue { get; init; }

    /// <summary>
    /// The tax case its documents begin with, whatever the partner is (E-01: a purchase voucher has no input tax); a person may choose another one. Null: the case of
    /// the contact, else what the tax engine suggests.
    /// </summary>
    public string? DefaultTaxCase { get; init; }

    /// <summary>Whether its documents have a date or a period of supply; without one the core stores none and the pages show no field.</summary>
    public bool HasSupplyDate { get; init; } = true;

    /// <summary>Whether its documents hold until a day (a quote does, an order does not).</summary>
    public bool HasValidUntil { get; init; } = true;

    /// <summary>Whether its documents fall due (an invoice does, a quote and an order do not: they carry the payment term, but no day to pay until).</summary>
    public bool HasDueDate { get; init; } = true;

    /// <summary>
    /// Whether its documents carry a payment term. A purchase voucher (E-01) does not: it is paid at once. The core stores none then, and the pages show no field.
    /// </summary>
    public bool HasPaymentTerm { get; init; } = true;

    /// <summary>
    /// Whether its documents name a partner and an address before the issue. A receipt of a till (E-10) does not have to: it goes to whoever stands there. The core takes both when
    /// they are there all the same.
    /// </summary>
    public bool NeedsContact { get; init; } = true;

    /// <summary>
    /// The mail template (K-20, <c>DocumentMailTemplate(…)</c> of the module) its documents are sent with (V-11): only documents of a type that names one can be sent
    /// and shared. Null: they are not.
    /// </summary>
    public string? MailTemplate { get; init; }

    /// <summary>
    /// The kind of record (K-13, <c>RecordType(…)</c> of the module) its documents are for other modules, with their <c>AppId</c> as id: the view
    /// shows the tabs and actions other modules add to it and its attachments (when the module answers <c>IAttachmentAccess</c> for it). Null: the
    /// documents are no record of their own.
    /// </summary>
    public string? RecordType { get; init; }

    /// <summary>The right to read documents of the type.</summary>
    public required string ReadPermission { get; init; }

    /// <summary>The right to create and change drafts (and of transitions without a right of their own).</summary>
    public required string WritePermission { get; init; }

    /// <summary>
    /// The right to issue (transitions with <see cref="DocumentEffect.Issue"/> or <see cref="DocumentEffect.Counter"/> without a right of their own)
    /// and to make counter documents.
    /// </summary>
    public required string IssuePermission { get; init; }

    /// <summary>The right to delete drafts.</summary>
    public required string DeletePermission { get; init; }

    /// <summary>
    /// Where the pages of the type live in the web (V-05): <c>/sales/Quotes</c> is its list (<c>DocumentListPage</c>), <c>…/Edit?id=</c> and
    /// <c>…/Details?id=</c> its editor and its view; other types link there ("Als … übernehmen", the chain). Null for a type without pages.
    /// </summary>
    public string? PagePath { get; init; }

    /// <summary>The checked flow of the states.</summary>
    public DocumentFlow Flow => _flow ??= new DocumentFlow(States, Transitions, CancelledState);

    private DocumentFlow? _flow;

    /// <summary>The right a transition needs.</summary>
    public string PermissionOf(DocumentTransition transition)
    {
        ArgumentNullException.ThrowIfNull(transition);
        return transition.Permission ?? (transition.Effect is DocumentEffect.Issue or DocumentEffect.Counter ? IssuePermission : WritePermission);
    }

    /// <summary>What is wrong with the definition (for the start of the application); empty when all is well.</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (!Id.StartsWith(ModuleId + ".", StringComparison.Ordinal) || Id.Length <= ModuleId.Length + 1)
        {
            problems.Add($"The document type '{Id}' must begin with '{ModuleId}.'.");
        }

        if (string.IsNullOrWhiteSpace(ApiSegment) || !ApiSegment.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))
        {
            problems.Add($"The document type '{Id}' needs an API segment of lower case letters, digits and dashes.");
        }

        if (MailTemplate is { } template && !template.StartsWith(ModuleId + ".", StringComparison.Ordinal))
        {
            problems.Add($"The document type '{Id}' needs a mail template of its own module, not '{template}'.");
        }

        if (PaperPricesSetting is not null && PaperPricesPermission is null)
        {
            problems.Add($"The document type '{Id}' needs a right for the prices its setting puts on the paper.");
        }

        if (BookingDateField is { } bookingDate && !Fields.Any(f => f.Key == bookingDate && f.Type == DocumentFieldType.Date))
        {
            problems.Add($"The document type '{Id}' has no date field '{bookingDate}' for the day it is booked.");
        }

        if (LateBookingField is { } late && !Fields.Any(f => f.Key == late && f is { Type: DocumentFieldType.Date, Fixed: true }))
        {
            problems.Add($"The document type '{Id}' has no fixed date field '{late}' for the day a late paper is booked.");
        }

        if (PartnerNumberField is { } partnerNumber && !Fields.Any(f => f.Key == partnerNumber && f.Type == DocumentFieldType.Text))
        {
            problems.Add($"The document type '{Id}' has no text field '{partnerNumber}' for the number of the partner.");
        }

        problems.AddRange(DocumentFlow.Problems(States, Transitions, CancelledState).Select(p => $"The document type '{Id}': {p}"));
        foreach (var field in Fields.Concat(LineFields).GroupBy(f => f.Key, StringComparer.Ordinal).Where(g => g.Count() > 1 && g.Key.Length > 0))
        {
            problems.Add($"The document type '{Id}' has the field '{field.Key}' twice.");
        }

        return problems;
    }
}

/// <summary>A document type in a manifest, with its handler (<see cref="IDocumentTypeHandler"/>), if any.</summary>
/// <param name="Definition">The type.</param>
/// <param name="Handler">Its handler; null for none.</param>
public sealed record DocumentTypeContribution(DocumentTypeDefinition Definition, Type? Handler);

/// <summary>A validator of documents in a manifest (<see cref="IDocumentValidator"/>).</summary>
/// <param name="Implementation">The validator.</param>
/// <param name="ModuleId">The module.</param>
public sealed record DocumentValidatorDefinition(Type Implementation, string ModuleId);

/// <summary>A step of the issue in a manifest (<see cref="IDocumentIssueStep"/>).</summary>
/// <param name="Implementation">The step.</param>
/// <param name="ModuleId">The module.</param>
public sealed record DocumentIssueStepDefinition(Type Implementation, string ModuleId);

/// <summary>A source of prices in a manifest (<see cref="IPriceSource"/>).</summary>
/// <param name="Implementation">The source.</param>
/// <param name="ModuleId">The module.</param>
public sealed record PriceSourceDefinition(Type Implementation, string ModuleId);

/// <summary>What proposes the tax case of a line in a manifest (<see cref="ILineTaxCaseSource"/>).</summary>
/// <param name="Implementation">The source.</param>
/// <param name="ModuleId">The module.</param>
public sealed record LineTaxCaseSourceDefinition(Type Implementation, string ModuleId);

/// <summary>A source of tax data in a manifest (<see cref="ITaxProfileSource"/>).</summary>
/// <param name="Implementation">The source.</param>
/// <param name="ModuleId">The module.</param>
public sealed record TaxProfileSourceDefinition(Type Implementation, string ModuleId);

/// <summary>
/// The declarations of the document core in a manifest (K-05's seam <see cref="ModuleBuilder.Add{T}"/>): what a module declares here is there
/// while the module is on in the company of the one who acts, and gone while it is off.
/// </summary>
public static class DocumentManifest
{
    /// <summary>
    /// A document type of the module (<c>AddDocumentType</c> of the package V-04): with its number range, unless the module declares that range
    /// itself.
    /// </summary>
    public static ModuleBuilder DocumentType(this ModuleBuilder module, DocumentTypeDefinition definition) => Add(module, definition, null);

    /// <summary>A document type with its handler, which hears every transition (<see cref="IDocumentTypeHandler"/>).</summary>
    public static ModuleBuilder DocumentType<THandler>(this ModuleBuilder module, DocumentTypeDefinition definition)
        where THandler : class, IDocumentTypeHandler =>
        Add(module, definition, typeof(THandler));

    /// <summary>A validator that adds problems to documents when they are saved and issued (<see cref="IDocumentValidator"/>).</summary>
    public static ModuleBuilder DocumentValidator<TValidator>(this ModuleBuilder module)
        where TValidator : class, IDocumentValidator
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Add(new DocumentValidatorDefinition(typeof(TValidator), module.ModuleId));
    }

    /// <summary>A step of the issue of every document type (<see cref="IDocumentIssueStep"/>; V-07 and V-08 put PDF and XML there).</summary>
    public static ModuleBuilder DocumentIssueStep<TStep>(this ModuleBuilder module)
        where TStep : class, IDocumentIssueStep
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Add(new DocumentIssueStepDefinition(typeof(TStep), module.ModuleId));
    }

    /// <summary>A source of tax data laid over the profile of the company (<see cref="ITaxProfileSource"/>, S-01).</summary>
    public static ModuleBuilder TaxProfileSource<TSource>(this ModuleBuilder module)
        where TSource : class, ITaxProfileSource
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Add(new TaxProfileSourceDefinition(typeof(TSource), module.ModuleId));
    }

    /// <summary>A source of prices the document editor asks for every line with an item (<see cref="IPriceSource"/>, V-05; E-15 brings the first).</summary>
    public static ModuleBuilder PriceSource<TSource>(this ModuleBuilder module)
        where TSource : class, IPriceSource
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Add(new PriceSourceDefinition(typeof(TSource), module.ModuleId));
    }

    /// <summary>What proposes the tax case of a line when an item is put on a document (<see cref="ILineTaxCaseSource"/>, E-01).</summary>
    public static ModuleBuilder LineTaxCaseSource<TSource>(this ModuleBuilder module)
        where TSource : class, ILineTaxCaseSource
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Add(new LineTaxCaseSourceDefinition(typeof(TSource), module.ModuleId));
    }

    private static ModuleBuilder Add(ModuleBuilder module, DocumentTypeDefinition definition, Type? handler)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(definition);
        var owned = definition with { ModuleId = module.ModuleId };
        module.Add(new DocumentTypeContribution(owned, handler));
        if (!module.Contributions.OfType<Numbers.NumberRangeDefinition>().Any(r => string.Equals(r.Key, owned.NumberRange, StringComparison.Ordinal)))
        {
            module.NumberRange(owned.NumberRange, owned.NameKey, owned.DefaultPattern);
        }

        return module;
    }
}
