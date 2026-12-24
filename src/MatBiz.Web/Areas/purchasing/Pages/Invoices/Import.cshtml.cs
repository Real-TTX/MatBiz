using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Web.Areas.Purchasing.Pages.Invoices;

/// <summary>
/// "Rechnung hochladen" (<c>/purchasing/Invoices/Import</c>): the file of a supplier becomes a draft with what could be read, opened with what the checks found. A
/// file that came in before opens the document it has.
/// </summary>
[RequireRight(PurchasingRights.InvoicesWrite)]
[RequestSizeLimit(KernelFileOptions.RequestLimitBytes)]
[RequestFormLimits(MultipartBodyLengthLimit = KernelFileOptions.RequestLimitBytes)]
public sealed class ImportModel(IncomingInvoiceService invoices, KernelFileOptions options, IBizHost host) : PurchasingPage(host)
{
    /// <summary>The file (field <c>file</c>).</summary>
    [BindProperty(Name = "file")]
    public IFormFile? Upload { get; set; }

    /// <summary>The limit of a file in MB.</summary>
    public int MaxSizeMb => (int)Math.Min(options.MaxSizeMbClamped, IncomingInvoiceService.MaxFile / 1024 / 1024);

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (Upload is not { } file)
        {
            AddError("file", Text.T("purchasing.Error.FileRequired"));
            return Page();
        }

        try
        {
            await using var stream = file.OpenReadStream();
            var import = await invoices.ImportAsync(new FileUpload(file.FileName, file.Length, stream), ct: ct);
            Flash(Text.T(import.AlreadyThere ? "purchasing.Import.AlreadyThere" : import.Read is null ? "purchasing.Import.Kept" : "purchasing.Import.Done"));
            return Redirect(Has(PurchasingRights.InvoicesRead) ? SupplierInvoiceView.Href(import.Document.TypeId, import.Document.Id) : "/");
        }
        catch (BizException ex) when (ex.Code is not ("forbidden" or "no_company"))
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return Page();
        }
    }
}
