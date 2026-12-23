using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Transfer;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Documents;

/// <summary>
/// The list of the documents of a type (V-05, K-12): search in number, subject, reference and contact; filters state, contact (the one the address
/// names, <c>?contact=</c>, or the saved view; one nobody knows finds nothing) and period; orders date, number and amount; saved views. A module's page inherits it and names
/// <see cref="DocumentPageModel.TypeId"/>; its module registers the list with <c>services.AddDocumentList(typeId, href)</c>.
/// </summary>
/// <param name="services">The services of the scope of the request.</param>
public abstract class DocumentListPage(IServiceProvider services) : DocumentPageModel(services)
{
    /// <summary>What the page draws: views, toolbar, rows, pager.</summary>
    public ListPage<DocumentListItem> List { get; private set; } = null!;

    /// <summary>The type.</summary>
    public DocumentTypeDto Type { get; private set; } = null!;

    /// <summary>The address of the list (and of its editor: <c>…/Edit</c>, view: <c>…/Details</c>).</summary>
    public string Href { get; private set; } = string.Empty;

    /// <summary>The filters of the module beside those of every document (<see cref="DocumentLists.OpenFilter"/>); the same ones it registers its list with.</summary>
    protected virtual IReadOnlyList<Contracts.Lists.FilterDefinitionDto> Filters(IReadOnlyList<DocumentTypeDto> types) => [];

    /// <summary>The text of the empty list when the module has a better one than "Noch kein Beleg der Art …"; null for that one.</summary>
    protected virtual string? EmptyKey => null;

    /// <summary>The CSV source of the list (<c>IExportSource.Type</c>, W-03): its page offers "Exportieren" to whoever may; null for none.</summary>
    protected virtual string? ExportType => null;

    /// <summary>What the empty list says.</summary>
    public string EmptyTitle => EmptyKey is { } key ? T(key) : T("doc.List.Empty.Title", Type.Name);

    /// <summary>What the button for a new document says: "Neu: …", or only the name of the type beside the plus (W-03).</summary>
    public virtual string NewLabel => T("doc.List.New", Type.Name);

    /// <summary>The names of the states of the type.</summary>
    public IReadOnlyDictionary<string, DocumentStateDto> States { get; private set; } = new Dictionary<string, DocumentStateDto>();

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await TypeAsync(ct) is not { } type)
        {
            return RefuseType();
        }

        try
        {
            Type = type;
            Href = ListHref(type);
            States = type.States.ToDictionary(s => s.Key);

            // the contact of the address or of the saved view filters, also one nobody knows (then nothing is found); its name is offered
            var more = Filters(await Documents.TypesAsync(ct));
            var definition = DocumentLists.Definition(type, Language, more: more);
            var state = await Service<SavedViewService>().ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
            if (Guid.TryParse(state.Request.Filters.GetValueOrDefault(DocumentLists.ContactFilter), out var chosen))
            {
                var found = Service<IContactReader>().Available ? await Service<IContactReader>().FindAsync(chosen, ct) : null;
                definition = DocumentLists.Definition(type, Language, (chosen, found?.Name ?? T("doc.List.UnknownContact")), more);
            }
            else
            {
                // without a contact the toolbar offers no empty choice of one
                definition = definition with { Filters = [.. definition.Filters.Where(f => f.Options.Count > 0)] };
            }

            var today = await Service<ICompanyClock>().TodayAsync(ct);
            var page = await Documents.ListAsync(DocumentLists.Query(TypeId, state.Request, definition, today), ct);
            var export = ExportType is { } source ? await ListExport.HrefAsync(Service<ITransfers>(), source, state.Request, ct) : null;
            List = ListViews.Page(definition, state, DocumentLists.Result(page), Href, export);
            return Page();
        }
        catch (BizException ex) when (Refusal(ex) is { } refused)
        {
            return refused;
        }
    }
}
