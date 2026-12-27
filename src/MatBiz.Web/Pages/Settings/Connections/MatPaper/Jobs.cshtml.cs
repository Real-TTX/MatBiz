using MatBiz.Contracts;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Archive;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Connections.MatPaper;

/// <summary>The files on their way to MatPaper (<c>/Settings/Connections/MatPaper/Jobs</c>, C-07): what waits, what is there, what failed and why, and "Erneut versuchen".</summary>
[RequireRight(KernelRights.ArchiveRead)]
public sealed class JobsModel(IBizHost host, ArchiveService archive, PaperConnectionService connection, SavedViewService views) : SettingsPageModel(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<ArchiveJobDto> List { get; private set; } = null!;

    /// <summary>Whether the person may try one again now.</summary>
    public bool CanRetry { get; private set; }

    /// <summary>The page of the connection, for whoever may open it.</summary>
    public string? ConnectionPage => Host.Actor.Has(KernelRights.ConnectionsManage) ? PaperConnectionService.Page : null;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.ArchiveRead) is { } refused)
        {
            return refused;
        }

        CanRetry = Host.Actor.Has(KernelRights.ArchiveManage) && await connection.IsConnectedAsync(ct);
        var definition = archive.ListDefinition();
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        List = ListViews.Page(definition, state, await archive.JobsAsync(state.Request, ct), ArchiveService.ListPage);
        return Page();
    }

    /// <summary>"Erneut versuchen".</summary>
    public async Task<IActionResult> OnPostRetryAsync(Guid job, CancellationToken ct)
    {
        if (Refuse(KernelRights.ArchiveManage) is { } refused)
        {
            return refused;
        }

        try
        {
            await archive.RetryAsync(job, ct);
            Flash(Text.T("archive.Job.Retried"));
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return Redirect(ArchiveService.ListPage);
    }

    /// <summary>The look of a state.</summary>
    public static string Pill(ArchiveJobStatus status) => status switch
    {
        ArchiveJobStatus.Done => "mat-pill mat-pill--ok",
        ArchiveJobStatus.Failed => "mat-pill mat-pill--warn",
        _ => "mat-pill",
    };
}
