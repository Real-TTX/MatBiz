using MatBiz.Modules.Hr.Data;
using MatBiz.Modules.Hr.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Hr.Pages;

/// <summary>Open requests first (approve or reject), then the absences of the coming weeks.</summary>
[RequirePermission(HrModule.Permissions.Read)]
public sealed class AbsencesModel(HrService hr, IPlatformContext platform) : PageModelBase
{
    public List<Absence> Open { get; private set; } = [];

    public List<Absence> Upcoming { get; private set; } = [];

    public bool CanApprove => platform.Has(HrModule.Permissions.Approve);

    public async Task OnGetAsync()
    {
        Head("Abwesenheiten", platform.TenantName, ("Personal", null), ("Abwesenheiten", null));
        Open = await hr.Absences().Where(a => a.Status == AbsenceStatus.Requested).OrderBy(a => a.FromDate).ToListAsync(HttpContext.RequestAborted);
        var today = hr.Today;
        Upcoming = await hr.Absences().Where(a => a.Status == AbsenceStatus.Approved && a.ToDate >= today && a.FromDate <= today.AddDays(60)).OrderBy(a => a.FromDate).ToListAsync(HttpContext.RequestAborted);
    }

    public async Task<IActionResult> OnPostDecideAsync(long absenceId, bool approve)
    {
        if (!CanApprove)
        {
            return Forbid();
        }

        Flash(await hr.DecideAsync(absenceId, approve, HttpContext.RequestAborted) ?? (approve ? "Genehmigt." : "Abgelehnt."));
        return Redirect("/hr/Absences");
    }
}
