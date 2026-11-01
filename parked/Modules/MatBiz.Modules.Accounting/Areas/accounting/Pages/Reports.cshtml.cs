using MatBiz.Modules.Accounting.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;

namespace MatBiz.Modules.Accounting.Pages;

/// <summary>The reports of a period (month, quarter or year): the profit, the VAT (output tax, input tax, payable), the trial balance.</summary>
[RequirePermission(AccountingModule.Permissions.Read)]
public sealed class ReportsModel(AccountingService accounting, IPlatformContext platform) : PageModelBase
{
    public string Period { get; private set; } = "";

    public DateOnly From { get; private set; }

    public DateOnly To { get; private set; }

    public List<AccountBalance> Balances { get; private set; } = [];

    public (decimal Revenue, decimal Expense, decimal Profit) Result { get; private set; }

    public VatReport Vat { get; private set; } = null!;

    public LinkTabsModel Tabs { get; private set; } = null!;

    public async Task OnGetAsync(string? p, int? y, int? n)
    {
        var today = accounting.Today;
        var year = y is >= 2000 and <= 2100 ? y.Value : today.Year;
        Period = p is "monat" or "quartal" ? p : "jahr";
        (From, To) = Period switch
        {
            "monat" => (new DateOnly(year, Math.Clamp(n ?? today.Month, 1, 12), 1), new DateOnly(year, Math.Clamp(n ?? today.Month, 1, 12), 1).AddMonths(1).AddDays(-1)),
            "quartal" => (new DateOnly(year, (Math.Clamp(n ?? ((today.Month - 1) / 3 + 1), 1, 4) - 1) * 3 + 1, 1), new DateOnly(year, (Math.Clamp(n ?? ((today.Month - 1) / 3 + 1), 1, 4) - 1) * 3 + 1, 1).AddMonths(3).AddDays(-1)),
            _ => (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31)),
        };
        Balances = [.. (await accounting.BalancesAsync(From, To, HttpContext.RequestAborted)).Where(b => b.Debit != 0 || b.Credit != 0)];
        Result = AccountingService.Profit(Balances);
        Vat = AccountingService.Vat(Balances);
        Tabs = new LinkTabsModel("Zeitraum",
        [
            new LinkTab("monat", "Monat", $"/accounting/Reports?p=monat&y={today.Year}&n={today.Month}", "calendar"),
            new LinkTab("quartal", "Quartal", $"/accounting/Reports?p=quartal&y={today.Year}&n={(today.Month - 1) / 3 + 1}", "calendar"),
            new LinkTab("jahr", "Jahr", $"/accounting/Reports?p=jahr&y={today.Year}", "calendar"),
        ], Period);
        Head("Auswertungen", $"{Fmt.Date(From)} bis {Fmt.Date(To)} · {platform.TenantName}", ("Finanzen", null), ("Auswertungen", null));
    }

    public string Previous => Link(-1);

    public string Next => Link(1);

    private string Link(int step) => Period switch
    {
        "monat" => $"/accounting/Reports?p=monat&y={From.AddMonths(step).Year}&n={From.AddMonths(step).Month}",
        "quartal" => $"/accounting/Reports?p=quartal&y={From.AddMonths(3 * step).Year}&n={(From.AddMonths(3 * step).Month - 1) / 3 + 1}",
        _ => $"/accounting/Reports?p=jahr&y={From.Year + step}",
    };
}
