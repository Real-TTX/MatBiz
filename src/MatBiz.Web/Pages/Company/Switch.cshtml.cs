using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company;

/// <summary>
/// The switch to another company (<c>POST /Company/Switch</c>, the shell draws the choice with K-11): goes there
/// (<see cref="CompanySwitchPageModel.SwitchToAsync"/>) and back to <see cref="ReturnUrl"/> when that is an address of MatBiz.
/// </summary>
public sealed class SwitchModel(IBizHost host, CompanyResolver resolver, CompanyMemberService members) : CompanySwitchPageModel(host, resolver, members)
{
    /// <summary>The company to work in.</summary>
    [BindProperty]
    public Guid Id { get; set; }

    /// <summary>Where to go afterwards: a local address, else the start page.</summary>
    [BindProperty]
    public string? ReturnUrl { get; set; }

    public IActionResult OnGet() => LocalRedirect("/");

    public async Task<IActionResult> OnPostAsync(CancellationToken ct) =>
        await SwitchToAsync(Id, ct) ? Back(ReturnUrl, "/") : StatusCode(StatusCodes.Status403Forbidden);
}
