using MatBiz.Modules.Documents.Data;
using MatBiz.Modules.Documents.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Documents.Pages;

/// <summary>A document: what it is, its versions (each one can be downloaded), and a new version for those who may write.</summary>
[RequirePermission(DocumentsModule.Permissions.Read)]
[RequestFormLimits(MultipartBodyLengthLimit = 100L * 1024 * 1024)]
[RequestSizeLimit(100L * 1024 * 1024)]
public sealed class DetailsModel(DocumentService documents, IPlatformContext platform, IUserDirectory users, ICustomFields customFields) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty]
    public IFormFile? Attachment { get; set; }

    [BindProperty]
    public string? Comment { get; set; }

    public Document Document { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplay> CustomValues { get; private set; } = [];

    public IReadOnlyDictionary<long, string> Names { get; private set; } = new Dictionary<long, string>();

    public bool CanWrite => platform.Has(DocumentsModule.Permissions.Write);

    public string Accept => documents.Accept;

    public long MaxMegabytes => documents.MaxBytes / 1024 / 1024;

    public string? FileError { get; private set; }

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    /// <summary>The file of a version (the current one without <paramref name="version"/>), always as an attachment: a browser never runs it.</summary>
    public async Task<IActionResult> OnGetDownloadAsync(int? version)
    {
        if (await documents.OpenAsync(Id, version, HttpContext.RequestAborted) is not { } file)
        {
            return NotFound();
        }

        Response.Headers.ETag = "\"" + file.Sha256 + "\"";
        return File(file.Content, file.ContentType, file.FileName);
    }

    public async Task<IActionResult> OnPostVersionAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        await using var content = Attachment?.OpenReadStream();
        var result = await documents.AddVersionAsync(Id, Attachment is null ? null : new Upload(Attachment.FileName, Attachment.Length, content!), Comment, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            if (result.Errors.ContainsKey(string.Empty) || !await LoadAsync())
            {
                return NotFound();
            }

            FileError = result.Errors.Values.First();
            return Page();
        }

        Flash($"Version {result.Value!.Number} ist hochgeladen.");
        return Redirect($"/documents/Details?id={Id}");
    }

    private async Task<bool> LoadAsync()
    {
        if (await documents.FindAsync(Id, HttpContext.RequestAborted) is not { } document)
        {
            return false;
        }

        Document = document;
        CustomValues = await customFields.DisplayAsync(DocumentsModule.Records.Document, document.CustomValues, HttpContext.RequestAborted);
        Names = await users.NamesAsync(document.Versions.Select(v => v.CreateUserId).OfType<long>(), HttpContext.RequestAborted);
        ViewData["OwnHead"] = true;
        ViewData["ActiveHref"] = "/documents";
        Head(document.Title, document.FileName, ("Dokumente", "/documents"), (document.Title, null));
        return true;
    }
}
