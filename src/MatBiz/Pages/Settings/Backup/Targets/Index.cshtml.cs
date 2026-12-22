using MatBiz.Contracts.Backup;
using MatBiz.Host.Backup;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Settings.Backup.Targets;

/// <summary>The targets of the backup (<c>/Settings/Backup/Targets</c>): a folder of the server or a share of a NAS.</summary>
internal sealed class IndexModel(IBackupTargets targets) : UiPageModel
{
    public IReadOnlyList<BackupTargetDto> Targets { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        Targets = await targets.ListAsync(Ct);
        return Page();
    }
}
