using MatBiz.Contracts;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Archive;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Connections.MatPaper;

/// <summary>
/// "Belege aus MatPaper" (<c>/Settings/Connections/MatPaper/Receipts</c>, C-07): what is marked for MatBiz over there, fetched now or in a rhythm, opened, decided about,
/// and captured as an incoming invoice when a module can. What was fetched stays readable without a connection.
/// </summary>
[RequireRight(KernelRights.ArchiveRead)]
public sealed class ReceiptsModel(IBizHost host, PaperReceiptService receipts, PaperConnectionService connection, SavedViewService views) : SettingsPageModel(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<PaperReceiptDto> List { get; private set; } = null!;

    /// <summary>What the last fetching did.</summary>
    public PullResultDto? Last { get; private set; }

    /// <summary>Whether the person may decide.</summary>
    public bool CanManage => Host.Actor.Has(KernelRights.ArchiveManage);

    /// <summary>Whether the person may fetch now.</summary>
    public bool CanPull { get; private set; }

    /// <summary>Whether a module makes drafts of incoming invoices for the person.</summary>
    public bool CanTake => receipts.CanTake;

    /// <summary>The page of the connection, for whoever may open it.</summary>
    public string? ConnectionPage => Host.Actor.Has(KernelRights.ConnectionsManage) ? PaperConnectionService.Page : null;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.ArchiveRead) is { } refused)
        {
            return refused;
        }

        CanPull = CanManage && await connection.IsConnectedAsync(ct);
        Last = await receipts.LastPullAsync(ct);
        var definition = receipts.ListDefinition();
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        List = ListViews.Page(definition, state, await receipts.ListAsync(state.Request, ct), PaperReceiptService.ListPage);
        return Page();
    }

    /// <summary>"Datei öffnen": a download that runs nothing.</summary>
    public async Task<IActionResult> OnGetFileAsync(Guid id, CancellationToken ct)
    {
        if (Refuse(KernelRights.ArchiveRead) is { } refused)
        {
            return refused;
        }

        try
        {
            if (await receipts.OpenFileAsync(id, ct) is not { } file)
            {
                return NotFound();
            }

            FileDownload.Prepare(Response, file);
            return new FileStreamResult(file.Content, file.ContentType);
        }
        catch (BizException)
        {
            return NotFound();
        }
    }

    /// <summary>"Jetzt holen".</summary>
    public Task<IActionResult> OnPostPullAsync(CancellationToken ct) => ActAsync(async () =>
    {
        var result = await receipts.PullAsync(ct);
        if (result.Added > 0)
        {
            Flash(result.Added == 1 ? Text.T("archive.Pull.One") : Text.T("archive.Pull.Some", result.Added));
        }
        else if (result is { Complete: true, Problems.Count: 0 })
        {
            // with a problem the page says which, and "nothing new" would be wrong
            Flash(Text.T("archive.Pull.None"));
        }

        return null;
    });

    /// <summary>"Erledigt", "Zurückstellen", "Wieder öffnen".</summary>
    public Task<IActionResult> OnPostStatusAsync(Guid receipt, PaperReceiptStatus status, long revision, CancellationToken ct) => ActAsync(async () =>
    {
        await receipts.SetStatusAsync(receipt, status, revision, ct);
        return null;
    });

    /// <summary>"Als Eingangsrechnung erfassen": to the draft; whoever may not open it stays here and hears that it worked.</summary>
    public Task<IActionResult> OnPostTakeAsync(Guid receipt, CancellationToken ct) => ActAsync(async () =>
    {
        var taken = await receipts.TakeAsync(receipt, ct);
        if (taken.TakenHref is null)
        {
            Flash(Text.T("archive.Receipt.Captured"));
        }

        return taken.TakenHref;
    });

    /// <summary>The look of a state.</summary>
    public static string Pill(PaperReceiptStatus status) => status switch
    {
        PaperReceiptStatus.New => "mat-pill mat-pill--accent",
        PaperReceiptStatus.Changed => "mat-pill mat-pill--warn",
        PaperReceiptStatus.Taken or PaperReceiptStatus.Done => "mat-pill mat-pill--ok",
        _ => "mat-pill",
    };

    private async Task<IActionResult> ActAsync(Func<Task<string?>> action)
    {
        if (Refuse(KernelRights.ArchiveManage) is { } refused)
        {
            return refused;
        }

        string? next = null;
        try
        {
            next = await action();
        }
        catch (BizConflictException)
        {
            FlashError(Text.T("archive.Error.ReceiptChanged"));
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return LocalRedirect(next ?? PaperReceiptService.ListPage);
    }
}
