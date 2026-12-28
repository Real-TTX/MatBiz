using MatBiz.Accounting;
using MatBiz.Accounting.Business;
using MatBiz.Contracts.Accounting;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Transfer;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting.Pages;

/// <summary>The journal (<c>/accounting/Journal</c>), the newest number first, with the entries that are being written above it.</summary>
[RequireRight(AccountingRights.Read)]
public sealed class JournalModel(JournalService journal, BooksService books, SavedViewService views, ITransfers transfers, IBizHost host) : AccountingPageModel(host, books)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<JournalEntryDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    /// <summary>The entries by hand that are not booked yet.</summary>
    public IReadOnlyList<EntryDraftDto> Drafts { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await ReadyAsync(ct))
        {
            return ToSetup();
        }

        var definition = await journal.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        List = ListViews.Page(definition, state, await journal.ListAsync(state.Request, ct), AccountingModule.JournalPage, await ListExport.HrefAsync(transfers, JournalList.Id, state.Request, ct));
        Views = List.Views;
        Drafts = Has(AccountingRights.Book) ? await journal.DraftsAsync(ct) : [];
        return Page();
    }
}
