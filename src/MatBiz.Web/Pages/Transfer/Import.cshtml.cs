using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Transfer;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Web.Pages.Transfer;

/// <summary>
/// Step 1 of an import (<c>/transfer/import?type=</c>, K-21): without a type the targets to choose from; with one its fields (name, whether a row needs
/// it, what it may hold), the empty template (<c>?handler=Template</c>) and the upload of the file. The file goes to <see cref="ITransfers.UploadAsync"/>;
/// then the mapping (<c>/transfer/job</c>).
/// </summary>
[RequireRight(KernelRights.TransferImport)]
[RequestSizeLimit(KernelFileOptions.RequestLimitBytes)]
[RequestFormLimits(MultipartBodyLengthLimit = KernelFileOptions.RequestLimitBytes)]
public sealed class ImportModel(ITransfers transfers) : UiPageModel
{
    /// <summary>The target (<c>sample.notes</c>); null to choose one.</summary>
    [BindProperty(SupportsGet = true, Name = "type")]
    public string? Type { get; set; }

    /// <summary>The file (field <c>file</c>).</summary>
    [BindProperty(Name = "file")]
    public IFormFile? Upload { get; set; }

    /// <summary>The target chosen; null while none is.</summary>
    public ImportTargetDto? Target { get; private set; }

    /// <summary>The targets to choose from.</summary>
    public IReadOnlyList<ImportTargetDto> Targets { get; private set; } = [];

    /// <summary>The limits of a file.</summary>
    public TransferOptions Limits => transfers.Limits;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct) || Target is null)
        {
            return NotFound();
        }

        try
        {
            ImportJobDto job;
            if (Upload is { } file)
            {
                await using var stream = file.OpenReadStream();
                job = await transfers.UploadAsync(Target.Type, new FileUpload(file.FileName, file.Length, stream), ct);
            }
            else
            {
                job = await transfers.UploadAsync(Target.Type, new FileUpload(string.Empty, 0, Stream.Null), ct);
            }

            return Redirect(IndexModel.JobHref(job));
        }
        catch (BizException ex) when (ex.Code is not ("forbidden" or "no_company"))
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return Page();
        }
    }

    /// <summary>The empty file with the headers of the target.</summary>
    public async Task<IActionResult> OnGetTemplateAsync(CancellationToken ct)
    {
        if (await transfers.TargetAsync(Type, ct) is null)
        {
            return NotFound();
        }

        var file = await transfers.TemplateAsync(Type!, ct);
        FileDownload.Prepare(Response, file);
        return File(file.Content, file.ContentType);
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(Type))
        {
            Targets = await transfers.TargetsAsync(ct);
            return true;
        }

        Target = await transfers.TargetAsync(Type, ct);
        return Target is not null;
    }
}
