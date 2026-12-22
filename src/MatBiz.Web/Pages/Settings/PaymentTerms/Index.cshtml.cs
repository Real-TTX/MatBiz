using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.PaymentTerms;

/// <summary>
/// The payment terms of the company (<c>/Settings/PaymentTerms</c>, V-05): name, days, cash discount, the default marked; documents choose from
/// them. Over <see cref="IPaymentTerms"/>; without a company 404, without the right to manage the company 403.
/// </summary>
[RequireRight(KernelRights.CompanyManage)]
public sealed class IndexModel(IBizHost host, IPaymentTerms terms) : SettingsPageModel(host)
{
    public IReadOnlyList<PaymentTermDto> Terms { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.CompanyManage) is { } refused)
        {
            return refused;
        }

        Terms = await terms.ListAsync(ct);
        return Page();
    }
}
