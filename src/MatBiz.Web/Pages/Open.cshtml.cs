using MatBiz.Contracts.Records;
using MatBiz.Kernel.Records;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Pages;

/// <summary>
/// <c>/Open/{type}/{id}</c> (K-13): goes to the page of a record of any module, so that notifications, mails and the desktop client can point to
/// a record without knowing the addresses of the modules. 404 when the record is not there for the one who acts (unknown kind, module off, no
/// right, another company).
/// </summary>
public sealed class OpenModel(IRecordLinks links) : PageModel
{
    public async Task<IActionResult> OnGetAsync(string type, Guid id, CancellationToken ct) =>
        await links.FindAsync(new RecordRef(type, id), ct) is { Href: { Length: > 0 } href } ? LocalRedirect(href) : NotFound();
}
