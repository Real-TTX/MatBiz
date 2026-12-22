using MatBiz.Contracts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Filing;
using MatBiz.Documents;
using MatBiz.Documents.Business;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Fields;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Web.Areas.Documents.Pages;

/// <summary>
/// Uploads a new document (<c>/documents/Upload</c>): the file and what it is (title, kind, tags, description, custom fields). Without a title
/// the file name is the title. Size, endings and the kind of the file are the rules of the kernel's file store (K-15).
/// </summary>
[RequireRight(DocumentsModule.Write)]
[RequestSizeLimit(KernelFileOptions.RequestLimitBytes)]
[RequestFormLimits(MultipartBodyLengthLimit = KernelFileOptions.RequestLimitBytes)]
public sealed class UploadModel(DocumentService documents, ICustomFields fields, KernelFileOptions options) : UiPageModel
{
    /// <summary>The file (field <c>file</c>).</summary>
    [BindProperty(Name = "file")]
    public IFormFile? Upload { get; set; }

    [BindProperty]
    public string? Title { get; set; }

    [BindProperty]
    public string? Kind { get; set; }

    /// <summary>The tags, separated by commas.</summary>
    [BindProperty]
    public string? Tags { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    /// <summary>The kinds of the company.</summary>
    public IReadOnlyList<Choice> Kinds { get; private set; } = [];

    /// <summary>The custom fields of a document.</summary>
    public CustomFieldFormDto Custom { get; private set; } = new(DocumentsModule.DocumentType, []);

    /// <summary>The <c>accept</c> of the file field.</summary>
    public string Accept => options.Accept;

    /// <summary>The limit of a file in MB.</summary>
    public int MaxSizeMb => options.MaxSizeMbClamped;

    public async Task OnGetAsync(CancellationToken ct)
    {
        Kind = "other";
        await LoadAsync(null, null, ct);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var custom = CustomFieldForm.Read(Request.Form);
        var input = new FiledDocumentInput { Title = Title, Kind = Kind, Tags = Api.Documents.DocumentsApi.SplitTags(Tags), Description = Description };
        FiledDocumentDto created;
        try
        {
            if (Upload is { } file)
            {
                await using var stream = file.OpenReadStream();
                created = await documents.CreateAsync(input, new FileUpload(file.FileName, file.Length, stream), custom: custom, ct: ct);
            }
            else
            {
                created = await documents.CreateAsync(input, new FileUpload(string.Empty, 0, Stream.Null), custom: custom, ct: ct);
            }
        }
        catch (DocumentFieldsException ex)
        {
            CustomFieldForm.AddErrors(ModelState, ex.Errors, (key, args) => Text.T(key, args));
            await LoadAsync(custom, ex.Errors, ct);
            return Page();
        }
        catch (BizException ex) when (ex.Code is not ("forbidden" or "no_company"))
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            await LoadAsync(custom, null, ct);
            return Page();
        }

        Flash(Text.T("documents.Uploaded", created.Title));
        return Redirect(DocumentPaths.Details(created.Id));
    }

    private async Task LoadAsync(IReadOnlyDictionary<string, string[]>? posted, IReadOnlyDictionary<string, CustomFieldError>? errors, CancellationToken ct)
    {
        Kinds = [.. (await documents.KindsAsync(ct)).Select(k => new Choice(k.Key, k.Label))];
        Custom = await fields.FormAsync(DocumentsModule.DocumentType, null, posted, errors, ct);
    }
}
