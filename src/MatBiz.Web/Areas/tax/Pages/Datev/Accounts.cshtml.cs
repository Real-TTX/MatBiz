using MatBiz.Contracts.Tax;
using MatBiz.Domain.Datev;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages.Datev;

/// <summary>The accounts of the export (<c>/tax/Datev/Accounts</c>): every place with its account; a row opens its form. A template fills them.</summary>
[RequireRight(TaxModule.Read)]
public sealed class AccountsModel(DatevSettingsService settings, IBizHost host) : TaxPageModel(host)
{
    /// <summary>The places, by what they are for.</summary>
    public IReadOnlyList<IGrouping<DatevPurpose, DatevAccountDto>> Groups { get; private set; } = [];

    /// <summary>The settings.</summary>
    public DatevSettingsDto Settings { get; private set; } = null!;

    /// <summary>What can be taken over: the templates, and none of them for whoever has an own chart.</summary>
    public IReadOnlyList<DatevChart> Templates => Settings.Accounts > 0 || Settings.Chart != DatevChart.None ? [DatevChart.Skr03, DatevChart.Skr04, DatevChart.None] : [DatevChart.Skr03, DatevChart.Skr04];

    /// <summary>The purposes with a single place stand together at the end.</summary>
    public static DatevPurpose GroupOf(DatevPurpose purpose) =>
        purpose is DatevPurpose.DebtorCollective or DatevPurpose.CreditorCollective or DatevPurpose.Rounding or DatevPurpose.WriteOff or DatevPurpose.Fee ? DatevPurpose.Fee : purpose;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(() => ShowAsync(ct));

    /// <summary>Takes the accounts of a template in place of all there are, or takes them all away.</summary>
    public Task<IActionResult> OnPostTemplateAsync(DatevChart chart, long revision, CancellationToken ct) => RunAsync(
        async () =>
        {
            if (!ModelState.IsValid || !Enum.IsDefined(chart))
            {
                return BadRequest();
            }

            await settings.ApplyTemplateAsync(chart, revision, ct);
            Flash(chart == DatevChart.None ? Text.T("tax.Flash.DatevNoTemplate") : Text.T("tax.Flash.DatevTemplate", Text.T("tax.Datev.Chart." + chart)));
            return Redirect(TaxView.DatevAccountsPage);
        },
        () => ShowAsync(ct));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        Settings = await settings.GetAsync(ct);
        Groups = [.. (await settings.AccountsAsync(ct)).GroupBy(a => GroupOf(a.Purpose))];
        return Page();
    }
}
