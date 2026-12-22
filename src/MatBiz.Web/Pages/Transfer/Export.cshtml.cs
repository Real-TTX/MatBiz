using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Transfer;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Pages.Transfer;

/// <summary>
/// The download of a source as CSV (<c>/transfer/export?type=</c>, K-21), never a page: always as an attachment (<see cref="FileDownload"/>). With
/// the names of its list in the address (<c>q</c>, the filters, <c>sort</c>, <c>dir</c>; what <see cref="ListExport.Href"/> builds) the export takes
/// the rows the list shows, without pages; without them every row.
/// </summary>
[RequireRight(KernelRights.TransferExport)]
public sealed class ExportModel(ITransfers transfers) : PageModel
{
    /// <summary>The source.</summary>
    [BindProperty(SupportsGet = true, Name = "type")]
    public string? Type { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(Type) || await transfers.SourceAsync(Type, ct) is null)
        {
            return NotFound();
        }

        ListRequest? query = null;
        if (await transfers.ExportListAsync(Type, ct) is { } definition)
        {
            var request = ListRequests.Read(Request, definition);
            query = request.Stated ? request : null;
        }

        try
        {
            var file = await transfers.ExportAsync(Type, query, ct);
            FileDownload.Prepare(Response, file);
            return File(file.Content, file.ContentType);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
    }
}
