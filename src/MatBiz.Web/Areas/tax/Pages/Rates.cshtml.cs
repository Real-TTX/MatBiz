using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>The tax rates that hold (<c>/tax/Rates</c>): those of the country and the company's own, which open for a change.</summary>
[RequireRight(TaxModule.Read)]
public sealed class RatesModel(TaxSettingsService settings, IBizHost host) : TaxPageModel(host)
{
    /// <summary>The rates.</summary>
    public IReadOnlyList<RateDto> Rates { get; private set; } = [];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(async () =>
    {
        Rates = await settings.RatesAsync(ct);
        return Page();
    });
}
