using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>Notes the day a kept return went to the tax office and its reference (<c>/tax/Submitted?period=2026-11</c>).</summary>
[RequireRight(TaxModule.Returns)]
public sealed class SubmittedModel(VatReturnService returns, ICompanyClock clock, IBizHost host) : TaxPageModel(host)
{
    /// <summary>The return the form was drawn for: a corrected one somebody kept since is not the one that went to the tax office.</summary>
    [BindProperty]
    public Guid? ReturnId { get; set; }

    [BindProperty]
    public DateOnly? Date { get; set; }

    [BindProperty]
    public string? Reference { get; set; }

    /// <summary>The period.</summary>
    public TaxPeriod Period { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(async () =>
    {
        if (await LoadAsync(ct) is not { ReturnId: { } id } kept)
        {
            return Redirect(TaxView.Return(Period));
        }

        ReturnId = id;
        Date = kept.SubmittedDate ?? await clock.TodayAsync(ct);
        Reference = kept.Reference;
        return Page();
    });

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            if (await LoadAsync(ct) is not { ReturnId: { } id })
            {
                return Redirect(TaxView.Return(Period));
            }

            if (ReturnId != id)
            {
                // the form stays with the return it was drawn for: whoever opens it again has seen the new one
                AddError(null, Text.T("tax.Error.NewerReturn"));
                return Page();
            }

            await returns.MarkSubmittedAsync(id, new VatSubmittedInput(Date ?? default, Reference), ct);
            Flash(Text.T("tax.Flash.Submitted"));
            return Redirect(TaxView.Return(Period));
        },
        async () =>
        {
            await LoadAsync(ct);
            return Page();
        });

    private async Task<VatReturnDto> LoadAsync(CancellationToken ct)
    {
        Period = PeriodOr(await returns.LastPeriodAsync(ct));
        return await returns.ComputeAsync(Period, ct);
    }
}
