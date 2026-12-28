using MatBiz.Accounting.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting.Pages;

/// <summary>The account of a tax (<c>/accounting/Rule?place=</c>).</summary>
[RequireRight(AccountingRights.Manage)]
public sealed class RuleModel(PostingRuleService rules, AccountService accounts, BooksService books, IBizHost host) : AccountingPageModel(host, books)
{
    /// <summary>How many accounts the picker offers at once.</summary>
    private const int Offered = 30;

    /// <summary>The tax as one word.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Place { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Account { get; set; }

    public PostingRuleDto Rule { get; private set; } = null!;

    /// <summary>The account that is chosen.</summary>
    public IReadOnlyList<Choice> Accounts { get; private set; } = [];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (!await ReadyAsync(ct))
            {
                return ToSetup();
            }

            var rule = await rules.GetAsync(Place, ct);
            (Revision, Account) = (rule.Revision, rule.Account);
            return await ShowAsync(ct);
        },
        BackTo(AccountingView.RulesPage));

    /// <summary>The accounts the picker offers.</summary>
    public async Task<IActionResult> OnGetAccountsAsync(string? q, CancellationToken ct)
    {
        var found = await accounts.SearchAsync(q, Offered + 1, activeOnly: true, ct);
        return new JsonResult(new
        {
            items = found.Take(Offered).Select(a => new { value = a.Number, name = a.Number + " " + a.Name, description = Text.T("accounting.Type." + a.Type) }), more = found.Count > Offered,
        });
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            var saved = await rules.SaveAsync(Place, new PostingRuleInput(Account, Revision), ct);
            Flash(Text.T("accounting.Flash.RuleSaved", saved.Label));
            return Redirect(AccountingView.RulesPage);
        },
        ex =>
        {
            AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
            return ShowAsync(ct);
        });

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        Rule = await rules.GetAsync(Place, ct);
        Accounts = await accounts.ByNumberAsync(Account, ct) is { } chosen ? [new Choice(chosen.Number, chosen.Number + " " + chosen.Name)] : [];
        return Page();
    }
}
