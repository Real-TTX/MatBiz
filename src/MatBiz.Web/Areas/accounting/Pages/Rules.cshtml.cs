using MatBiz.Accounting.Business;
using MatBiz.Contracts.Accounting;
using MatBiz.Kernel.Hosting;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting.Pages;

/// <summary>Which account takes which tax (<c>/accounting/Rules</c>). Every other account is said once, for DATEV and the journal alike.</summary>
[RequireRight(AccountingRights.Read)]
public sealed class RulesModel(PostingRuleService rules, BooksService books, IBizHost host) : AccountingPageModel(host, books)
{
    public IReadOnlyList<PostingRuleDto> Rules { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await ReadyAsync(ct))
        {
            return ToSetup();
        }

        Rules = await rules.ListAsync(ct);
        return Page();
    }
}
