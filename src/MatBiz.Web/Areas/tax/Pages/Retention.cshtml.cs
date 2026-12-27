using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>How long papers are kept (<c>/tax/Retention</c>): the periods with their source, and every year with its papers and their days.</summary>
[RequireRight(TaxModule.Read)]
public sealed class RetentionModel(RetentionService retention, IBizHost host) : TaxPageModel(host)
{
    /// <summary>What there is.</summary>
    public RetentionDto Overview { get; private set; } = null!;

    /// <summary>Whether the person may change the periods.</summary>
    public bool CanChange => Has(KernelRights.SettingsManage);

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(async () =>
    {
        Overview = await retention.OverviewAsync(ct);
        return Page();
    });
}
