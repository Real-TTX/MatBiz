using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company.Shares;

/// <summary>Every link to a document of the company (<c>/company/shares</c>, V-11): who has one, whether it still works, and "Zurückziehen". No link stands here.</summary>
public sealed class IndexModel(IBizHost host, ICompanyReader reader, DocumentShareService shares, SavedViewService views) : CompanyPageModel(host, reader)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<ShareListItem> List { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        var definition = shares.ListDefinition();
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        List = ListViews.Page(definition, state, await shares.ListAllAsync(state.Request, ct), DocumentShareService.ListPage);
        return Page();
    }

    /// <summary>Revokes the link <paramref name="share"/>.</summary>
    public async Task<IActionResult> OnPostRevokeAsync(Guid share, CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        try
        {
            await shares.RevokeAsync(share, null, ct);
            Flash(Text.T("dispatch.Share.Revoked"));
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return Redirect(DocumentShareService.ListPage);
    }
}
