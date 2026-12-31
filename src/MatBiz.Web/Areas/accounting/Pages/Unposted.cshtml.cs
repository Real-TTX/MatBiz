using MatBiz.Accounting;
using MatBiz.Accounting.Business;
using MatBiz.Contracts.Accounting;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting.Pages;

/// <summary>What is not booked (<c>/accounting/Unposted</c>), the oldest first; opened without a filter it shows what is open.</summary>
[RequireRight(AccountingRights.Read)]
public sealed class UnpostedModel(UnpostedService unposted, BooksService books, SavedViewService views, IBizHost host) : AccountingPageModel(host, books)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<UnpostedDto> List { get; private set; } = null!;

    /// <summary>Whether an empty list means that everything is booked: it asks for what is open and for nothing else.</summary>
    public bool AllBooked { get; private set; }

    /// <summary>Whether there is anything the button may try for the one who looks.</summary>
    public bool CanRetryAll { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await ReadyAsync(ct))
        {
            return ToSetup();
        }

        var definition = unposted.ListDefinition();
        var asked = ListRequests.Read(Request, definition);
        if (!asked.Stated)
        {
            asked = asked with { Stated = true, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [UnpostedList.StateFilter] = nameof(UnpostedState.Open) } };
        }

        var state = await views.ApplyAsync(asked, definition, ct);
        AllBooked = string.IsNullOrWhiteSpace(state.Request.Search) && state.Request.Filters.Count == 1 && state.Request.Filters.GetValueOrDefault(UnpostedList.StateFilter) == nameof(UnpostedState.Open);
        List = ListViews.Page(definition, state, await unposted.ListAsync(state.Request, ct), AccountingModule.UnpostedPage);
        CanRetryAll = Has(AccountingRights.Book) && await unposted.CanRetryAllAsync(ct);
        return Page();
    }

    public Task<IActionResult> OnPostRetryAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var result = await unposted.RetryAllAsync(ct);
            Flash(Text.T(result.Booked == 1 ? "accounting.Flash.Retried.One" : "accounting.Flash.Retried", result.Booked));
            return Redirect(AccountingModule.UnpostedPage);
        },
        BackTo(AccountingModule.UnpostedPage));
}
