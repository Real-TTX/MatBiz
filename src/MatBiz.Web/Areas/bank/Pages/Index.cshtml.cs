using MatBiz.Bank;
using MatBiz.Bank.Business;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Bank.Pages;

/// <summary>The accounts with their balances and what moved on them (<c>/bank</c>): the newest first, with the fixed views "Offen", "Zugeordnet" and "Beiseitegelegt".</summary>
[RequireRight(BankRights.Read)]
public sealed class IndexModel(BankAccountService accounts, MatchingService matching, SavedViewService views, ITransfers transfers, IBizHost host) : BankPage(host)
{
    /// <summary>The accounts, the active ones first.</summary>
    public IReadOnlyList<StatementAccountDto> Accounts { get; private set; } = [];

    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<BankTransactionDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    /// <summary>How many movements wait.</summary>
    public int OpenCount { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Accounts = await accounts.ListAsync(ct);
        var definition = await matching.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        var result = await matching.ListAsync(state.Request, ct);
        List = ListViews.Page(definition, state, result, BankModule.Pages, await ListExport.HrefAsync(transfers, TransactionList.Id, state.Request, ct));
        var counts = await matching.CountsAsync(null, ct);
        OpenCount = counts.GetValueOrDefault(BankTransactionState.Open);
        Views = List.Views with { Tabs = Tabs(List.Views.Tabs, state, counts) };
        return Page();
    }

    /// <summary>Assigns what is clear among the open movements.</summary>
    public Task<IActionResult> OnPostAutoMatchAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            var done = await matching.AutoMatchAsync(ct: ct);
            Flash(done.Matched switch { 0 => Text.T("bank.Flash.AutoMatched.None"), 1 => Text.T("bank.Flash.AutoMatched.One"), _ => Text.T("bank.Flash.AutoMatched", done.Matched) });
            return Redirect(BankModule.Pages);
        },
        () => Task.FromResult<IActionResult>(Leave(BankModule.Pages)));

    /// <summary>The documents a movement paid, for a cell.</summary>
    public static string Documents(BankTransactionDto movement)
    {
        ArgumentNullException.ThrowIfNull(movement);
        var numbers = movement.Allocations.Where(a => a is { TakenBack: false, DocumentNumber: not null }).Select(a => a.DocumentNumber!).ToList();
        return numbers.Count switch { 0 => "\u2013", <= 2 => string.Join(", ", numbers), _ => Text.T("bank.Documents.More", numbers[0], numbers.Count - 1) };
    }

    private static List<ViewTab> Tabs(IReadOnlyList<ViewTab> tabs, ListViewState state, IReadOnlyDictionary<BankTransactionState, int> counts)
    {
        var request = state.Request;
        var only = state.Active is null && string.IsNullOrWhiteSpace(request.Search) && request.Filters.Count == 1 ? request.Filters.GetValueOrDefault(TransactionList.StateFilter) : null;
        ViewTab Fixed(BankTransactionState of) => new(
            Text.T("bank.State." + of), $"{BankModule.Pages}?{TransactionList.StateFilter}={of}&{ListAddress.View}={ListAddress.NoView}", only == of.ToString(), Count: counts.GetValueOrDefault(of));
        return [tabs[0] with { Count = counts.Values.Sum() }, Fixed(BankTransactionState.Open), Fixed(BankTransactionState.Matched), Fixed(BankTransactionState.Ignored), .. tabs.Skip(1)];
    }
}
