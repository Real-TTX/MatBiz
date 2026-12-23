using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages.Dunning;

/// <summary>The dunning levels of the company (<c>/payments/Dunning/Levels</c>), in their order; each has a page of its own.</summary>
[RequireRight(PaymentsModule.Read)]
public sealed class LevelsModel(DunningService dunning, IBizHost host) : PaymentPageModel(host)
{
    /// <summary>The levels.</summary>
    public IReadOnlyList<DunningLevelDto> Levels { get; private set; } = [];

    /// <summary>Whether the one who acts may change them.</summary>
    public bool MayChange => Has(PaymentsModule.Manage);

    /// <summary>Whether another one fits.</summary>
    public bool MayAdd => MayChange && Levels.Count < DunningService.MaxLevels;

    /// <summary>A number of days in the words of <paramref name="key"/>.</summary>
    public static string Days(string key, int days) => days == 1 ? Text.T(key + ".One") : Text.T(key, days);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Levels = (await dunning.LevelsAsync(ct)).Levels;
        return Page();
    }
}
