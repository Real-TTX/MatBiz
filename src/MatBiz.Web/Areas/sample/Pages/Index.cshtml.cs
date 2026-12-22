using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Transfer;
using MatBiz.Sample;
using MatBiz.Sample.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Sample.Pages;

/// <summary>
/// The notes of the sample module as a list (K-12): what every list page looks like. It asks the service for the definition and a page of
/// DTOs, the saved views of the person fill what the address leaves open; search, filters, sort and paging happen in the service.
/// </summary>
[RequireRight(SampleModule.NotesRead)]
public sealed class IndexModel(SampleService notes, SavedViewService views, ITransfers transfers) : PageModel
{
    /// <summary>What the page draws: views, toolbar, rows, pager.</summary>
    public ListPage<SampleNoteDto> List { get; private set; } = null!;

    public async Task OnGetAsync(CancellationToken ct)
    {
        var definition = await notes.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        var result = await notes.ListAsync(state.Request, ct);

        // K-21: "Exportieren" with what the list shows, when the person may export the notes
        var export = await ListExport.HrefAsync(transfers, NoteImport.Type, state.Request, ct);
        List = ListViews.Page(definition, state, result, "/sample", export);
    }
}
