using System.Globalization;
using MatBill.Domain.Billing;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Texts;
using MatBiz.Subscriptions;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Subscriptions;

/// <summary>How the pages of the module write a subscription, in the language of the page.</summary>
public static class SubscriptionView
{
    private static string Language => BizLanguages.Current;

    /// <summary>An amount with its currency.</summary>
    public static string Money(decimal amount, string currency) => DocumentFormat.Money(amount, currency, Language);

    /// <summary>A day; a dash for none.</summary>
    public static string Day(DateOnly? day) => DocumentFormat.Date(day, Language);

    /// <summary>A day with its weekday.</summary>
    public static string DayLong(DateOnly day) => day.ToString("ddd", DocumentFormat.Culture(Language)) + " " + Day(day);

    /// <summary>How often: "monatlich".</summary>
    public static string Interval(RecurrenceInterval interval) => Text.T("subscriptions.Interval." + interval);

    /// <summary>"Einzelpreis (netto)": the price of a line, named as net or gross.</summary>
    public static string UnitPrice(PriceMode mode) => Text.T("subscriptions.Field.UnitPrice." + mode);

    /// <summary>Where a subscription stands, and its pill: what went wrong goes before "aktiv".</summary>
    public static (string Key, string Label, string Css) State(SubscriptionDto subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        var (key, tone) = subscription switch
        {
            { Status: SubscriptionStatus.Ended } => ("Ended", DocumentTone.Neutral),
            { Status: SubscriptionStatus.Paused, Started: null } => ("New", DocumentTone.Info),
            { Status: SubscriptionStatus.Paused } => ("Paused", DocumentTone.Warning),
            { LastError: not null } => ("Failed", DocumentTone.Danger),
            { CancelledOn: not null } => ("Cancelled", DocumentTone.Warning),
            _ => ("Active", DocumentTone.Success),
        };
        return (key, Text.T("subscriptions.State." + key), DocumentFormat.Pill(tone));
    }

    /// <summary>What a run did, and its pill.</summary>
    public static (string Label, string Css) Run(SubscriptionRunDto run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return (Text.T("subscriptions.Run." + run.Status), DocumentFormat.Pill(run.Status == SubscriptionRunStatus.Created ? DocumentTone.Success : DocumentTone.Danger));
    }

    /// <summary>"12 Monate", "1 Monat", "keine" for 0.</summary>
    public static string Months(int months) => Counted("subscriptions.Months", months);

    /// <summary>"30 Tage", "1 Tag", "keine" for 0.</summary>
    public static string Days(int days) => Counted("subscriptions.Days", days);

    /// <summary>The page of a subscription, on one of its tabs.</summary>
    public static string Details(Guid id, string? tab = null) => SubscriptionsModule.DetailsPage + "?id=" + id.ToString("D") + (tab is null ? string.Empty : "&tab=" + tab);

    /// <summary>The form of a subscription.</summary>
    public static string Edit(Guid id) => SubscriptionsModule.EditPage + "?id=" + id.ToString("D");

    /// <summary>The page of an invoice.</summary>
    public static string Invoice(Guid id) => "/Open/" + InvoicingDocuments.Invoice + "/" + id.ToString("D");

    private static string Counted(string key, int count) => count switch
    {
        0 => Text.T(key + ".None"),
        1 => Text.T(key + ".One"),
        _ => Text.T(key, count.ToString(CultureInfo.InvariantCulture)),
    };
}
