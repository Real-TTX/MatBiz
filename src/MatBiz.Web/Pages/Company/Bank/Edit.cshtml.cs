using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company.Bank;

/// <summary>A bank account of the company (<c>/Company/Bank/Edit</c>): new (without id), change, delete.</summary>
public sealed class EditModel(IBizHost host, ICompanyReader reader, CompanyService companies) : CompanyPageModel(host, reader)
{
    /// <summary>The account; null for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public string? Label { get; set; }

    [BindProperty]
    public string? BankName { get; set; }

    [BindProperty]
    public string? Iban { get; set; }

    [BindProperty]
    public string? Bic { get; set; }

    [BindProperty]
    public string? AccountHolder { get; set; }

    [BindProperty]
    public bool IsDefault { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The name the account had when the form was shown (the heading).</summary>
    [BindProperty]
    public string? Shown { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        if (Id is not { } id)
        {
            IsDefault = Company.BankAccounts.Count == 0;
            return Page();
        }

        if (Company.BankAccounts.FirstOrDefault(a => a.Id == id) is not { } account)
        {
            return NotFound();
        }

        (Label, BankName, Iban, Bic, AccountHolder, IsDefault, Revision) =
            (account.Label, account.BankName, Domain.Companies.Iban.Format(account.Iban), account.Bic, account.AccountHolder, account.IsDefault, account.Revision);
        Shown = account.Label ?? Domain.Companies.Iban.Format(account.Iban);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        try
        {
            await companies.SaveBankAccountAsync(new BankAccountInput(Id, Label, BankName, Iban, Bic, AccountHolder, IsDefault), Revision, ct);
        }
        catch (BizException ex)
        {
            Show(ex);
            return Page();
        }

        Flash(Text.T(Id is null ? "company.Bank.Created" : "company.Bank.Saved"));
        return Redirect("/Company/Bank");
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await companies.DeleteBankAccountAsync(id, Revision, ct);
        }
        catch (BizException ex)
        {
            Show(ex);
            return Page();
        }

        Flash(Text.T("company.Bank.Deleted"));
        return Redirect("/Company/Bank");
    }
}
