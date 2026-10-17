using MatBiz.Modules.Transfer.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Transfer.Pages;

/// <summary>Step 1 of an import: what is imported, and the file.</summary>
[RequirePermission(TransferModule.Permissions.Import)]
[RequestFormLimits(MultipartBodyLengthLimit = 12L * 1024 * 1024)]
[RequestSizeLimit(12L * 1024 * 1024)]
public sealed class ImportModel(TransferService transfer) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public string? Target { get; set; }

    [BindProperty]
    public IFormFile? Attachment { get; set; }

    public string? Error { get; private set; }

    public List<SelectListItem> Targets { get; private set; } = [];

    public void OnGet() => Prepare();

    public async Task<IActionResult> OnPostAsync()
    {
        if (Attachment is null)
        {
            Error = "Bitte wähle eine CSV-Datei.";
            Prepare();
            return Page();
        }

        await using var content = Attachment.OpenReadStream();
        var (job, error) = await transfer.UploadAsync(Target ?? string.Empty, Attachment.FileName, content, HttpContext.RequestAborted);
        if (job is null)
        {
            Error = error;
            Prepare();
            return Page();
        }

        return Redirect($"/transfer/Job?id={job.Id}");
    }

    private void Prepare()
    {
        ViewData["Width"] = "narrow";
        ViewData["ActiveHref"] = "/transfer";
        Head("Datei importieren", "Schritt 1 von 3: Ziel und Datei", ("Daten", null), ("Import & Export", "/transfer"), ("Importieren", null));
        Targets = [.. transfer.Targets.Select(t => new SelectListItem($"{t.Label} ({transfer.ModuleName(t.ModuleId)})", t.Type))];
    }
}
