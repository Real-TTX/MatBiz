using MatBiz.Contracts;
using MatBiz.Kernel.Files;
using MatBiz.Web.Files;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Pages.Files;

/// <summary>
/// The download of an attached file (<c>/Files/{id}</c>): only when it hangs on a record the actor may read, always as an attachment with
/// <c>nosniff</c> (<see cref="FileDownload"/>); 404 when there is no such file, 403 when the actor may not read any of its records.
/// </summary>
public sealed class DownloadModel(IAttachments attachments) : PageModel
{
    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct)
    {
        try
        {
            var file = await attachments.OpenFileAsync(id, ct);
            FileDownload.Prepare(Response, file);
            return new FileStreamResult(file.Content, file.ContentType);
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException)
        {
            return NotFound();
        }
    }
}
