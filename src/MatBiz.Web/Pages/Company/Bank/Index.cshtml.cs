using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company.Bank;

/// <summary>The bank accounts of the company (<c>/Company/Bank</c>): a list, each with its own edit page.</summary>
public sealed class IndexModel(IBizHost host, ICompanyReader reader) : CompanyPageModel(host, reader)
{
    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ?? Page();
}
