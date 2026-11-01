using MatBiz.Modules.Accounting.Data;
using MatBiz.Modules.Accounting.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Accounting.Pages;

/// <summary>The ledger of an account (Kontoblatt): every line in a year with the running balance.</summary>
[RequirePermission(AccountingModule.Permissions.Read)]
public sealed class AccountModel(AccountingService accounting) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? Year { get; set; }

    public Account Account { get; private set; } = null!;

    public List<LedgerLine> Lines { get; private set; } = [];

    public int ShownYear { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var account = (await accounting.AccountsAsync(HttpContext.RequestAborted)).FirstOrDefault(a => a.Id == Id);
        if (account is null)
        {
            return NotFound();
        }

        Account = account;
        ShownYear = Year is >= 2000 and <= 2100 ? Year.Value : accounting.Today.Year;
        Lines = await accounting.LedgerAsync(Id, new DateOnly(ShownYear, 1, 1), new DateOnly(ShownYear, 12, 31), HttpContext.RequestAborted);
        ViewData["ActiveHref"] = "/accounting/Accounts";
        Head($"{account.Number} · {account.Name}", $"Kontoblatt {ShownYear} · {Labels.Of(account.Type)}", ("Finanzen", null), ("Konten", "/accounting/Accounts"), (account.Number, null));
        return Page();
    }
}
