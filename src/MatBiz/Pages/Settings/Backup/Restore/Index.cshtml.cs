using MatBiz.Contracts;
using MatBiz.Contracts.Backup;
using MatBiz.Host.Backup;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Settings.Backup.Restore;

/// <summary>
/// Step one of a restore (<c>/Settings/Backup/Restore</c>): choose the backup, an upload, a file at a target or a safety copy of an earlier restore.
/// It is brought into the temporary folder and decrypted there; step two (<c>Confirm</c>) shows what is in it and asks for the word.
/// </summary>
[DisableRequestSizeLimit]
[RequestFormLimits(MultipartBodyLengthLimit = long.MaxValue)]
internal sealed class IndexModel(IBackups backups, IBackupTargets targets) : UiPageModel
{
    /// <summary>The target whose backups are listed.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? TargetId { get; set; }

    public IReadOnlyList<Choice> Targets { get; private set; } = [];

    public IReadOnlyList<BackupFileDto> Files { get; private set; } = [];

    public IReadOnlyList<BackupFileDto> SafetyCopies { get; private set; } = [];

    /// <summary>Whether the target is MatCloud: a restored copy is the same device there (C-05), which the page says.</summary>
    public bool IsCloud { get; private set; }

    /// <summary>Why the files of the target cannot be listed.</summary>
    public string? ListError { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostUploadAsync(IFormFile? file, string? passphrase)
    {
        if (file is null || file.Length == 0)
        {
            AddError("file", MatBiz.Kernel.Texts.Text.T("backup.Restore.ChooseFile"));
            await LoadAsync();
            return Page();
        }

        await using var stream = file.OpenReadStream();
        return await StagedAsync(() => backups.StageAsync(stream, passphrase, Ct));
    }

    public Task<IActionResult> OnPostFetchAsync(Guid targetId, string? name, string? passphrase)
    {
        TargetId = targetId;
        return StagedAsync(() => backups.StageFromTargetAsync(targetId, name ?? string.Empty, passphrase, Ct));
    }

    public Task<IActionResult> OnPostSafetyAsync(string? name) =>
        StagedAsync(() => backups.StageSafetyCopyAsync(name ?? string.Empty, Ct));

    private async Task<IActionResult> StagedAsync(Func<Task<StagedBackupDto>> stage)
    {
        try
        {
            var staged = await stage();
            return LocalRedirect("/Settings/Backup/Restore/Confirm?token=" + staged.Token);
        }
        catch (BizException ex)
        {
            AddError(null, BackupView.Message(ex));
            await LoadAsync();
            return Page();
        }
    }

    private async Task LoadAsync()
    {
        var all = await targets.ListAsync(Ct);
        Targets = [.. all.Select(t => new Choice(t.Id.ToString("D"), t.Name))];
        IsCloud = all.Any(t => t.Id == TargetId && t.Kind == BackupTargetKind.MatCloud);
        SafetyCopies = await backups.SafetyCopiesAsync(Ct);
        if (TargetId is { } id)
        {
            try
            {
                Files = await backups.ListFilesAsync(id, Ct);
            }
            catch (BizException ex)
            {
                ListError = BackupView.Message(ex);
            }
        }
    }
}
