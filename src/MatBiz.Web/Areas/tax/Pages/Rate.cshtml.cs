using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>One of the company's own tax rates (<c>/tax/Rate?id=</c>, without an id a new one).</summary>
[RequireRight(TaxModule.Manage)]
public sealed class RateModel(TaxSettingsService settings, IBizHost host) : TaxPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The revision of the rate when the form was drawn.</summary>
    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Country { get; set; }

    [BindProperty]
    public string? RateClass { get; set; }

    [BindProperty]
    public string? Percent { get; set; }

    [BindProperty]
    public DateOnly? ValidFrom { get; set; }

    [BindProperty]
    public DateOnly? ValidTo { get; set; }

    /// <summary>The countries to choose from.</summary>
    public IReadOnlyList<Choice> Countries { get; private set; } = [];

    /// <summary>The classes to choose from.</summary>
    public IReadOnlyList<Choice> Classes { get; private set; } = [];

    /// <summary>Whether MatBiz knows the rates of the country itself: only those of the company's own, the first one of the list.</summary>
    public bool HasStandard => Countries.Count > 0 && Country == Countries[0].Value;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(async () =>
    {
        await ChoicesAsync(ct);
        if (Id is { } id)
        {
            if ((await settings.RatesAsync(ct)).FirstOrDefault(r => r.Id == id) is not { } rate)
            {
                return NotFound();
            }

            (Country, RateClass, Percent) = (rate.Country, rate.RateClass, DocumentFormat.Percent(rate.Percent, Language));
            (ValidFrom, ValidTo, Revision) = (rate.ValidFrom, rate.ValidTo, rate.Revision);
        }
        else
        {
            (Country, RateClass) = (Countries[0].Value, Classes[0].Value);
        }

        return Page();
    });

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            if (!DocumentFormat.TryRead(Percent, Language, out var percent))
            {
                AddError(nameof(Percent), Text.T("tax.Error.PercentInvalid"));
            }

            if (!ModelState.IsValid)
            {
                // a day nobody can read is no "without an end"
                return await AgainAsync(ct);
            }

            await settings.SaveRateAsync(new RateInput(Country ?? string.Empty, RateClass ?? string.Empty, percent, ValidFrom ?? default, ValidTo), Id, Revision, ct);
            Flash(Text.T("tax.Flash.RateSaved"));
            return Redirect(TaxView.RatesPage);
        },
        () => AgainAsync(ct));

    /// <summary>Takes the rate away.</summary>
    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            await settings.DeleteRateAsync(Id ?? Guid.Empty, Revision, ct);
            Flash(Text.T("tax.Flash.RateDeleted"));
            return Redirect(TaxView.RatesPage);
        },
        () => AgainAsync(ct));

    private async Task<IActionResult> AgainAsync(CancellationToken ct)
    {
        await ChoicesAsync(ct);
        return Page();
    }

    private async Task ChoicesAsync(CancellationToken ct)
    {
        Countries = [.. (await settings.RateCountriesAsync(ct)).Select(c => new Choice(c.Code, c.Name))];
        Classes = [.. (await settings.RateClassesAsync(ct)).Select(c => new Choice(c.Key, c.Name))];
    }
}
