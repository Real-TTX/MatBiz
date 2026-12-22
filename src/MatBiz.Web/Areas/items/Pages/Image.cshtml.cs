using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Items.Pages;

/// <summary>A picture of an item (<c>/items/Image?id=</c>), for the <c>img</c> of the pages: the bytes with <c>nosniff</c>; 404 when there is none.</summary>
[RequireRight(ItemsModule.Read)]
public sealed class ImageModel(ItemImageService images) : PageModel
{
    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct)
    {
        if (await images.OpenAsync(id, ct) is not { } file)
        {
            return NotFound();
        }

        FileDownload.Prepare(Response, file);
        return new FileStreamResult(file.Content, file.ContentType);
    }
}
