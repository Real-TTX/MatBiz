using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Files;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Web.Pages.Files;

/// <summary>
/// The attachments of one record (<c>/Files/Attachments?recordType=&amp;recordId=&amp;returnUrl=</c>): takes the forms of the partial
/// <c>_Attachments</c> (add, remove) and goes back to the local <see cref="ReturnUrl"/>; when a rule says no, it shows the attachments with the
/// message at the field. Its GET is the same list on a page of its own. The rights are those of the record (<see cref="IAttachmentAccess"/>).
/// </summary>
[RequestSizeLimit(KernelFileOptions.RequestLimitBytes)]
[RequestFormLimits(MultipartBodyLengthLimit = KernelFileOptions.RequestLimitBytes)]
public sealed class AttachmentsModel(IAttachments attachments, KernelFileOptions options) : UiPageModel
{
    /// <summary>The kind of the record.</summary>
    [BindProperty(SupportsGet = true)]
    public string? RecordType { get; set; }

    /// <summary>The id of the record.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid RecordId { get; set; }

    /// <summary>Where to go back to: a local address only, else the start page.</summary>
    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    /// <summary>The attachment to remove.</summary>
    [BindProperty]
    public Guid Id { get; set; }

    /// <summary>The uploaded file (field <c>file</c>).</summary>
    [BindProperty(Name = "file")]
    public IFormFile? Upload { get; set; }

    /// <summary>The note on a new attachment (field <c>note</c>).</summary>
    [BindProperty(Name = "note")]
    public string? Note { get; set; }

    /// <summary>The attachments, for the partial.</summary>
    public AttachmentsView View { get; private set; } = null!;

    /// <summary>The checked address to go back to.</summary>
    public string BackUrl => ReturnUrl is { Length: > 0 } url && Url.IsLocalUrl(url) ? url : "/";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ?? Page();

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (Record() is not { } record)
        {
            return NotFound();
        }

        try
        {
            AttachmentDto added;
            if (Upload is { } file)
            {
                await using var stream = file.OpenReadStream();
                added = await attachments.AddAsync(record, new FileUpload(file.FileName, file.Length, stream), Note, ct);
            }
            else
            {
                added = await attachments.AddAsync(record, new FileUpload(string.Empty, 0, Stream.Null), Note, ct);
            }

            Flash(Text.T("files.Attachments.Added", added.File.FileName));
        }
        catch (BizException ex) when (ex.Code is not ("forbidden" or "no_company"))
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return await LoadAsync(ct) ?? Page();
        }
        catch (BizException ex)
        {
            return Refused(ex);
        }

        return Redirect(BackUrl);
    }

    public async Task<IActionResult> OnPostRemoveAsync(CancellationToken ct)
    {
        try
        {
            await attachments.RemoveAsync(Id, ct);
        }
        catch (BizException ex)
        {
            return Refused(ex);
        }

        Flash(Text.T("files.Attachments.Removed"));
        return Redirect(BackUrl);
    }

    /// <summary>The list for the page; a result instead when the record is not named (404) or the actor may not read it (403, 404 without a company).</summary>
    private async Task<IActionResult?> LoadAsync(CancellationToken ct)
    {
        if (Record() is not { } record)
        {
            return NotFound();
        }

        try
        {
            View = await AttachmentsView.LoadAsync(attachments, options, record, BackUrl, ct);
            return null;
        }
        catch (BizException ex)
        {
            return Refused(ex);
        }
    }

    private RecordRef? Record() => string.IsNullOrWhiteSpace(RecordType) || RecordId == Guid.Empty ? null : new RecordRef(RecordType.Trim(), RecordId);

    private IActionResult Refused(BizException ex) => ex.Code switch
    {
        "forbidden" => StatusCode(StatusCodes.Status403Forbidden),
        _ => NotFound(),
    };
}
