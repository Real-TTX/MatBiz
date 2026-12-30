using MatBiz.Accounting.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting.Pages;

/// <summary>The four reports (<c>/accounting/Reports?report=balances|ledger|vat|result&amp;from=&amp;to=</c>, the sheet with <c>&amp;account=</c>), each of them as a file too.</summary>
[RequireRight(AccountingRights.Read)]
public sealed class ReportsModel(LedgerReportService reports, AccountService accounts, BooksService books, ITransfers transfers, ICompanyClock clock, IBizHost host) : AccountingPageModel(host, books)
{
    /// <summary>How many accounts the picker offers at once.</summary>
    private const int Offered = 30;

    /// <summary>The reports in the order of the page.</summary>
    public static readonly IReadOnlyList<string> Names = ["Balances", "Ledger", "Vat", "Result"];

    /// <summary>Which one the address asks for; none is the first one.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Report { get; set; }

    /// <summary>The one that is shown, one of <see cref="Names"/>.</summary>
    public string Name { get; private set; } = Names[0];

    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    /// <summary>The number of the account of the sheet.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Account { get; set; }

    public BalancesDto? Balances { get; private set; }

    public LedgerDto? Ledger { get; private set; }

    public VatReportDto? Vat { get; private set; }

    public ResultDto? Result { get; private set; }

    /// <summary>The account that is chosen.</summary>
    public IReadOnlyList<Choice> Accounts { get; private set; } = [];

    /// <summary>The times one looks at most.</summary>
    public IReadOnlyList<(string Key, DateOnly From, DateOnly To)> Spans { get; private set; } = [];

    /// <summary>The file with what the page shows; null without the right, or while there is nothing to show.</summary>
    public string? ExportHref { get; private set; }

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (!await ReadyAsync(ct))
            {
                return ToSetup();
            }

            Name = Names.FirstOrDefault(n => string.Equals(n, Report, StringComparison.OrdinalIgnoreCase)) ?? Names[0];
            var today = await clock.TodayAsync(ct);
            var month = new DateOnly(today.Year, today.Month, 1);
            var year = Books.FiscalYearStart;
            Spans =
            [
                ("month", month, month.AddMonths(1).AddDays(-1)), ("lastMonth", month.AddMonths(-1), month.AddDays(-1)), ("year", year, year.AddYears(1).AddDays(-1)), ("lastYear", year.AddYears(-1), year.AddDays(-1)),
            ];

            // the VAT is about a month, the rest about the year
            var usual = Spans[Name == "Vat" ? 0 : 2];
            var from = From ?? usual.From;
            var to = To ?? (From is null ? usual.To : from.AddMonths(1).AddDays(-1));
            (From, To) = (from, to);
            if (!ModelState.IsValid)
            {
                return Page();
            }

            switch (Name)
            {
                case "Ledger" when await accounts.ByNumberAsync(Account, ct) is { } account:
                    Accounts = [new Choice(account.Number, account.Number + " " + account.Name)];
                    Ledger = await reports.LedgerAsync(account.Id, from, to, ct: ct);
                    break;
                case "Balances":
                    Balances = await reports.BalancesAsync(from, to, ct);
                    break;
                case "Vat":
                    Vat = await reports.VatAsync(from, to, ct);
                    break;
                case "Result":
                    Result = await reports.ResultAsync(from, to, ct);
                    break;
            }

            if (Name != "Ledger" || Ledger is not null)
            {
                ExportHref = await ListExport.HrefAsync(transfers, AccountingView.Source(Name.ToLowerInvariant()), ReportLists.Request(from, to, Ledger?.Account.Number), ct);
            }

            return Page();
        },
        ex =>
        {
            AddError(ex.Field, Said(ex));
            return Task.FromResult<IActionResult>(Page());
        });

    /// <summary>The accounts the picker offers, also those that take nothing any more.</summary>
    public async Task<IActionResult> OnGetAccountsAsync(string? q, CancellationToken ct)
    {
        var found = await accounts.SearchAsync(q, Offered + 1, activeOnly: false, ct);
        return new JsonResult(new
        {
            items = found.Take(Offered).Select(a => new { value = a.Number, name = a.Number + " " + a.Name, description = Text.T("accounting.Type." + a.Type) }), more = found.Count > Offered,
        });
    }
}
