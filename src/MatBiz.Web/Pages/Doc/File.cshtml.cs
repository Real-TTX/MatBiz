using MatBiz.Contracts;
using MatBiz.Kernel.Documents.Output;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Pages.Doc;

/// <summary>
/// The paper of a document for the browser (V-07; the client API takes no cookie): <c>/doc/File?id=&amp;kind=pdf</c> answers the PDF (a draft
/// drawn fresh with its stamp, an issued document the PDF stored at its issue), <c>&amp;kind=xml</c> the XML of an issued e-invoice (V-08; 404 for a
/// document without one), <c>/doc/File?handler=Preview&amp;id=&amp;page=</c> a page as PNG
/// (header <c>X-Page-Count</c>). Only through <see cref="IDocumentOutput"/>, which checks the right of the type and whether its module is on:
/// 404 for no such document or a module that is off, 403 without the right, 400 for a page or a resolution that is not there.
/// </summary>
public sealed class FileModel(IDocumentOutput output) : PageModel
{
    public async Task<IActionResult> OnGetAsync(Guid id, string? kind, CancellationToken ct)
    {
        if (kind is not (null or "" or "pdf" or "xml"))
        {
            return NotFound();
        }

        try
        {
            var file = kind == "xml" ? await output.XmlAsync(id, ct) : await output.PdfAsync(id, ct);
            Response.Headers.XContentTypeOptions = "nosniff";
            Response.Headers.CacheControl = "private, no-cache";
            return File(file.Content, file.ContentType, file.FileName);
        }
        catch (BizException ex)
        {
            return Refused(ex);
        }
    }

    // from the query only: "page" is also a route value of every Razor page (its own path), and that one would win
    public async Task<IActionResult> OnGetPreviewAsync(Guid id, [FromQuery(Name = "page")] int? page, int? dpi, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest();
        }

        try
        {
            var preview = await output.PreviewAsync(id, page ?? 1, dpi ?? 110, ct);
            Response.Headers["X-Page-Count"] = preview.PageCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Response.Headers.CacheControl = "private, no-cache";
            return File(preview.Content, "image/png");
        }
        catch (BizException ex)
        {
            return Refused(ex);
        }
    }

    private IActionResult Refused(BizException ex) => ex.Code switch
    {
        "forbidden" => StatusCode(StatusCodes.Status403Forbidden),
        "invalid" => BadRequest(),
        _ => NotFound(),
    };
}
