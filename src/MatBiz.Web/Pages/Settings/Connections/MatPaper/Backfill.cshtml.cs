using MatBiz.Contracts;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Archive;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Connections.MatPaper;

/// <summary>"Bisherige Belege ablegen" (<c>/Settings/Connections/MatPaper/Backfill</c>, C-07): the invoices and credit notes of a period that are not in MatPaper yet.</summary>
[RequireRight(KernelRights.ArchiveManage)]
public sealed class BackfillModel(IBizHost host, ArchiveService archive, PaperConnectionService connection, ICompanyClock clock) : SettingsPageModel(host)
{
    [BindProperty]
    public DateOnly? From { get; set; }

    [BindProperty]
    public DateOnly? To { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await RefuseAsync(ct) is { } refused)
        {
            return refused;
        }

        To = await clock.TodayAsync(ct);
        From = new DateOnly(To.Value.Year, 1, 1);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await RefuseAsync(ct) is { } refused)
        {
            return refused;
        }

        if (From is not { } from || To is not { } to)
        {
            AddError(From is null ? nameof(From) : nameof(To), Text.T("archive.Error.DateMissing"));
            return Page();
        }

        try
        {
            var files = await archive.BackfillAsync(from, to, ct);
            Flash(files == 0 ? Text.T("archive.Backfill.None") : files == 1 ? Text.T("archive.Backfill.One") : Text.T("archive.Backfill.Some", files));
        }
        catch (BizException ex)
        {
            AddError(ex.Field switch { "from" => nameof(From), "to" => nameof(To), _ => null }, Text.T(ex.TextKey, [.. ex.Args]));
            return Page();
        }

        return Redirect(ArchiveService.ListPage);
    }

    private async Task<IActionResult?> RefuseAsync(CancellationToken ct) =>
        Refuse(KernelRights.ArchiveManage) ?? (await connection.IsConnectedAsync(ct) ? null : NotFound());
}
