using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Records;
using MatBiz.Web.Files;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Web.Documents;

/// <summary>
/// The view of a document (V-05): the document as it is (read only), its chain (predecessors, successors, counter documents), the actions its
/// state allows (a reason in a small form where the action needs one), "Als … übernehmen" for the types that take it over while something is open
/// for them, the history and what other modules add to it (<c>_RecordActions</c>, <c>_RecordTabs</c>: to every document, and to the kind of record
/// its type names, <c>DocumentTypeDefinition.RecordType</c>), whose attachments are a tab (<c>?tab=attachments</c>). A module's page inherits it and
/// names <see cref="DocumentPageModel.TypeId"/>.
/// </summary>
/// <param name="services">The services of the scope of the request.</param>
public abstract class DocumentViewPage(IServiceProvider services) : DocumentPageModel(services)
{
    /// <summary>The handler that takes a document over (<see cref="OnPostSuccessorAsync"/>).</summary>
    public const string DefaultSuccessorHandler = "Successor";

    /// <summary>The value of <see cref="Tab"/> for the attachments.</summary>
    public const string AttachmentsTab = "attachments";

    /// <summary>The document.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The tab: <see cref="AttachmentsTab"/>, else the document itself.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    /// <summary>What the partials draw.</summary>
    public DocumentDetailsView View { get; private set; } = null!;

    /// <summary>
    /// The handler of the buttons "Als … übernehmen" (form field <c>target</c>): a module whose way into the next document does more than the core
    /// (an offer is accepted with it) names its own.
    /// </summary>
    protected virtual string SuccessorHandler => DefaultSuccessorHandler;

    /// <summary>The sign on the tab of the document: the one of its entry in the menu.</summary>
    protected virtual string Icon => "file-text";

    /// <summary>Whether the document in its state may be taken over into <paramref name="target"/>; the core has checked that something is open for it.</summary>
    protected virtual bool OffersSuccessor(DocumentDto document, DocumentTypeDto type, DocumentTypeDto target) => true;

    /// <summary>Whether the first page of the paper stands below the lines (V-09: an invoice is what its paper says).</summary>
    protected virtual bool ShowsPaper => false;

    /// <summary>A card of the module in the side, below the actions (V-09: paid and open); null for none.</summary>
    protected virtual Task<DocumentPanel?> PanelAsync(DocumentDto document, CancellationToken ct) => Task.FromResult<DocumentPanel?>(null);

    /// <summary>A card of the module before the head (W-04: what the checks of an invoice of a supplier found); null for none.</summary>
    protected virtual Task<DocumentPanel?> LeadAsync(DocumentDto document, CancellationToken ct) => Task.FromResult<DocumentPanel?>(null);

    /// <summary>The actions of the state as this page offers them (W-04: no approval while something is missing); all of them by default. The core checks again.</summary>
    protected virtual Task<IReadOnlyList<DocumentActionDto>> StateActionsAsync(DocumentDto document, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Task.FromResult(document.Actions);
    }

    /// <summary>What the module says of the lines, by their ids (W-04: how each fits its order); nothing by default.</summary>
    protected virtual Task<IReadOnlyDictionary<Guid, DocumentLineMark>> LineMarksAsync(DocumentDto document, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<Guid, DocumentLineMark>>(new Dictionary<Guid, DocumentLineMark>());

    /// <summary>Where the file is that a paper of a partner came in with (W-04); null for none.</summary>
    protected virtual string? OriginalHref(DocumentDto document) => null;

    /// <summary>The actions of the module's own buttons beside those of the state (<c>_RecordActions</c>); none by default.</summary>
    protected virtual Task<IReadOnlyList<RecordActionDto>> OwnActionsAsync(DocumentDto document, CancellationToken ct) => Task.FromResult<IReadOnlyList<RecordActionDto>>([]);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        try
        {
            return await ShowAsync(ct) ?? Page();
        }
        catch (BizException ex) when (Refusal(ex) is { } refused)
        {
            return refused;
        }
    }

    /// <summary>Takes the action <paramref name="action"/> with the revision the page showed (and the reason, when it needs one).</summary>
    public async Task<IActionResult> OnPostActionAsync(string? action, long? revision, string? reason, CancellationToken ct)
    {
        try
        {
            if (await TypeAsync(ct) is not { } type)
            {
                return RefuseType();
            }

            var document = await Documents.GetAsync(Id, ct);
            if (document is null || document.TypeId != TypeId)
            {
                return NotFound();
            }

            var done = await Documents.TransitionAsync(Id, action ?? string.Empty, revision, string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), ct);
            Flash(T("doc.View.ActionDone", done.StateLabel ?? done.State));
            return Redirect(ListHref(type) + "/Details?id=" + Id);
        }
        catch (BizException ex) when (Refusal(ex) is { } refused)
        {
            return refused;
        }
        catch (DocumentProblemsException ex)
        {
            foreach (var problem in ex.Problems)
            {
                AddError(null, problem.Text);
            }

            return await ShowAsync(ct) ?? Page();
        }
        catch (BizException ex)
        {
            AddError(ex.Field is "reason" or "Reason" ? "reason" : null, T(ex.TextKey, [.. ex.Args]));
            return await ShowAsync(ct) ?? Page();
        }
    }

    /// <summary>Takes the document over into a new draft of <paramref name="target"/> (a type that names this one as predecessor) and opens it.</summary>
    public virtual async Task<IActionResult> OnPostSuccessorAsync(string? target, CancellationToken ct)
    {
        try
        {
            var types = await Documents.TypesAsync(ct);
            if (types.FirstOrDefault(t => t.Id == target && t.Predecessors.Contains(TypeId)) is not { } into)
            {
                return NotFound();
            }

            var made = await Documents.CreateSuccessorAsync(new SuccessorInput(into.Id, [Id]), ct);
            return into.PagePath is { } path ? Redirect(path + "/Edit?id=" + made.Id) : Redirect(ListHref(types.First(t => t.Id == TypeId)) + "/Details?id=" + Id);
        }
        catch (BizException ex) when (Refusal(ex) is { } refused)
        {
            return refused;
        }
        catch (BizException ex)
        {
            AddError(null, T(ex.TextKey, [.. ex.Args]));
            return await ShowAsync(ct) ?? Page();
        }
    }

    /// <summary>Draws the page again after a post that was refused; the module's own handlers end with it too.</summary>
    protected async Task<IActionResult> ShowAgainAsync(CancellationToken ct) => await ShowAsync(ct) ?? Page();

    private async Task<IActionResult?> ShowAsync(CancellationToken ct)
    {
        if (await TypeAsync(ct) is not { } type)
        {
            return RefuseType();
        }

        var document = await Documents.GetAsync(Id, ct);
        if (document is null || document.TypeId != TypeId)
        {
            return NotFound();
        }

        document = document with { Actions = await StateActionsAsync(document, ct) };
        var types = await Documents.TypesAsync(ct);
        var record = new RecordRef(DocumentRecord.Type, Id);
        var contributions = Service<IRecordContributions>();
        var list = ListHref(type);
        var href = list + "/Details?id=" + Id;

        // what the document is for other modules: the kind of record its type names (attachments, tabs, actions; what is offered on every document comes with it),
        // else a document
        var own = type.RecordType is { } kind ? new RecordRef(kind, Id) : null;
        var attachments = Tab == AttachmentsTab && own is not null && (await Service<IAttachments>().RightsAsync(own, ct)).CanRead
            ? await AttachmentsView.LoadAsync(Service<IAttachments>(), Service<KernelFileOptions>(), own, href + "&tab=" + AttachmentsTab, ct)
            : null;

        View = new DocumentDetailsView
        {
            Type = type,
            Document = document,
            Totals = DocumentTotalsView.Of(document, Language),
            Chain = await Documents.ChainAsync(Id, ct),
            Types = types.ToDictionary(t => t.Id),
            Language = Language,
            HomeCountry = document.Seller?.Country ?? (await Service<ICompanyReader>().CurrentAsync(ct)).Country,
            Href = href,
            ListHref = list,
            EditHref = list + "/Edit?id=" + Id,
            Successors = await SuccessorsAsync(document, type, types, ct),
            SuccessorHandler = SuccessorHandler,
            Attachments = attachments,
            History = await Service<AuditTrail>().HistoryAsync(record, new PageQuery(1, 50), ct),
            Panel = await PanelAsync(document, ct),
            Lead = await LeadAsync(document, ct),
            LineMarks = await LineMarksAsync(document, ct),
            LineChoices = await ChoicesAsync(type.LineFields, document.Lines.Select(l => l.Fields), ct),
            OriginalHref = type.IsReceived ? OriginalHref(document) : null,
            Dispatch = type.CanBeSent && document.IssuedAt is not null && DocumentDispatchService.Latest(await Service<DocumentDispatchService>().ListAsync(Id, ct)) is { } last ? DispatchView.Line(last) : null,
            ShowsPaper = ShowsPaper,
            FieldChoices = await ChoicesAsync(type.Fields, [document.Fields], ct),
            RecordActions = [.. await OwnActionsAsync(document, ct), .. await contributions.ActionsAsync(own ?? record, ct)],
            Tabs = await RecordView.TabsAsync(contributions, own ?? record, [new RecordTabDto("doc.view", type.Name, Icon, href)], attachments is null ? "doc.view" : "doc.attachments", ct),
        };
        return null;
    }

    /// <summary>The types the document can be taken over into now: issued, the person may write them, the module offers it and something is open.</summary>
    private async Task<IReadOnlyList<DocumentTypeDto>> SuccessorsAsync(DocumentDto document, DocumentTypeDto type, IReadOnlyList<DocumentTypeDto> types, CancellationToken ct)
    {
        if (document.Phase != DocumentPhase.Issued || document.Kind != DocumentKind.Regular)
        {
            return [];
        }

        var offered = new List<DocumentTypeDto>();
        foreach (var target in types.Where(t => t.Predecessors.Contains(TypeId) && t.CanWrite && OffersSuccessor(document, type, t)))
        {
            if ((await Documents.OpenQuantitiesAsync(document.Id, target.Id, ct)).Any(q => q.Open != 0m))
            {
                offered.Add(target);
            }
        }

        return offered;
    }
}
