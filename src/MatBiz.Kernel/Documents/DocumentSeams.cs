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
}

/// <summary>What the handler of a document type hears.</summary>
public sealed class DocumentTransitionContext
{
    /// <summary>The action of the transition the core makes when counter documents took the document back completely.</summary>
    public const string CounterAction = "counter";

    private readonly Action<string, int, object> _publish;

    internal DocumentTransitionContext(
        DocumentTypeDefinition type,
        DocumentDto document,
        DocumentTransition transition,
        string? reason,
        IReadOnlyList<Guid> sources,
        DbConnection connection,
        DbTransaction transaction,
        Action<string, int, object> publish)
    {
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
public sealed record DocumentIssueContext(DocumentTypeDefinition Type, DocumentDto Document, DbConnection Connection, DbTransaction Transaction);

/// <summary>Data of a company laid over its tax profile (<see cref="ITaxProfileSource"/>).</summary>
/// <param name="Rates">Rates to add or replace (country, class and start).</param>
/// <param name="Cases">Cases to add or replace (key).</param>
/// <param name="UsesOss">Whether the company uses the one-stop shop; null says nothing.</param>
public sealed record TaxProfileData(IReadOnlyList<TaxRate> Rates, IReadOnlyList<TaxCase> Cases, bool? UsesOss = null);

/// <summary>A source of tax data of the company of the one who acts (S-01), laid over the profile of its country (<see cref="TaxProfile.With"/>).</summary>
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
    /// The situation of a document for the tax engine: the company (small business, VAT id, one-stop shop) and the snapshot of the partner
    /// (country, business, VAT id).
    /// </summary>
    Task<TaxSituation> SituationAsync(TaxDirection direction, DocumentPartyDto? partner, SupplyKind supply = SupplyKind.Goods, CancellationToken ct = default);
}
