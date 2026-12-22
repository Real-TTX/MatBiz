using MatBiz.Contracts;
using MatBiz.Contracts.Backup;
using MatBiz.Host.Backup;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Settings.Backup.Restore;

/// <summary>
/// Step two of a restore (<c>/Settings/Backup/Restore/Confirm?token=…</c>): what is in the backup (date, version, scope, tables, files), what comes
/// back, and the word (<c>WIEDERHERSTELLEN</c>) the person types. Without the word nothing happens. The result is shown on the answer itself:
/// afterwards every session has ended.
/// </summary>
internal sealed class ConfirmModel(IBackups backups) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Token { get; set; }

    /// <summary>Whether the files come back.</summary>
    [BindProperty]
    public bool Files { get; set; } = true;

    /// <summary>Whether the keys and the platform's connection data come back.</summary>
    [BindProperty]
    public bool Settings { get; set; } = true;

    /// <summary>What the person typed.</summary>
    [BindProperty]
    public string? Confirmation { get; set; }

    public BackupManifestDto? Manifest { get; private set; }

    public RestoreResultDto? Result { get; private set; }

    /// <summary>The word to type, in the language of the page.</summary>
    public static string Word => Text.T("backup.Restore.Word");

    public async Task<IActionResult> OnGetAsync()
    {
        if (await backups.StagedAsync(Token ?? string.Empty, Ct) is not { } staged)
        {
            FlashError(Text.T("backup.Error.StagedGone"));
            return LocalRedirect("/Settings/Backup/Restore");
        }

        Manifest = staged.Manifest;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (await backups.StagedAsync(Token ?? string.Empty, Ct) is not { } staged)
        {
            FlashError(Text.T("backup.Error.StagedGone"));
            return LocalRedirect("/Settings/Backup/Restore");
        }

        Manifest = staged.Manifest;
        if (!string.Equals(Confirmation?.Trim(), Word, StringComparison.Ordinal))
        {
            AddError(nameof(Confirmation), Text.T("backup.Restore.WrongWord", Word));
            Confirmation = null;
            return Page();
        }

        try
        {
            Result = await backups.RestoreAsync(staged.Token, new RestoreOptions(Files, Settings), Ct);
        }
        catch (BizException ex)
        {
            AddError(null, BackupView.Message(ex));
            Confirmation = null;
            return Page();
        }

        return Page();
    }

    /// <summary>Drops the staged backup and goes back.</summary>
    public async Task<IActionResult> OnPostCancelAsync()
    {
        await backups.DiscardAsync(Token ?? string.Empty, Ct);
        return LocalRedirect("/Settings/Backup/Restore");
    }
}
