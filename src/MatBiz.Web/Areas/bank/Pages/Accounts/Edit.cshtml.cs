using MatBiz.Bank;
using MatBiz.Bank.Business;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Bank.Pages.Accounts;

/// <summary>An account (<c>/bank/Accounts/Edit</c>): new without <c>?id=</c>, else with the files that were read into it. Without the right to manage accounts it is read only.</summary>
[RequireRight(BankRights.Read)]
public sealed class EditModel(BankAccountService accounts, StatementImportService imports, ICompanyReader companies, IBizHost host) : BankPage(host)
{
    /// <summary>The files the page shows.</summary>
    private const int Shown = 50;

    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The id of a new account: the form sent twice creates one.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Iban { get; set; }

    [BindProperty]
    public string? Bic { get; set; }

    [BindProperty]
    public string? BankName { get; set; }

    [BindProperty]
    public string? Currency { get; set; }

    [BindProperty]
    public bool IsActive { get; set; } = true;

    /// <summary>The account as it is stored; null for a new one.</summary>
    public StatementAccountDto? Stored { get; private set; }

    /// <summary>The files read into it, the newest first.</summary>
    public IReadOnlyList<StatementImportDto> Imports { get; private set; } = [];

    /// <summary>The day of an instant for the one who looks.</summary>
    public string Day(DateTime utc) => BankView.Day(DateOnly.FromDateTime(HomeClock.Local(utc, TimeZone)));

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        if (Stored is { } a)
        {
            (Revision, Name, Iban, Bic, BankName, Currency, IsActive) = (a.Revision, a.Name, MatBiz.Domain.Companies.Iban.Format(a.Iban), a.Bic, a.BankName, a.Currency, a.IsActive);
        }
        else if (!Has(BankRights.Manage))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        else
        {
            (Key, Currency) = (Guid.CreateVersion7(), (await companies.CurrentAsync(ct)).Currency);
        }

        return Page();
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            var input = new StatementAccountInput { Id = Id ?? (Key == Guid.Empty ? null : Key), Name = Name, Iban = Iban, Bic = Bic, BankName = BankName, Currency = Currency, IsActive = IsActive };
            await accounts.SaveAsync(input, Revision, create: Id is null, ct);
            Flash(Text.T(Id is null ? "bank.Flash.AccountCreated" : "bank.Flash.AccountSaved"));
            return Redirect(BankModule.Pages);
        },
        async () => await LoadAsync(ct) ? Page() : NotFound());

    /// <summary>The file of an import as it was read.</summary>
    public async Task<IActionResult> OnGetFileAsync(Guid import, CancellationToken ct) =>
        await imports.OpenFileAsync(import, ct) is { } file ? File(file.Content, "application/octet-stream", file.FileName) : NotFound();

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (Id is not { } id)
        {
            return true;
        }

        if (await accounts.FindAsync(id, ct) is not { } account)
        {
            return false;
        }

        Stored = account;
        Imports = await imports.ImportsAsync(id, Shown, ct);
        return true;
    }
}
