using System.Data.Common;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;

namespace MatBiz.Kernel.Documents;

/// <summary>
/// Checks documents beyond the rules of the core: runs when a document is saved (<see cref="LineStage.Draft"/>) and when it is issued
/// (<see cref="LineStage.Commit"/>), only while its module is on (<see cref="DocumentManifest.DocumentValidator{TValidator}"/>). It asks
/// <see cref="DocumentValidationContext.Type"/> for the types it cares about and adds problems; a blocking problem stops the issue.
/// </summary>
public interface IDocumentValidator
{
    /// <summary>Adds the problems of <see cref="DocumentValidationContext.Document"/>.</summary>
    Task ValidateAsync(DocumentValidationContext context, CancellationToken ct);
}

/// <summary>A document another one was made from, one level back: what a rule needs to know about it, whatever the one who acts may read.</summary>
/// <param name="Id">The document.</param>
/// <param name="TypeId">Its type.</param>
/// <param name="State">Its state now.</param>
/// <param name="Phase">Its phase now.</param>
public sealed record DocumentSource(Guid Id, string TypeId, string State, DocumentPhase Phase);

/// <summary>
/// A document the one at hand was made from, as it stands once the transition is saved (<see cref="DocumentTransitionContext.SourceAsync"/>), whatever the
/// one who acts may read.
/// </summary>
/// <param name="Id">The document.</param>
/// <param name="TypeId">Its type.</param>
/// <param name="Number">Its number.</param>
/// <param name="State">Its state.</param>
/// <param name="Phase">Its phase.</param>
/// <param name="Lines">Its item lines with what issued documents of the type at hand took of them.</param>
public sealed record DocumentSourceState(Guid Id, string TypeId, string? Number, string State, DocumentPhase Phase, IReadOnlyList<DocumentSourceLine> Lines);

/// <summary>An item line in a <see cref="DocumentSourceState"/>.</summary>
/// <param name="Id">The line.</param>
/// <param name="Quantity">Its quantity.</param>
/// <param name="Taken">What issued documents took of it, with the transition; more than <paramref name="Quantity"/> when the type allows more.</param>
public sealed record DocumentSourceLine(Guid Id, decimal Quantity, decimal Taken);

/// <summary>What a validator sees: the document as it will be saved (lines, totals, problems of the core so far) and its type.</summary>
public sealed class DocumentValidationContext
{
    private readonly List<DocumentProblemDto> _problems;
    private readonly Func<string, object[], string> _text;
    private readonly Func<CancellationToken, Task<IReadOnlyList<DocumentSource>>> _sources;

    internal DocumentValidationContext(
        DocumentTypeDefinition type,
        DocumentDto document,
        LineStage stage,
        List<DocumentProblemDto> problems,
        Func<string, object[], string> text,
        Func<CancellationToken, Task<IReadOnlyList<DocumentSource>>> sources)
    {
        _sources = sources;
        Type = type;
        Document = document;
        Stage = stage;
        _problems = problems;
        _text = text;
    }

    /// <summary>The document type.</summary>
    public DocumentTypeDefinition Type { get; }

    /// <summary>The document as it will be saved (for a new one the id it will get).</summary>
    public DocumentDto Document { get; }

    /// <summary>Saving a draft or issuing.</summary>
    public LineStage Stage { get; }

    /// <summary>The problems so far.</summary>
    public IReadOnlyList<DocumentProblemDto> Problems => _problems;

    /// <summary>
    /// The documents this one was made from, one level back, with their state now (one query, only when asked). A rule may depend on them even when
    /// the one who acts may not read them; show nothing of them but the state.
    /// </summary>
    public Task<IReadOnlyList<DocumentSource>> SourcesAsync(CancellationToken ct = default) => _sources(ct);

    /// <summary>Adds a problem; its text is <paramref name="textKey"/> with <paramref name="args"/> in the language of the one who acts.</summary>
    /// <param name="code">The code, fixed and English (<c>&lt;module&gt;_…</c> is good practice).</param>
    /// <param name="textKey">The key of its text in the catalogue.</param>
    /// <param name="field">The field of the input; null for the whole document.</param>
    /// <param name="lineId">The line; null for the head.</param>
    /// <param name="blocking">Whether it stops the issue.</param>
    /// <param name="args">The values of the placeholders.</param>
    public void Add(string code, string textKey, string? field = null, Guid? lineId = null, bool blocking = true, params object[] args)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(textKey);
        _problems.Add(new DocumentProblemDto(code, field, lineId, blocking, _text(textKey, args)));
    }
}

/// <summary>
/// The handler of one document type (<see cref="DocumentManifest.DocumentType{THandler}"/>): hears every transition of its documents in the
/// transaction of the change, also the one the core makes itself when counter documents took a document back completely (action
/// <see cref="DocumentTransitionContext.CounterAction"/>). It publishes the events of its module (<see cref="DocumentTransitionContext.Publish"/>)
/// and writes its own tables on <see cref="DocumentTransitionContext.Connection"/> in <see cref="DocumentTransitionContext.Transaction"/>.
/// It throws to refuse: nothing of the transition is saved.
/// </summary>
public interface IDocumentTypeHandler
{
    /// <summary>A document of the type changed its state.</summary>
    Task OnTransitionAsync(DocumentTransitionContext context, CancellationToken ct);

    /// <summary>
    /// A counter document was issued that takes back a part of a document of the type (<see cref="DocumentTransitionContext.Counter"/>): the document
    /// stays as it is, action <see cref="DocumentTransitionContext.CounterPartAction"/>. A module that keeps what is open of it writes it here (V-09).
    /// When nothing is left of it, the core cancels it instead and <see cref="OnTransitionAsync"/> hears that.
    /// </summary>
    Task OnPartCounteredAsync(DocumentTransitionContext context, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// A draft of the type was made or changed, whichever way: the module keeps what belongs to it in the same transaction (W-04: which lines of orders an
    /// invoice bills). It throws to refuse: then nothing is saved.
    /// </summary>
    Task OnSavedAsync(DocumentDraftContext context, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>What a module sees of a draft of one of its types that was just saved (<see cref="IDocumentTypeHandler.OnSavedAsync"/>) or is held for it.</summary>
public sealed class DocumentDraftContext
{
    private readonly Action<string, int, object> _publish;
    private readonly Func<IReadOnlyCollection<Guid>, CancellationToken, Task<bool>> _name;

    internal DocumentDraftContext(
        DocumentTypeDefinition type,
        DocumentDto document,
        bool isNew,
        DbConnection connection,
        DbTransaction transaction,
        Action<string, int, object> publish,
        Func<IReadOnlyCollection<Guid>, CancellationToken, Task<bool>> name)
    {
        Type = type;
        Document = document;
        IsNew = isNew;
        Connection = connection;
        Transaction = transaction;
        _publish = publish;
        _name = name;
    }

    /// <summary>The document type.</summary>
    public DocumentTypeDefinition Type { get; }

    /// <summary>The draft as saved.</summary>
    public DocumentDto Document { get; }

    /// <summary>Whether it was just made.</summary>
    public bool IsNew { get; }

    /// <summary>The connection of the transaction.</summary>
    public DbConnection Connection { get; }

    /// <summary>The transaction: a module writes its own tables in it.</summary>
    public DbTransaction Transaction { get; }

    /// <summary>Whether something changed that the draft shows: its revision goes up.</summary>
    internal bool Touched { get; private set; }

    /// <summary>Says that what the module keeps about the draft changed: its revision goes up, so a client reads it again.</summary>
    public void Touch() => Touched = true;

    /// <summary>
    /// Says which issued documents the draft of a received paper is for, as <see cref="IDocuments.LinkSourcesAsync"/> does; the one who acts needs no right on
    /// them. They are held with the draft by every change of it from then on.
    /// </summary>
    public async Task NameSourcesAsync(IReadOnlyCollection<Guid> sources, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        if (await _name(sources, ct))
        {
            Touched = true;
        }
    }

    /// <summary>Puts an event into the outbox in the transaction (the module declares it in its manifest).</summary>
    public void Publish(string type, object payload, int version = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(payload);
        _publish(type, version, payload);
    }
}

/// <summary>What the handler of a document type hears.</summary>
public sealed class DocumentTransitionContext
{
    /// <summary>The action of the transition the core makes when counter documents took the document back completely.</summary>
    public const string CounterAction = "counter";

    /// <summary>The action <see cref="IDocumentTypeHandler.OnPartCounteredAsync"/> hears: a part of the document was taken back.</summary>
    public const string CounterPartAction = "counter.part";

    private readonly Action<string, int, object> _publish;

    internal DocumentTransitionContext(
        DocumentTypeDefinition type,
        DocumentDto document,
        DocumentTransition transition,
        string? reason,
        IReadOnlyList<Guid> sources,
        DbConnection connection,
        DbTransaction transaction,
        Action<string, int, object> publish,
        DocumentDto? counter = null)
    {
        Counter = counter;
        Type = type;
        Document = document;
        Transition = transition;
        Reason = reason;
        Sources = sources;
        Connection = connection;
        Transaction = transaction;
        _publish = publish;
    }

    /// <summary>The document type.</summary>
    public DocumentTypeDefinition Type { get; }

    /// <summary>The document after the transition (state, phase, number and hash as they will be saved).</summary>
    public DocumentDto Document { get; }

    /// <summary>The transition (from, to, effect).</summary>
    public DocumentTransition Transition { get; }

    /// <summary>The reason given with it.</summary>
    public string? Reason { get; }

    /// <summary>The documents this one was made from (its predecessors, one level), whose state the handler may want to follow.</summary>
    public IReadOnlyList<Guid> Sources { get; }

    internal Func<Guid, CancellationToken, Task<DocumentSourceState>>? ReadSource { get; init; }

    internal Func<Guid, string, CancellationToken, Task>? MoveSource { get; init; }

    /// <summary>
    /// One of <see cref="Sources"/> as it stands with this transition: its state, and what is taken of its lines (a delivery note moves its order to
    /// "delivered", W-02). The transition holds its row, so nobody changes it meanwhile.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="source"/> is none of <see cref="Sources"/>.</exception>
    public Task<DocumentSourceState> SourceAsync(Guid source, CancellationToken ct = default) =>
        (ReadSource ?? throw new InvalidOperationException("The context has no documents before."))(Known(source), ct);

    /// <summary>
    /// Gives one of <see cref="Sources"/> another state of the same phase, saved with the change; the one who acts needs no right on it, and no
    /// transition is heard for it. The state it has already changes nothing.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="source"/> is none of <see cref="Sources"/>, or its type has no such state in its phase.</exception>
    public Task MoveSourceAsync(Guid source, string state, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(state);
        return (MoveSource ?? throw new InvalidOperationException("The context has no documents before."))(Known(source), state, ct);
    }

    internal Func<Guid, string, CancellationToken, Task>? MoveCounter { get; init; }

    /// <summary>
    /// Gives another counter document of the same original another state of its phase, or only raises its revision when it has the state already: this one
    /// changed what is open of it (W-04: with the last part everything of an invoice settles). No transition is heard for it.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="counter"/> takes back another document, or its type has no such state in its phase.</exception>
    public Task MoveCounterAsync(Guid counter, string state, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(state);
        return (MoveCounter ?? throw new InvalidOperationException("The document takes nothing back."))(counter, state, ct);
    }

    internal Func<IReadOnlyCollection<Guid>, CancellationToken, Task<bool>>? NameSources { get; init; }

    /// <summary>What was found at an issue that does not stop it (<see cref="DocumentProblemDto.Blocking"/> false); empty for every other transition.</summary>
    public IReadOnlyList<DocumentProblemDto> Problems { get; init; } = [];

    /// <summary>
    /// Says at the issue of a received paper which issued documents it is for (<see cref="DocumentDraftContext.NameSourcesAsync"/>): goods that came since the
    /// draft was saved stand in its chain too. What the draft was for already is held; the documents that are added belong to one of those.
    /// </summary>
    public async Task NameSourcesAsync(IReadOnlyCollection<Guid> sources, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        _ = await (NameSources ?? throw new InvalidOperationException("The sources are named when a received paper is issued."))(sources, ct);
    }

    private Guid Known(Guid source) => Sources.Contains(source) ? source : throw new ArgumentException($"{source} is no document before {Document.Id}.", nameof(source));

    /// <summary>The counter document that was just issued, when it is what this is about (<see cref="CounterAction"/>, <see cref="CounterPartAction"/>); else null.</summary>
    public DocumentDto? Counter { get; }

    /// <summary>The state the handler gave the document with <see cref="MoveTo"/>; null for none.</summary>
    internal string? Moved { get; private set; }

    /// <summary>
    /// Gives the document another state of the same phase, saved with the change (an invoice of nothing is paid the moment it is issued, V-09). No
    /// transition is heard for it.
    /// </summary>
    /// <exception cref="ArgumentException">The type has no such state in the phase of the document.</exception>
    public void MoveTo(string state)
    {
        Moved = DocumentFollowContext.Within(Type, Document, state);
        Touched = true;
    }

    /// <summary>Whether something changed that the document shows although it stays as it is (<see cref="CounterPartAction"/>): its revision goes up.</summary>
    internal bool Touched { get; private set; }

    /// <summary>Says that what the module keeps about the document changed: its revision goes up, so a client reads it again.</summary>
    public void Touch() => Touched = true;

    /// <summary>The connection of the transaction.</summary>
    public DbConnection Connection { get; }

    /// <summary>The transaction of the change: a module writes its own tables in it.</summary>
    public DbTransaction Transaction { get; }

    /// <summary>Puts an event into the outbox in the transaction of the change (the module declares it in its manifest).</summary>
    public void Publish(string type, object payload, int version = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(payload);
        _publish(type, version, payload);
    }
}

/// <summary>
/// What a module sees while it writes what belongs to one of its issued documents (<see cref="IDocuments.FollowAsync"/>: the payments of an invoice):
/// the document as stored, its row and those before it held, the transaction for the tables of the module, and the state the document takes.
/// </summary>
public sealed class DocumentFollowContext
{
    private readonly Action<string, int, object> _publish;

    internal DocumentFollowContext(DocumentTypeDefinition type, DocumentDto document, DbConnection connection, DbTransaction transaction, Action<string, int, object> publish)
    {
        Type = type;
        Document = document;
        Connection = connection;
        Transaction = transaction;
        _publish = publish;
    }

    /// <summary>The document type.</summary>
    public DocumentTypeDefinition Type { get; }

    /// <summary>The document as stored.</summary>
    public DocumentDto Document { get; }

    /// <summary>The connection of the transaction.</summary>
    public DbConnection Connection { get; }

    /// <summary>The transaction: the tables of the module and the state of the document change together or not at all.</summary>
    public DbTransaction Transaction { get; }

    /// <summary>The state given with <see cref="MoveTo"/>; null for none.</summary>
    internal string? Moved { get; private set; }

    /// <summary>Whether something changed that the document shows: its revision goes up, so a client reads it again.</summary>
    internal bool Changed { get; private set; }

    /// <summary>Gives the document another state of the same phase. No transition is heard for it.</summary>
    /// <exception cref="ArgumentException">The type has no such state in the phase of the document.</exception>
    public void MoveTo(string state)
    {
        Moved = Within(Type, Document, state);
        Changed = true;
    }

    /// <summary>Says that what the module keeps about the document changed: the revision of the document goes up.</summary>
    public void Touch() => Changed = true;

    /// <summary>Puts an event into the outbox in the transaction (the module declares it in its manifest).</summary>
    public void Publish(string type, object payload, int version = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(payload);
        _publish(type, version, payload);
    }

    internal static string Within(DocumentTypeDefinition type, DocumentDto document, string state) =>
        type.Flow.State(state) is { } found && found.Phase == document.Phase
            ? found.Key
            : throw new ArgumentException($"The document type '{type.Id}' has no state '{state}' of the phase {document.Phase}.", nameof(state));
}

/// <summary>
/// A step of every issue (<see cref="DocumentManifest.DocumentIssueStep{TStep}"/>): runs in the transaction of the issue after number and hash
/// are set (V-07 stores the PDF, V-08 the XML). A step that throws stops the issue: the document stays a draft and the number is not used.
/// </summary>
public interface IDocumentIssueStep
{
    /// <summary>The document is being issued.</summary>
    Task OnIssuingAsync(DocumentIssueContext context, CancellationToken ct);
}

/// <summary>What a step of the issue sees.</summary>
/// <param name="Type">The document type.</param>
/// <param name="Document">The document as it will be saved (number, seller, hash).</param>
/// <param name="Connection">The connection of the transaction.</param>
/// <param name="Transaction">The transaction of the issue.</param>
public sealed record DocumentIssueContext(DocumentTypeDefinition Type, DocumentDto Document, DbConnection Connection, DbTransaction Transaction)
{
    /// <summary>The document as the paper shows it: with its prices when a setting puts them there (<see cref="DocumentTypeDefinition.PaperPricesSetting"/>); only for the step that draws it.</summary>
    internal DocumentDto Paper { get; init; } = Document;
}

/// <summary>
/// Proposes the tax case of a line when an item is put on a document (<see cref="DocumentManifest.LineTaxCaseSource{TSource}"/>, E-01: a used piece is sold under the
/// margin scheme). Asked by the editor while its module is on; the first source that knows the item wins, a person may choose another case.
/// </summary>
public interface ILineTaxCaseSource
{
    /// <summary>
    /// The case for <paramref name="itemId"/> on <paramref name="input"/>, a document of <paramref name="type"/>; null when the line follows the document. A key
    /// the country of the company does not know is ignored.
    /// </summary>
    Task<string?> ProposeAsync(DocumentTypeDefinition type, DocumentInput input, Guid itemId, CancellationToken ct);
}

/// <summary>Data of a company laid over its tax profile (<see cref="ITaxProfileSource"/>).</summary>
/// <param name="Rates">Rates that win over those of the profile in their period; none of them overlaps another one.</param>
/// <param name="Cases">Cases to add or replace (key).</param>
/// <param name="UsesOss">Whether the company uses the one-stop shop; null says nothing.</param>
public sealed record TaxProfileData(IReadOnlyList<TaxRate> Rates, IReadOnlyList<TaxCase> Cases, bool? UsesOss = null)
{
    /// <summary>The notes on documents in the words of the company, every wording it ever had (<see cref="TaxProfile.OwnNotes"/>).</summary>
    public IReadOnlyDictionary<string, TaxNote>? Notes { get; init; }
}

/// <summary>A source of tax data of the company of the one who acts (S-01), laid over the profile of its country (<see cref="TaxProfile.WithOwn"/>).</summary>
public interface ITaxProfileSource
{
    /// <summary>The data for the company of the one who acts, over <paramref name="profile"/>.</summary>
    Task<TaxProfileData> DataAsync(TaxProfile profile, CancellationToken ct);
}

/// <summary>The tax profile of the company of the one who acts (V-04).</summary>
public interface ITaxProfiles
{
    /// <summary>The profile of the company's country (Germany when MatBiz has none for it) with the data of every <see cref="ITaxProfileSource"/> over it.</summary>
    Task<TaxProfile> ForCompanyAsync(CancellationToken ct = default);

    /// <summary>
    /// The rates a stored price (of an item, a condition) is turned with between net and gross on <paramref name="day"/>, 0 for a small business: the one source of every such conversion (R-07).
    /// </summary>
    Task<PriceRates> PriceRatesAsync(DateOnly day, CancellationToken ct = default);

    /// <summary>
    /// The situation of a document for the tax engine: the company (small business, VAT id, one-stop shop) and the snapshot of the partner
    /// (country, business, VAT id).
    /// </summary>
    Task<TaxSituation> SituationAsync(TaxDirection direction, DocumentPartyDto? partner, SupplyKind supply = SupplyKind.Goods, CancellationToken ct = default);
}
