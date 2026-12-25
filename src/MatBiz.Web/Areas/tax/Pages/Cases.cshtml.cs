using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>The tax cases of the country (<c>/tax/Cases</c>), sales before purchases; each opens for what the company may change.</summary>
[RequireRight(TaxModule.Read)]
public sealed class CasesModel(TaxSettingsService settings, IBizHost host) : TaxPageModel(host)
{
    /// <summary>The cases by direction.</summary>
    public IReadOnlyList<IGrouping<TaxDirection, TaxCaseDto>> Groups { get; private set; } = [];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(async () =>
    {
        Groups = [.. (await settings.CasesAsync(ct)).GroupBy(c => c.Direction)];
        return Page();
    });

    /// <summary>The numbers of the fields a case goes to.</summary>
    public static string Fields(TaxCaseDto taxCase)
    {
        ArgumentNullException.ThrowIfNull(taxCase);
        var fields = taxCase.Fields.SelectMany(f => new[] { f.Base, f.Tax, f.InputTax }).OfType<string>().Distinct().ToList();
        return fields.Count == 0 ? "\u2013" : string.Join(", ", fields);
    }
}
