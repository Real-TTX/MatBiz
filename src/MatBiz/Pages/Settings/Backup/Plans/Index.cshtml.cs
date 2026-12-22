using MatBiz.Contracts.Backup;
using MatBiz.Host.Backup;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Settings.Backup.Plans;

/// <summary>The plans of the backup (<c>/Settings/Backup/Plans</c>): what, where to and when.</summary>
internal sealed class IndexModel(IBackupPlans plans) : UiPageModel
{
    public IReadOnlyList<BackupPlanDto> Plans { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        Plans = await plans.ListAsync(Ct);
        return Page();
    }
}
