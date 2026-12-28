using MatBiz.Accounting.Business;
using MatBiz.Contracts.Accounting;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting.Pages.Accounts;

/// <summary>The accounts of the books (<c>/accounting/Accounts</c>) by number.</summary>
[RequireRight(AccountingRights.Read)]
public sealed class IndexModel(AccountService accounts, BooksService books, SavedViewService views, IBizHost host) : AccountingPageModel(host, books)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<LedgerAccountDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await ReadyAsync(ct))
        {
            return ToSetup();
        }

        var definition = accounts.ListDefinition();
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        List = ListViews.Page(definition, state, await accounts.ListAsync(state.Request, ct), AccountingView.AccountsPage);
        Views = List.Views;
        return Page();
    }
}
