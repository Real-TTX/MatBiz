using MatBiz.Modules.Accounting.Data;
using MatBiz.Modules.Accounting.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Accounting.Pages;

/// <summary>The chart of accounts with the balances of the current year; a new account for those who manage it.</summary>
[RequirePermission(AccountingModule.Permissions.Read)]
public sealed class AccountsModel(AccountingService accounting, IPlatformContext platform) : PageModelBase
{
    [BindProperty]
    public string? Number { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public AccountType Type { get; set; } = AccountType.Expense;

    public TableModel Table { get; private set; } = null!;

    public List<SelectListItem> Types { get; } = Options.Of<AccountType>(Labels.Of);

    public bool CanManage => platform.Has(AccountingModule.Permissions.Manage);

    public string? Error { get; private set; }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostAsync()
    {
        if (!CanManage)
        {
            return Forbid();
        }

        Error = await accounting.SaveAccountAsync(null, Number, Name, Type, null, HttpContext.RequestAborted);
        if (Error is null)
        {
            Flash($"Das Konto {Number} ist angelegt.");
            return Redirect("/accounting/Accounts");
        }

        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        Head("Konten", platform.TenantName, ("Finanzen", null), ("Konten", null));
        var today = accounting.Today;
        var balances = await accounting.BalancesAsync(new DateOnly(today.Year, 1, 1), today, HttpContext.RequestAborted);
        Table = TableModel.Of("account-table", "Konten", balances,
        [
            (new TableColumn("Konto", Mono: true), b => Ui.Link(b.Account.Number, $"/accounting/Account?id={b.Account.Id}")),
            (new TableColumn("Name"), b => Ui.Text(b.Account.Name)),
            (new TableColumn("Art", HideOnPhone: true), b => Ui.Text(Labels.Of(b.Account.Type))),
            (new TableColumn("Soll " + today.Year, Numeric: true, HideOnPhone: true), b => Ui.Text(Labels.Amount(b.Debit))),
            (new TableColumn("Haben " + today.Year, Numeric: true, HideOnPhone: true), b => Ui.Text(Labels.Amount(b.Credit))),
            (new TableColumn("Saldo", Numeric: true), b => Ui.Text(Labels.Amount(b.Balance))),
        ],
        b => [new RowAction("eye", "Kontoblatt", $"/accounting/Account?id={b.Account.Id}")]);
    }
}
