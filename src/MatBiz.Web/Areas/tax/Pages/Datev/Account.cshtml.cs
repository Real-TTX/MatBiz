using MatBiz.Contracts.Tax;
using MatBiz.Domain.Datev;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages.Datev;

/// <summary>The account of one place (<c>/tax/Datev/Account?key=</c>); "save and next" goes on to the next one nobody has filled or confirmed.</summary>
[RequireRight(TaxModule.Manage)]
public sealed class AccountModel(DatevSettingsService settings, IBizHost host) : TaxPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public string? Key { get; set; }

    /// <summary>The revision of the account when the form was drawn; 0 for none.</summary>
    [BindProperty]
    public long Revision { get; set; }

    [BindProperty]
    public string? Account { get; set; }

    [BindProperty]
    public bool Automatic { get; set; }

    [BindProperty]
    public string? TaxKey { get; set; }

    /// <summary>The place.</summary>
    public DatevAccountDto Place { get; private set; } = null!;

    /// <summary>How long the account is.</summary>
    public int Digits { get; private set; }

    /// <summary>Whether the place says how something is taxed: only then an account can be automatic or have a key.</summary>
    public bool IsTaxed => Place.CaseKey is not null;

    /// <summary>Where one goes back to: the export one came from, else the list.</summary>
    public string BackHref => string.IsNullOrEmpty(PeriodText) ? TaxView.DatevAccountsPage : TaxView.DatevPage + "?period=" + Uri.EscapeDataString(PeriodText);

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(async () =>
    {
        await LoadAsync(ct);
        (Account, Automatic, TaxKey, Revision) = (Place.Account, Place.Automatic, Place.TaxKey, Place.Revision ?? 0);
        return Page();
    });

    public Task<IActionResult> OnPostAsync(bool next, CancellationToken ct) => RunAsync(
        async () =>
        {
            await LoadAsync(ct);
            if (!ModelState.IsValid)
            {
                return Page();
            }

            var accounts = await settings.SaveAccountsAsync([new DatevAccountInput(Place.Key, Account, IsTaxed && Automatic, IsTaxed ? TaxKey : null, Revision == 0 ? null : Revision)], ct);
            if (next)
            {
                // on from here; what was passed over is not offered again
                var following = accounts.SkipWhile(a => a.Key != Place.Key).Skip(1).FirstOrDefault(a => a.Account is null ? !a.Optional : !a.Confirmed);
                if (following is not null)
                {
                    return Redirect(TaxView.DatevAccountPage + "?key=" + Uri.EscapeDataString(following.Key) + (string.IsNullOrEmpty(PeriodText) ? null : "&period=" + Uri.EscapeDataString(PeriodText)));
                }
            }

            Flash(Text.T("tax.Flash.DatevAccount"));
            return Redirect(BackHref);
        },
        async () =>
        {
            await LoadAsync(ct);
            return Page();
        });

    private async Task LoadAsync(CancellationToken ct)
    {
        Place = await settings.AccountAsync(Key ?? string.Empty, ct);
        Digits = (await settings.GetAsync(ct)).AccountLength + (DatevAccountPlan.IsPersonal(Place.Purpose) ? 1 : 0);
    }
}
