using MatBiz.Contracts;
using MatBiz.Contracts.Backup;
using MatBiz.Contracts.Lists;
using MatBiz.Host.Backup;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Settings.Backup;

/// <summary>
/// The backup at a glance (<c>/Settings/Backup</c>, only for an administrator: the folder's convention): the state, the plans with "Jetzt sichern",
/// the last runs and a backup to download.
/// </summary>
internal sealed class IndexModel(IBackups backups, IBackupPlans plans, IBackupTargets targets, CloudBackups cloud) : UiPageModel
{
    public const int PageSize = 20;

    /// <summary>The scope of a download.</summary>
    [BindProperty]
    public string? Scope { get; set; } = nameof(BackupScope.DatabaseAndFiles);

    /// <summary>The passphrase of a download (optional).</summary>
    [BindProperty]
    public string? Passphrase { get; set; }

    public BackupStatusDto Status { get; private set; } = new(null, null, null, false);

    public IReadOnlyList<BackupPlanDto> Plans { get; private set; } = [];

    public int TargetCount { get; private set; }

    /// <summary>Why the newest backup to MatCloud failed, until one succeeds (C-05); null for nothing to say.</summary>
    public string? CloudFailure { get; private set; }

    public PageResult<BackupRunDto> Runs { get; private set; } = new([], 0, 0, 1, PageSize);

    public PagerModel Pager { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync();
        return Page();
    }

    /// <summary>Runs a plan now and comes back with its result.</summary>
    public async Task<IActionResult> OnPostRunAsync(Guid planId)
    {
        try
        {
            var run = await backups.RunNowAsync(planId, Ct);
            if (run.Status == BackupRunStatus.Ok)
            {
                Flash(Text.T("backup.Index.RunOk", run.FileName ?? string.Empty));
            }
            else
            {
                FlashError(Text.T("backup.Index.RunFailed", run.Message ?? string.Empty));
            }
        }
        catch (BizException ex)
        {
            FlashError(BackupView.Message(ex));
        }

        return LocalRedirect(BackupView.Home);
    }

    /// <summary>Makes a backup now and sends it to the browser.</summary>
    public async Task<IActionResult> OnPostDownloadAsync()
    {
        var scope = Enum.TryParse<BackupScope>(Scope, out var s) ? s : BackupScope.DatabaseAndFiles;
        try
        {
            var download = await backups.CreateDownloadAsync(scope, string.IsNullOrEmpty(Passphrase) ? null : Passphrase, Ct);
            return File(download.Content, "application/octet-stream", download.FileName);
        }
        catch (BizException ex)
        {
            FlashError(BackupView.Message(ex));
            return LocalRedirect(BackupView.Home);
        }
    }

    private async Task LoadAsync()
    {
        Status = await backups.StatusAsync(Ct);
        CloudFailure = (await cloud.StateAsync(Ct)).Failure;
        Plans = await plans.ListAsync(Ct);
        TargetCount = (await targets.ListAsync(Ct)).Count;
        Runs = await backups.RunsAsync(new PageQuery(ListQuery.Page(Request), PageSize), Ct);
        Pager = new PagerModel { Page = Runs.Page, PageSize = Runs.PageSize, Total = Runs.Matching, Url = p => BackupView.Home + "?page=" + p };
    }
}
