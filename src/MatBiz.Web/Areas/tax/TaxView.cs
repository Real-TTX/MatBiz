using MatBiz.Contracts.Tax;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Texts;
using MatBiz.Tax;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Tax;

/// <summary>The addresses of the module and how its pages write periods, amounts and states, in the language of the page.</summary>
public static class TaxView
{
    /// <summary>The single documents of a field.</summary>
    public const string FieldsPage = TaxModule.Pages + "/Fields";

    /// <summary>The recapitulative statement.</summary>
    public const string RecapitulativePage = TaxModule.Pages + "/Recapitulative";

    /// <summary>The one-stop shop.</summary>
    public const string OssPage = TaxModule.Pages + "/Oss";

    /// <summary>The tax rates; one of them is <c>/tax/Rate</c>.</summary>
    public const string RatesPage = TaxModule.Pages + "/Rates";

    /// <summary>The form of a rate.</summary>
    public const string RatePage = TaxModule.Pages + "/Rate";

    /// <summary>The tax cases; one of them is <c>/tax/Case?key=</c>.</summary>
    public const string CasesPage = TaxModule.Pages + "/Cases";

    /// <summary>The form of a case.</summary>
    public const string CasePage = TaxModule.Pages + "/Case";

    /// <summary>The form that notes the day a return went to the tax office.</summary>
    public const string SubmittedPage = TaxModule.Pages + "/Submitted";

    /// <summary>The export for DATEV.</summary>
    public const string DatevPage = TaxModule.Pages + "/Datev";

    /// <summary>The accounts of that export.</summary>
    public const string DatevAccountsPage = DatevPage + "/Accounts";

    /// <summary>The form of an account.</summary>
    public const string DatevAccountPage = DatevPage + "/Account";

    /// <summary>The numbers of the tax adviser.</summary>
    public const string DatevSettingsPage = DatevPage + "/Settings";

    /// <summary>The closed months.</summary>
    public const string LocksPage = TaxModule.LocksPage;

    /// <summary>The form that gives a reason for findings of a check: <c>/tax/Confirm?run=&amp;code=</c>.</summary>
    public const string ConfirmPage = TaxModule.Pages + "/Confirm";

    /// <summary>The export for an auditor.</summary>
    public const string AuditPage = TaxModule.Pages + "/AuditExport";

    /// <summary>The procedure documentation; one of its sections is <c>/tax/ProcedureText?section=</c>.</summary>
    public const string ProcedurePage = TaxModule.Pages + "/Procedure";

    /// <summary>The form of what the company adds to a section.</summary>
    public const string ProcedureTextPage = TaxModule.Pages + "/ProcedureText";

    /// <summary>How long papers are kept.</summary>
    public const string RetentionPage = TaxModule.Pages + "/Retention";

    private static string Language => BizLanguages.Current;

    /// <summary>Where the tax audit begins for whoever has these rights: one who only writes the documentation goes there; null for one who may do neither.</summary>
    public static string? AuditHome(Func<string, bool> has)
    {
        ArgumentNullException.ThrowIfNull(has);
        return has(TaxModule.Audit) ? AuditPage : has(TaxModule.Manage) ? ProcedurePage : null;
    }

    /// <summary>The name of a month.</summary>
    public static string Month(int year, int month) => Period(new TaxPeriod(year, TaxPeriodKind.Month, month));

    /// <summary>Where the export begins for whoever has these rights: one who may only manage it goes to the accounts; null for one who may do neither.</summary>
    public static string? DatevHome(Func<string, bool> has)
    {
        ArgumentNullException.ThrowIfNull(has);
        return has(TaxModule.Export) ? DatevPage : has(TaxModule.Manage) ? DatevAccountsPage : null;
    }

    /// <summary>The page of the return of a period.</summary>
    public static string Return(TaxPeriod period, string? show = null, bool check = false) => Of(TaxModule.Pages, period) + (show is null ? null : "&show=" + show) + (check ? "&check=true#tax-check" : null);

    /// <summary><paramref name="page"/> with a period.</summary>
    public static string Of(string page, TaxPeriod period) => page + "?period=" + period;

    /// <summary>The documents of a field; <paramref name="current"/> for those of now at a return that was kept.</summary>
    public static string Field(string period, string field, bool current = false, int page = 1) =>
        FieldsPage + "?period=" + period + "&field=" + Uri.EscapeDataString(field) + (current ? "&current=true" : null) + (page > 1 ? "&p=" + page : null);

    /// <summary>The form of the account of a place; <paramref name="period"/> when one comes from the export and goes back there.</summary>
    public static string DatevAccount(string key, TaxPeriod? period = null) => DatevAccountPage + "?key=" + Uri.EscapeDataString(key) + (period is null ? null : "&period=" + period);

    /// <summary>The name of a period: "November 2026", "4. Quartal 2026".</summary>
    public static string Period(TaxPeriod period)
    {
        ArgumentNullException.ThrowIfNull(period);
        return period.Kind == TaxPeriodKind.Month ? period.First.ToString("MMMM yyyy", HomeClock.CultureOf(Language)) : Text.T("tax.Period.Quarter", DocumentFormat.Whole(period.Number), DocumentFormat.Whole(period.Year));
    }

    /// <summary>The same as an address writes it.</summary>
    public static string Period(string period) => TaxPeriod.TryParse(period, out var known) ? Period(known) : period;

    /// <summary>The other length around the same days: the quarter of a month, the last month of a quarter.</summary>
    public static TaxPeriod As(TaxPeriod period, TaxPeriodKind kind)
    {
        ArgumentNullException.ThrowIfNull(period);
        return period.Kind == kind ? period : TaxPeriod.Of(period.Last, kind);
    }

    /// <summary>The period before; the same one where the calendar of the module starts.</summary>
    public static TaxPeriod Before(TaxPeriod period)
    {
        ArgumentNullException.ThrowIfNull(period);
        return period.First.Year == 2000 && period.Number == 1 ? period : period.Previous;
    }

    /// <summary>The period after; the same one where the calendar of the module ends.</summary>
    public static TaxPeriod After(TaxPeriod period)
    {
        ArgumentNullException.ThrowIfNull(period);
        return period.HasNext ? period.Next : period;
    }

    /// <summary>"2 Belege in fremder Währung fehlen in den Summen: …".</summary>
    public static string LeftOut(int count) => count == 1 ? Text.T("tax.Notice.Currency.One") : Text.T("tax.Notice.Currency", count.ToString("N0", HomeClock.CultureOf(Language)));

    /// <summary>An amount with its currency.</summary>
    public static string Money(decimal amount, string currency) => DocumentFormat.Money(amount, currency, Language);

    /// <summary>The base of a field; a dash where the form asks for none.</summary>
    public static string Base(VatFieldDto field, string currency) => field is { Content: VatFieldContent.Tax } ? "\u2013" : Money(field.Base, currency);

    /// <summary>The tax of a field, input tax with a minus as it is taken off; a dash where the form asks for none.</summary>
    public static string Tax(VatFieldDto field, string currency, bool input) => field is { Content: VatFieldContent.Base } ? "\u2013" : Money(input ? -field.Tax : field.Tax, currency);

    /// <summary>A rate with its sign.</summary>
    public static string Percent(decimal percent) => DocumentFormat.PercentSign(percent, Language);

    /// <summary>A day.</summary>
    public static string Day(DateOnly? day) => DocumentFormat.Date(day, Language);

    /// <summary>"71 Belege", "1 Beleg".</summary>
    public static string Documents(int count) => count == 1 ? Text.T("tax.Documents.One") : Text.T("tax.Documents.Many", count.ToString("N0", HomeClock.CultureOf(Language)));

    /// <summary>The state of a return and its pill.</summary>
    public static (string Label, string Css) State(VatReturnState state) => (Text.T("tax.State." + state), DocumentFormat.Pill(state switch
    {
        VatReturnState.Submitted => DocumentTone.Success,
        VatReturnState.Final => DocumentTone.Info,
        _ => DocumentTone.Neutral,
    }));

    /// <summary>The state of an export for an auditor and its pill.</summary>
    public static (string Label, string Css) State(AuditExportState state) => (Text.T("tax.Audit.State." + state), DocumentFormat.Pill(state switch
    {
        AuditExportState.Done => DocumentTone.Success,
        AuditExportState.Failed => DocumentTone.Danger,
        _ => DocumentTone.Info,
    }));

    /// <summary>The share of <paramref name="part"/> in <paramref name="whole"/> in percent, rounded down: only all of them are 100.</summary>
    public static int Share(decimal part, decimal whole) => whole <= 0m ? 0 : (int)Math.Clamp(Math.Floor(part * 100m / whole), 0m, 100m);

    /// <summary>The tone of the bar of a limit.</summary>
    public static string? Tone(TaxLimitLevel level) => level switch { TaxLimitLevel.Exceeded => "error", TaxLimitLevel.Near => "warn", _ => null };
}

/// <summary>The tabs of the module: the page that is open, and the period the others open with.</summary>
/// <param name="Active">The active tab (<c>Return</c>, <c>Recapitulative</c>, <c>Oss</c>, <c>Rates</c>, <c>Cases</c>, <c>Datev</c>, <c>Locks</c>, <c>Audit</c>).</param>
/// <param name="Period">The period; null where a page has none.</param>
public sealed record TaxTabs(string Active, TaxPeriod? Period = null);

/// <summary>The switch of a period: back, on, and month or quarter.</summary>
/// <param name="Page">The page.</param>
/// <param name="Period">The period shown.</param>
/// <param name="Kinds">Whether one can choose between month and quarter.</param>
public sealed record TaxPeriodSwitch(string Page, TaxPeriod Period, bool Kinds = true);

/// <summary>A limit with its bar.</summary>
/// <param name="Label">What it is.</param>
/// <param name="Limit">The limit.</param>
/// <param name="Currency">The currency.</param>
public sealed record TaxLimitRow(string Label, TaxLimitDto Limit, string Currency);
