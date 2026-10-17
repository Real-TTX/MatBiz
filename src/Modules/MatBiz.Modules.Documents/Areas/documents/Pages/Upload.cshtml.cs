using System.ComponentModel.DataAnnotations;
using MatBiz.Modules.Documents.Data;
using MatBiz.Modules.Documents.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Documents.Pages;

/// <summary>Uploads a new document: the file and what it is. Without a title the file name is the title.</summary>
[RequirePermission(DocumentsModule.Permissions.Write)]
[RequestFormLimits(MultipartBodyLengthLimit = 100L * 1024 * 1024)]
[RequestSizeLimit(100L * 1024 * 1024)]
public sealed class UploadModel(DocumentService documents) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Titel")]
        public string? Title { get; set; }

        [Display(Name = "Art")]
        public DocumentKind Kind { get; set; } = DocumentKind.Other;

        [Display(Name = "Beschreibung")]
        public string? Description { get; set; }

        [Display(Name = "Schlagwörter")]
        public string? Tags { get; set; }
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    [BindProperty]
    public IFormFile? Attachment { get; set; }

    public List<SelectListItem> Kinds { get; } = Options.Of<DocumentKind>(Labels.Of);

    public string Accept => documents.Accept;

    public long MaxMegabytes => documents.MaxBytes / 1024 / 1024;

    public void OnGet() => Prepare();

    public async Task<IActionResult> OnPostAsync()
    {
        await using var content = Attachment?.OpenReadStream();
        var input = new DocumentInput
        {
            Title = Input.Title, Kind = Input.Kind, Description = Input.Description,
            Tags = (Input.Tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        };
        var result = await documents.CreateAsync(input, Attachment is null ? null : new Upload(Attachment.FileName, Attachment.Length, content!), null, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field == "File" ? "File" : "Input." + field, message);
            }

            Prepare();
            return Page();
        }

        Flash($"{result.Value!.Title} ist hochgeladen.");
        return Redirect($"/documents/Details?id={result.Value.Id}");
    }

    private void Prepare()
    {
        ViewData["Width"] = "narrow";
        ViewData["ActiveHref"] = "/documents";
        Head("Dokument hochladen", null, ("Dokumente", "/documents"), ("Hochladen", null));
    }
}
