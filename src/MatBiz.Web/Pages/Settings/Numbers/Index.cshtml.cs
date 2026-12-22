using MatBiz.Contracts.Numbers;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Numbers;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

using MatBiz.Web.Hosting;

namespace MatBiz.Web.Pages.Settings.Numbers;

/// <summary>
/// The number ranges of the company (<c>/Settings/Numbers</c>): name, module, pattern and the number that comes next, every range of the kernel
/// and of the modules that are on. Without a company 404, without <see cref="KernelRights.NumbersManage"/> 403.
/// </summary>
[RequireRight(KernelRights.NumbersManage)]
public sealed class IndexModel(IBizHost host, NumberRangeService numbers) : UiPageModel
{
    public IReadOnlyList<NumberRangeDto> Ranges { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (NumbersPage.Refuse(this, host) is { } refused)
        {
            return refused;
        }

        Ranges = await numbers.ListAsync(ct);
        return Page();
    }
}

/// <summary>What the pages of the number ranges ask first.</summary>
internal static class NumbersPage
{
    /// <summary>404 without a company, 403 without <see cref="KernelRights.NumbersManage"/>; null when the page may be shown.</summary>
    public static IActionResult? Refuse(UiPageModel page, IBizHost host)
    {
        var actor = host.Actor;
        if (actor.CompanyId is null)
        {
            return page.NotFound();
        }

        return actor.Has(KernelRights.NumbersManage) ? null : page.StatusCode(StatusCodes.Status403Forbidden);
    }
}
