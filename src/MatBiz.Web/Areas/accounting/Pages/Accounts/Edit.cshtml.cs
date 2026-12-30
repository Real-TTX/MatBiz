using MatBiz.Accounting.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Domain.Accounting;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting.Pages.Accounts;

/// <summary>An account (<c>/accounting/Accounts/Edit</c>, <c>?id=</c> for one that exists). Of one that was booked on only the name changes, and whether it is used.</summary>
[RequireRight(AccountingRights.Read)]
public sealed class EditModel(AccountService accounts, LedgerReportService reports, BooksService books, IBizHost host) : AccountingPageModel(host, books)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Number { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public LedgerAccountType Type { get; set; } = LedgerAccountType.Expense;

    [BindProperty]
    public LedgerTaxRole? TaxRole { get; set; }

    [BindProperty]
    public string? TaxCase { get; set; }

    [BindProperty]
    public string? TaxPercent { get; set; }

    [BindProperty]
    public bool IsActive { get; set; }

    /// <summary>The account as it is stored; null for a new one.</summary>
    public LedgerAccountDto? Stored { get; private set; }

    /// <summary>What an amount on it can mean for the VAT.</summary>
    public IReadOnlyList<Choice> Roles { get; private set; } = [];

    /// <summary>The tax cases.</summary>
    public IReadOnlyList<Choice> Cases { get; private set; } = [];

    /// <summary>The sheet of the account in the fiscal year of today.</summary>
    public string SheetHref { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await ReadyAsync(ct))
        {
            return ToSetup();
        }

        if (Id is null && !Has(AccountingRights.Manage))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        IsActive = true;
        if (Id is { } id && await accounts.FindAsync(id, ct) is { } a)
        {
            (Revision, Number, Name, Type, TaxRole, TaxCase, TaxPercent, IsActive) = (a.Revision, a.Number, a.Name, a.Type, a.TaxRole, a.TaxCase, DocumentFormat.Percent(a.TaxPercent, BizLanguages.Current), a.IsActive);
        }

        return await ShowAsync(ct);
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var percent = AmountOf(TaxPercent, nameof(TaxPercent));
            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            var input = new LedgerAccountInput
            {
                Id = ChosenId, Number = Number, Name = Name, Type = Type, TaxRole = TaxRole, TaxCase = TaxRole is null ? null : TaxCase, TaxPercent = TaxRole is null ? null : percent, IsActive = IsActive, Revision = Revision,
            };
            if (Id is { } id)
            {
                Said(await accounts.SaveAsync(input, id, ct));
                return Redirect(AccountingView.AccountsPage);
            }

            return await MakeAsync(
                async () =>
                {
                    Said(await accounts.SaveAsync(input, null, ct));
                    return Redirect(AccountingView.AccountsPage);
                },
                async made => await accounts.FindAsync(made, ct) is not null ? Redirect(AccountingView.Account(made)) : null);
        },
        ex =>
        {
            AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
            return ShowAsync(ct);
        });

    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => Id is not { } id
        ? Task.FromResult<IActionResult>(NotFound())
        : DoAsync(() => accounts.DeleteAsync(id, Revision, ct), Text.T("accounting.Flash.AccountDeleted"), AccountingView.AccountsPage, AccountingView.Account(id));

    private void Said(LedgerAccountDto account) => Flash(Text.T("accounting.Flash.AccountSaved", account.Number + " " + account.Name));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        Stored = Id is { } id ? await accounts.FindAsync(id, ct) : null;
        if (Id is not null && Stored is null)
        {
            return NotFound();
        }

        Roles = [new Choice(string.Empty, Text.T("accounting.Field.TaxRole.None")), .. Enum.GetValues<LedgerTaxRole>().Select(r => new Choice(r.ToString(), Text.T("accounting.Vat." + r)))];
        Cases = [new Choice(string.Empty, "\u2013"), .. (await accounts.CasesAsync(TaxCase, ct)).Select(c => new Choice(c.Key, c.Name))];
        if (Stored is { } account)
        {
            await ReadyAsync(ct);
            var from = Books.FiscalYearStart;
            SheetHref = AccountingView.Report("ledger", await reports.YearStartAsync(from, ct), from.AddYears(1).AddDays(-1), account.Number);
        }

        NewKey();
        return Page();
    }
}
