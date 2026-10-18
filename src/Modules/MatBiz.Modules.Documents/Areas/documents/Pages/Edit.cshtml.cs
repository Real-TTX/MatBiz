using System.ComponentModel.DataAnnotations;
using MatBiz.Modules.Documents.Data;
using MatBiz.Modules.Documents.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Documents.Pages;

/// <summary>Changes what describes a document (title, kind, tags, description) and deletes it; new files go in as versions on the details page.</summary>
[RequirePermission(DocumentsModule.Permissions.Write)]
public sealed class EditModel(DocumentService documents, IPlatformContext platform, ICustomFields customFields) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Titel")]
        public string? Title { get; set; }

        [Display(Name = "Art")]
        public DocumentKind Kind { get; set; }

        [Display(Name = "Beschreibung")]
        public string? Description { get; set; }

        [Display(Name = "Schlagwörter")]
        public string? Tags { get; set; }
    }

    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public Document Document { get; private set; } = null!;

    public CustomFieldForm CustomForm { get; private set; } = new(DocumentsModule.Records.Document, []);

    public bool CanDelete => platform.Has(DocumentsModule.Permissions.Delete);

    public List<SelectListItem> Kinds { get; } = Options.Of<DocumentKind>(Labels.Of);

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadAsync())
        {
            return NotFound();
        }

        Input = new InputModel { Title = Document.Title, Kind = Document.Kind, Description = Document.Description, Tags = string.Join(", ", Document.Tags) };
        CustomForm = await customFields.FormAsync(DocumentsModule.Records.Document, Document.CustomValues, null, null, HttpContext.RequestAborted);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var input = new DocumentInput
        {
            Title = Input.Title, Kind = Input.Kind, Description = Input.Description,
            Tags = (Input.Tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            CustomPost = CustomFieldPost.Read(Request.Form),
        };
        var result = await documents.UpdateAsync(Id, input, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            if (result.Errors.ContainsKey(string.Empty) || !await LoadAsync())
            {
                return NotFound();
            }

            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal) ? field : "Input." + field, message);
            }

            CustomForm = await customFields.FormAsync(DocumentsModule.Records.Document, Document.CustomValues, CustomFieldPost.Read(Request.Form),
                result.Errors.Where(e => e.Key.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal)).ToDictionary(e => e.Key[CustomFieldPost.Prefix.Length..], e => e.Value),
                HttpContext.RequestAborted);
            return Page();
        }

        Flash($"{result.Value!.Title} ist gespeichert.");
        return Redirect($"/documents/Details?id={Id}");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (!CanDelete)
        {
            return Forbid();
        }

        if (await documents.DeleteAsync(Id, HttpContext.RequestAborted))
        {
            Flash("Das Dokument ist gelöscht.");
        }

        return Redirect("/documents");
    }

    private async Task<bool> LoadAsync()
    {
        if (await documents.FindAsync(Id, HttpContext.RequestAborted) is not { } document)
        {
            return false;
        }

        Document = document;
        ViewData["ActiveHref"] = "/documents";
        Head(document.Title, document.FileName, ("Dokumente", "/documents"), (document.Title, $"/documents/Details?id={Id}"), ("Bearbeiten", null));
        return true;
    }
}
