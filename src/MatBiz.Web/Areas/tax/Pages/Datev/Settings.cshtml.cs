using MatBiz.Contracts.Tax;
using MatBiz.Domain.Datev;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages.Datev;

/// <summary>The numbers of the tax adviser and how the export books (<c>/tax/Datev/Settings</c>).</summary>
[RequireRight(TaxModule.Manage)]
public sealed class SettingsModel(DatevSettingsService settings, IBizHost host) : TaxPageModel(host)
{
    [BindProperty]
    public long Revision { get; set; }

    [BindProperty]
    public int? Consultant { get; set; }

    [BindProperty]
    public int? Client { get; set; }

    [BindProperty]
    public int FiscalYearStartMonth { get; set; } = 1;

    [BindProperty]
    public int AccountLength { get; set; } = 4;

    [BindProperty]
    public DatevChart Chart { get; set; }

    [BindProperty]
    public DatevPartyMode PartyMode { get; set; }

    [BindProperty]
    public int? DebtorFrom { get; set; }

    [BindProperty]
    public int? CreditorFrom { get; set; }

    [BindProperty]
    public bool TaxDayColumns { get; set; }

    /// <summary>Whether customers and suppliers have numbers already: then the length of the accounts stays.</summary>
    public bool HasParties { get; private set; }

    /// <summary>The months.</summary>
    public IReadOnlyList<Choice> Months { get; private set; } = [];

    /// <summary>The lengths of an account.</summary>
    public IReadOnlyList<Choice> Lengths { get; } = [.. Enumerable.Range(4, 5).Select(Number)];

    /// <summary>The charts.</summary>
    public IReadOnlyList<Choice> Charts { get; } = [.. Enum.GetValues<DatevChart>().Select(c => new Choice(c.ToString(), Text.T("tax.Datev.Chart." + c)))];

    /// <summary>One account for everybody, or one each.</summary>
    public IReadOnlyList<Choice> Modes { get; } = [.. Enum.GetValues<DatevPartyMode>().Select(m => new Choice(m.ToString(), Text.T("tax.Datev.PartyMode." + m)))];

    /// <summary>Where one goes back to.</summary>
    public string BackHref => !Has(TaxModule.Export) ? TaxView.DatevAccountsPage : TaxView.DatevPage + (string.IsNullOrEmpty(PeriodText) ? null : "?period=" + Uri.EscapeDataString(PeriodText));

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(async () =>
    {
        var known = await LoadAsync(ct);
        (Consultant, Client, FiscalYearStartMonth, AccountLength, Chart) = (known.Consultant, known.Client, known.FiscalYearStartMonth, known.AccountLength, known.Chart);
        (PartyMode, DebtorFrom, CreditorFrom, TaxDayColumns, Revision) = (known.PartyMode, known.DebtorFrom, known.CreditorFrom, known.TaxDayColumns, known.Revision);
        return Page();
    });

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            if (!ModelState.IsValid)
            {
                await LoadAsync(ct);
                return Page();
            }

            var input = new DatevSettingsInput
            {
                Consultant = Consultant, Client = Client, FiscalYearStartMonth = FiscalYearStartMonth, AccountLength = AccountLength, Chart = Chart, PartyMode = PartyMode, DebtorFrom = DebtorFrom,
                CreditorFrom = CreditorFrom, TaxDayColumns = TaxDayColumns,
            };
            await settings.SaveAsync(input, Revision, ct);
            Flash(Text.T("tax.Flash.DatevSettings"));
            return Redirect(BackHref);
        },
        async () =>
        {
            await LoadAsync(ct);
            return Page();
        });

    private static Choice Number(int number) => new(number.ToString(System.Globalization.CultureInfo.InvariantCulture), number.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private async Task<DatevSettingsDto> LoadAsync(CancellationToken ct)
    {
        var known = await settings.GetAsync(ct);
        HasParties = known.Parties > 0;
        Months = [.. Enumerable.Range(1, 12).Select(m => new Choice(Number(m).Value, HomeClock.CultureOf(Language).DateTimeFormat.GetMonthName(m)))];
        return known;
    }
}
