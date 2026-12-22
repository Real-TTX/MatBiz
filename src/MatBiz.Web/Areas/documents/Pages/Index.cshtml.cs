using MatBiz.Contracts.Filing;
using MatBiz.Documents;
using MatBiz.Documents.Business;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Documents.Pages;

/// <summary>
/// The documents of the company as a list (K-12): search over title, file name, description and tags, the filters kind and tag (and the custom
/// fields), saved views, the pager. "Hochladen" for whoever may write.
/// </summary>
[RequireRight(DocumentsModule.Read)]
public sealed class IndexModel(DocumentService documents, SavedViewService views, IBizHost host) : PageModel
{
    /// <summary>What the page draws: views, toolbar, rows, pager.</summary>
    public ListPage<FiledDocumentListItemDto> List { get; private set; } = null!;

    /// <summary>Whether the one who acts may upload.</summary>
    public bool CanWrite => host.Actor.Has(DocumentsModule.Write);

    public async Task OnGetAsync(CancellationToken ct)
    {
        var definition = await documents.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        var result = await documents.ListAsync(state.Request, ct);
        List = ListViews.Page(definition, state, result, "/documents");
    }
}
