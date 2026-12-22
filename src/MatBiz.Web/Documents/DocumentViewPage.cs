using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Records;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Documents;

/// <summary>
/// The view of a document (V-05): the document as it is (read only), its chain (predecessors, successors, counter documents), the actions its
/// state allows (a reason in a small form where the action needs one), "Als … übernehmen" for the types that take it over, the history and what
/// other modules add to it (<c>_RecordActions</c>, <c>_RecordTabs</c>). A module's page inherits it and names <see cref="DocumentPageModel.TypeId"/>.
/// </summary>
/// <param name="services">The services of the scope of the request.</param>
public abstract class DocumentViewPage(IServiceProvider services) : DocumentPageModel(services)
{
    /// <summary>The document.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>What the partials draw.</summary>
    public DocumentDetailsView View { get; private set; } = null!;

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
    public async Task<IActionResult> OnPostSuccessorAsync(string? target, CancellationToken ct)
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

        var types = await Documents.TypesAsync(ct);
        var record = new RecordRef(DocumentRecord.Type, Id);
        var contributions = Service<IRecordContributions>();
        var list = ListHref(type);
        var href = list + "/Details?id=" + Id;
        View = new DocumentDetailsView
        {
            Type = type,
            Document = document,
            Totals = DocumentTotalsView.Of(document, Language),
            Chain = await Documents.ChainAsync(Id, ct),
            Types = types.ToDictionary(t => t.Id),
            Language = Language,
            Href = href,
            ListHref = list,
            EditHref = list + "/Edit?id=" + Id,
            Successors = document.Phase == DocumentPhase.Issued ? [.. types.Where(t => t.Predecessors.Contains(TypeId) && t.CanWrite)] : [],
            History = await Service<AuditTrail>().HistoryAsync(record, new PageQuery(1, 50), ct),
            RecordActions = await contributions.ActionsAsync(record, ct),
            Tabs = await RecordView.TabsAsync(contributions, record, [new RecordTabDto("doc.view", type.Name, "file-text", href)], "doc.view", ct),
        };
        return null;
    }
}
