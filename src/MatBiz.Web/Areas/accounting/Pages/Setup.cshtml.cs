using MatBiz.Accounting;
using MatBiz.Accounting.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Accounting.Pages;

/// <summary>How the books are kept (<c>/accounting/Setup</c>): the chart, the first day, and whether MatBiz books by itself. Every other page leads here until somebody said it.</summary>
[RequireRight(AccountingRights.Read)]
public sealed class SetupModel(BooksService books, IBizHost host) : AccountingPageModel(host, books)
{
    private readonly BooksService _books = books;

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public DatevChart? Chart { get; set; }

    [BindProperty]
    public DateOnly? BookFrom { get; set; }

    [BindProperty]
    public bool AutoPost { get; set; }

    /// <summary>The charts to choose from.</summary>
    public IReadOnlyList<Choice> Charts { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        await ReadyAsync(ct);

        // without a chart nothing could be booked yet: first the accounts, then the switch
        (Revision, Chart, BookFrom, AutoPost) = Books.IsSetUp ? ((long?)Books.Revision, Books.Chart, Books.BookFrom, Books.AutoPost)
            : ((long?)null, Books.Charts[0], Books.FiscalYearStart, Books.Charts[0] != DatevChart.None);
        return Show();
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var before = await ReadyAsync(ct);
            if (Chart is not { } chart)
            {
                AddError(nameof(Chart), Text.T("accounting.Error.ChartUnknown"));
                return Show();
            }

            NeedDay(BookFrom, nameof(BookFrom));
            if (!ModelState.IsValid)
            {
                return Show();
            }

            var saved = await _books.SaveAsync(new BooksInput { Chart = chart, BookFrom = BookFrom, AutoPost = AutoPost, Revision = Revision }, ct);
            Flash(Text.T(before ? "accounting.Flash.Saved" : "accounting.Flash.SetUp"));
            return Redirect(before ? AccountingView.SetupPage : saved.Chart == DatevChart.None ? AccountingView.AccountsPage : AccountingModule.JournalPage);
        },
        async ex =>
        {
            await ReadyAsync(ct);
            AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
            return Show();
        });

    private PageResult Show()
    {
        Charts = [.. Books.Charts.Select(c => new Choice(c.ToString(), Text.T("accounting.Chart." + c)))];
        return Page();
    }
}
