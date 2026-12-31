using System.Globalization;
using MatBiz.Accounting;
using MatBiz.Accounting.Business;
using MatBiz.Contracts.Accounting;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Accounting;

/// <summary>Which tab of the module a page belongs to, and how much waits.</summary>
/// <param name="Active">The name of the tab.</param>
/// <param name="Unposted">How much is not booked.</param>
public sealed record AccountingTabs(string Active, int Unposted = 0);

/// <summary>How the pages of the module write amounts, days and states, in the language of the page, and where they are.</summary>
public static class AccountingView
{
    /// <summary>The page that sets the books up.</summary>
    public const string SetupPage = AccountingModule.Pages + "/Setup";

    /// <summary>The accounts.</summary>
    public const string AccountsPage = AccountingModule.Pages + "/Accounts";

    /// <summary>The accounts of the taxes.</summary>
    public const string RulesPage = AccountingModule.Pages + "/Rules";

    /// <summary>The months.</summary>
    public const string PeriodsPage = AccountingModule.Pages + "/Periods";

    /// <summary>Where the documents of a month are locked (S-03).</summary>
    public const string LocksPage = "/tax/Locks";

    /// <summary>The right the pages of the taxes ask for; nobody is led to one that refuses them.</summary>
    public const string ReadTaxes = "tax.read";

    /// <summary>The right to lock the documents of a month: without it that page has no button for it.</summary>
    public const string LockTaxes = "tax.lock";

    /// <summary>The accounts for DATEV (S-02).</summary>
    public const string DatevAccountsPage = "/tax/Datev/Accounts";

    private static string Language => BizLanguages.Current;

    /// <summary>An amount with its currency.</summary>
    public static string Money(decimal amount, string currency) => DocumentFormat.Money(amount, currency, Language);

    /// <summary>An amount of a column whose heading says what it is; nothing for zero.</summary>
    public static string Side(decimal amount) => amount == 0m ? string.Empty : amount.ToString("N2", DocumentFormat.Culture(Language));

    /// <summary>An amount as a form field takes it; empty for zero.</summary>
    public static string Field(decimal amount) => DocumentFormat.Amount(amount, Language, blankZero: true);

    /// <summary>A balance with the side it stands on: "1.190,00 S".</summary>
    public static string Balance(decimal balance) =>
        Math.Abs(balance).ToString("N2", DocumentFormat.Culture(Language)) + (balance == 0m ? null : "\u00a0" + Text.T(balance > 0m ? "accounting.Side.Debit" : "accounting.Side.Credit"));

    /// <summary>An amount without a currency for a test to read.</summary>
    public static string Plain(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>A day.</summary>
    public static string Day(DateOnly? day) => DocumentFormat.Date(day, Language);

    /// <summary>A moment in the zone of the one who looks.</summary>
    public static string Moment(DateTime utc, string zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById(zone)).ToString("g", DocumentFormat.Culture(Language));

    /// <summary>A month by its name.</summary>
    public static string Month(int year, int month) => new DateOnly(year, month, 1).ToString("MMMM yyyy", DocumentFormat.Culture(Language));

    /// <summary>Where something that was not booked stands, and its pill.</summary>
    public static (string Label, string Css) State(UnpostedState state) => (Text.T("accounting.Unposted.State." + state), DocumentFormat.Pill(state switch
    {
        UnpostedState.Open => DocumentTone.Warning,
        UnpostedState.Booked => DocumentTone.Success,
        _ => DocumentTone.Neutral,
    }));

    /// <summary>Where a month stands, and its pill.</summary>
    public static (string Label, string Css) State(BooksPeriodState state) => (Text.T("accounting.Period.State." + state), DocumentFormat.Pill(state switch
    {
        BooksPeriodState.Closed => DocumentTone.Success,
        BooksPeriodState.Ready => DocumentTone.Info,
        BooksPeriodState.NotLocked or BooksPeriodState.Unposted => DocumentTone.Warning,
        _ => DocumentTone.Neutral,
    }));

    /// <summary>The page of an entry.</summary>
    public static string Entry(Guid id) => AccountingModule.EntryPage + "?id=" + id.ToString("D");

    /// <summary>The page of an entry that is being written.</summary>
    public static string Draft(Guid id) => AccountingModule.Pages + "/Draft?id=" + id.ToString("D");

    /// <summary>The form with the day and the text of an entry; of a new one without <paramref name="id"/>.</summary>
    public static string EditDraft(Guid? id = null, Guid? unposted = null) =>
        AccountingModule.Pages + "/DraftEdit" + (id is { } known ? "?id=" + known.ToString("D") : unposted is { } open ? "?unposted=" + open.ToString("D") : null);

    /// <summary>The page of a line; of a new one without <paramref name="line"/>.</summary>
    public static string Line(Guid draft, Guid? line = null) => AccountingModule.Pages + "/Line?id=" + draft.ToString("D") + (line is { } known ? "&line=" + known.ToString("D") : null);

    /// <summary>The page of an account.</summary>
    public static string Account(Guid? id = null) => AccountingModule.AccountPage + (id is { } known ? "?id=" + known.ToString("D") : null);

    /// <summary>The page with the account of a tax.</summary>
    public static string Rule(string key) => AccountingModule.Pages + "/Rule?place=" + Uri.EscapeDataString(key);

    /// <summary>The page of something that is not booked.</summary>
    public static string Unposted(Guid id) => AccountingModule.Pages + "/UnpostedItem?id=" + id.ToString("D");

    /// <summary>A report.</summary>
    public static string Report(string report, DateOnly? from, DateOnly? to, string? account = null) =>
        $"{AccountingModule.ReportsPage}?report={report}&from={DocumentFormat.Iso(from)}&to={DocumentFormat.Iso(to)}" + (account is null ? null : "&account=" + Uri.EscapeDataString(account));

    /// <summary>The page of the record an entry was made of; null for one without.</summary>
    public static string? Reference(string? type, Guid? id) => type is not null && id is { } known ? $"/Open/{type}/{known:D}" : null;

    /// <summary>Where the reason of something that is not booked is settled; null when there is no page for it, or not for the one who looks.</summary>
    public static string? Fix(UnpostedDto item, Func<string, bool> has)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(has);
        return item.State != UnpostedState.Open ? null : item.Code switch
        {
            LedgerGapCode.AccountMissing or LedgerGapCode.KeyMissing when item.Key is { } key && has("tax.manage") => "/tax/Datev/Account?key=" + Uri.EscapeDataString(key),
            LedgerGapCode.TaxAccountMissing when item.Key is { } key && has(AccountingRights.Manage) => Rule(key),
            LedgerGapCode.AccountClosed when item.Key is { } number => AccountsPage + "?q=" + Uri.EscapeDataString(number),
            LedgerGapCode.ChartDiffers when has("tax.manage") => DatevAccountsPage,
            _ => null,
        };
    }

    /// <summary>The kinds of account.</summary>
    public static IReadOnlyList<MatUi.Razor.Choice> Types() => [.. Enum.GetValues<LedgerAccountType>().Select(t => new MatUi.Razor.Choice(t.ToString(), Text.T("accounting.Type." + t)))];

    /// <summary>The names of the file of a report.</summary>
    public static string Source(string report) => report switch
    {
        "ledger" => ReportLists.Ledger,
        "vat" => ReportLists.Vat,
        "result" => ReportLists.Result,
        _ => ReportLists.Balances,
    };
}
