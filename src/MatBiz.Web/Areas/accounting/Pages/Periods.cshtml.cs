using MatBiz.Accounting.Business;
using MatBiz.Contracts.Accounting;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting.Pages;

/// <summary>The months of the books (<c>/accounting/Periods?year=</c>): what keeps each of them open, and the button that closes the next one for good.</summary>
[RequireRight(AccountingRights.Read)]
public sealed class PeriodsModel(PeriodService periods, BooksService books, ICompanyClock clock, IBizHost host) : AccountingPageModel(host, books)
{
    [BindProperty(SupportsGet = true)]
    public int? Year { get; set; }

    [BindProperty]
    public int Month { get; set; }

    public IReadOnlyList<PeriodDto> Periods { get; private set; } = [];

    /// <summary>Whether the books have an earlier year.</summary>
    public bool HasYearBefore => Books.BookFrom is { } from && Year > from.Year;

    /// <summary>Whether there is a later year.</summary>
    public bool HasYearAfter { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await ReadyAsync(ct))
        {
            return ToSetup();
        }

        // opened without a year it shows the one with the next month to close
        var today = await clock.TodayAsync(ct);
        var first = Books.BookFrom!.Value.Year;
        var next = Books.ClosedUntil is { } until ? until.AddDays(1).Year : first;
        Year = Math.Clamp(Year ?? next, first, Math.Max(first, today.Year));
        HasYearAfter = Year < today.Year;
        Periods = await periods.ListAsync(Year.Value, ct);
        return Page();
    }

    public Task<IActionResult> OnPostCloseAsync(CancellationToken ct)
    {
        var back = AccountingView.PeriodsPage + "?year=" + Year;
        return Year is not { } year ? Task.FromResult<IActionResult>(NotFound()) : TryAsync(
            async () =>
            {
                await periods.CloseAsync(year, Month, ct);
                Flash(Text.T("accounting.Flash.PeriodClosed", AccountingView.Month(year, Month)));
                return Redirect(back);
            },
            BackTo(back));
    }
}
