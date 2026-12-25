using MatBiz.Contracts;
using MatBiz.Contracts.Pos;
using MatBiz.Kernel.Hosting;
using MatBiz.Pos.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pos.Pages.Sales;

/// <summary>A sale with everything on its receipt (<c>/pos/Sales/Details?id=</c>), and the receipt as a PDF.</summary>
[RequireRight(PosRights.Read)]
public sealed class DetailsModel(SaleService sales, IBizHost host) : PosPage(host)
{
    /// <summary>The sale.</summary>
    public PosSaleDto Sale { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct)
    {
        if (await sales.FindAsync(id, ct) is not { } sale)
        {
            return NotFound();
        }

        Sale = sale;
        return Page();
    }

    /// <summary>The receipt, shown by the browser: from there it goes to the printer.</summary>
    public async Task<IActionResult> OnGetReceiptAsync(Guid id, CancellationToken ct)
    {
        try
        {
            var file = await sales.ReceiptPdfAsync(id, ct);
            Response.Headers.ContentDisposition = "inline; filename=\"" + string.Concat(file.FileName.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')) + "\"";
            return File(file.Content, file.ContentType);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
    }
}
