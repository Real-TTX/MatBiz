using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Hosting;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>
/// The documents a figure is made of (<c>/tax/Fields?period=2026-11&amp;field=81</c>), the oldest first, with their sum: the figure itself. At a return that was kept they are the ones it was kept with,
/// <c>current=true</c> shows those of now.
/// </summary>
[RequireRight(TaxModule.Read)]
public sealed class FieldsModel(VatReturnService returns, IBizHost host) : TaxPageModel(host)
{
    /// <summary>The key of the field.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Field { get; set; }

    /// <summary>Whether to show the documents of now, not those the return was kept with.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Current { get; set; }

    /// <summary>The page of the list.</summary>
    [BindProperty(SupportsGet = true, Name = "p")]
    public int PageNumber { get; set; } = 1;

    /// <summary>The period.</summary>
    public TaxPeriod Period { get; private set; } = null!;

    /// <summary>The field with its documents.</summary>
    public VatDocumentsDto Documents { get; private set; } = null!;

    /// <summary>The currency of the figures.</summary>
    public string Currency { get; private set; } = string.Empty;

    /// <summary>Whether the return was kept, so there are two answers.</summary>
    public bool IsKept { get; private set; }

    /// <summary>Whether documents changed the figures since.</summary>
    public bool IsChanged { get; private set; }

    /// <summary>The pages.</summary>
    public PagerModel Pager { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(async () =>
    {
        Period = PeriodOr(await returns.LastPeriodAsync(ct));
        if (string.IsNullOrWhiteSpace(Field))
        {
            return Redirect(TaxView.Return(Period));
        }

        var dto = await returns.ComputeAsync(Period, ct);
        (Currency, IsKept, IsChanged) = (dto.Currency, dto.State != VatReturnState.Draft, dto.Difference is not null);
        Documents = await returns.DocumentsAsync(Period, Field, new PageQuery(PageNumber), Current, ct);
        var list = Documents.Documents;
        Pager = new PagerModel { Page = list.Page, PageSize = list.PageSize, Total = list.Matching, Url = p => TaxView.Field(Documents.Period, Field, Current, p) };
        return Page();
    });
}
