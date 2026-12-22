using MatBiz.Contracts;
using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Filing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Documents;
using MatBiz.Documents.Business;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Web.Areas.Documents.Pages;

/// <summary>
/// A document (<c>/documents/Details?id=</c>): its facts and custom fields, its versions with comment, person and date (each one can be
/// downloaded), "Neue Version hochladen" for whoever may write, and its history (K-14). The download (<c>?handler=Download&amp;version=</c>) is
/// always an attachment with <c>nosniff</c>: a browser never runs it.
/// </summary>
[RequireRight(DocumentsModule.Read)]
[RequestSizeLimit(KernelFileOptions.RequestLimitBytes)]
[RequestFormLimits(MultipartBodyLengthLimit = KernelFileOptions.RequestLimitBytes)]
public sealed class DetailsModel(
    DocumentService documents,
    ICustomFields fields,
    AuditTrail audit,
    IRecordContributions contributions,
    IBizHost host,
    KernelFileOptions options) : UiPageModel
{
    /// <summary>The key of the document's own tab.</summary>
    public const string DocumentTab = "documents.document";

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The file of a new version (field <c>file</c>).</summary>
    [BindProperty(Name = "file")]
    public IFormFile? Upload { get; set; }

    /// <summary>What is new in the version.</summary>
    [BindProperty]
    public string? Comment { get; set; }

    public FiledDocumentDto Document { get; private set; } = null!;

    /// <summary>The custom values as they are shown.</summary>
    public IReadOnlyList<CustomFieldDisplayDto> CustomValues { get; private set; } = [];

    /// <summary>The history of the document (K-14).</summary>
    public PageResult<AuditEntryDto>? History { get; private set; }

    /// <summary>The actions other modules offer on the document (K-13).</summary>
    public IReadOnlyList<RecordActionDto> Actions { get; private set; } = [];

    /// <summary>The tab bar: the document's own page and the tabs of other modules (K-13).</summary>
    public RecordTabsModel? Tabs { get; private set; }

    /// <summary>Whether the one who acts may upload a version and change the document.</summary>
    public bool CanWrite => host.Actor.Has(DocumentsModule.Write);

    /// <summary>The <c>accept</c> of the file field.</summary>
    public string Accept => options.Accept;

    /// <summary>The limit of a file in MB.</summary>
    public int MaxSizeMb => options.MaxSizeMbClamped;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ? Page() : NotFound();

    /// <summary>The file of a version (the current one without <paramref name="version"/>), always as an attachment with <c>nosniff</c>.</summary>
    public async Task<IActionResult> OnGetDownloadAsync(int? version, CancellationToken ct)
    {
        if (await documents.OpenAsync(Id, version, ct) is not { } file)
        {
            return NotFound();
        }

        FileDownload.Prepare(Response, file);
        return new FileStreamResult(file.Content, file.ContentType);
    }

    /// <summary>Uploads a new version; the same content as the current one is refused at the field.</summary>
    public async Task<IActionResult> OnPostVersionAsync(CancellationToken ct)
    {
        if (!CanWrite)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        FiledDocumentDto document;
        try
        {
            if (Upload is { } file)
            {
                await using var stream = file.OpenReadStream();
                document = await documents.AddVersionAsync(Id, new FileUpload(file.FileName, file.Length, stream), Comment, ct);
            }
            else
            {
                document = await documents.AddVersionAsync(Id, new FileUpload(string.Empty, 0, Stream.Null), Comment, ct);
            }
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (BizException ex) when (ex.Code is not ("forbidden" or "no_company"))
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return await LoadAsync(ct) ? Page() : NotFound();
        }

        Flash(Text.T("documents.VersionUploaded", document.CurrentVersion));
        return Redirect(DocumentPaths.Details(Id));
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await documents.GetAsync(Id, ct) is not { } document)
        {
            return false;
        }

        Document = document;
        CustomValues = await fields.DisplayAsync(DocumentsModule.DocumentType, document.CustomFields?.GetRawText(), ct);
        var record = new RecordRef(DocumentsModule.DocumentType, Id);
        History = await audit.HistoryAsync(record, ct: ct);
        Actions = await contributions.ActionsAsync(record, ct);
        Tabs = await RecordView.TabsAsync(contributions, record, [new RecordTabDto(DocumentTab, Text.T("documents.Tab.Document"), "file-text", DocumentPaths.Details(Id))], DocumentTab, ct);
        return true;
    }
}
