using System.Globalization;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Reports;
using MatBiz.Kernel.Texts;
using MatBiz.Used;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Used;

/// <summary>How the pages of used goods write amounts, days and states, and the ways between them.</summary>
public static class UsedView
{
    /// <summary>The kinds of period the margins are shown for: a return is made for a month, a quarter or a year.</summary>
    public static IReadOnlyList<PeriodKind> Periods { get; } = [PeriodKind.Month, PeriodKind.Quarter, PeriodKind.Year];

    private static string Language => BizLanguages.Current;

    /// <summary>An amount with its currency.</summary>
    public static string Money(decimal amount, string? currency) => DocumentFormat.Money(amount, currency, Language);

    /// <summary>A purchase price: two places, up to four when it has them; a dash for none.</summary>
    public static string Price(decimal? price, string? currency) =>
        price is not { } known ? "\u2013" : decimal.Round(known, 2) == known ? Money(known, currency) : DocumentFormat.Price(known, Language) + DocumentFormat.Nbsp + DocumentFormat.Symbol(currency);

    /// <summary>An amount as a script reads it.</summary>
    public static string Invariant(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>A day; a dash for none.</summary>
    public static string Day(DateOnly? day) => DocumentFormat.Date(day, Language);

    /// <summary>A rate (<c>19 %</c>).</summary>
    public static string Rate(decimal percent) => DocumentFormat.PercentSign(percent, Language);

    /// <summary>Whether a piece can still be sold, and its pill.</summary>
    public static (string Label, string Css) Status(UsedItemStatus status) =>
        (Text.T("used.Status." + status), DocumentFormat.Pill(status == UsedItemStatus.Sold ? DocumentTone.Neutral : DocumentTone.Success));

    /// <summary>The tab of an item.</summary>
    public static string Item(Guid id) => UsedModule.ItemPage + "?id=" + id.ToString("D");

    /// <summary>The form of a piece.</summary>
    public static string ItemEdit(Guid id) => UsedModule.ItemEditPage + "?id=" + id.ToString("D");

    /// <summary>A voucher.</summary>
    public static string Voucher(Guid id) => UsedModule.VoucherPages + "/Details?id=" + id.ToString("D");

    /// <summary>A new voucher for an item.</summary>
    public static string NewVoucher(Guid item) => UsedModule.VoucherPages + "/New?item=" + item.ToString("D");

    /// <summary>A document of another module.</summary>
    public static string Document(string type, Guid id) => "/Open/" + type + "/" + id.ToString("D");

    /// <summary>The margins of a period.</summary>
    public static string Margins(PeriodKind kind, DateOnly day, InvoiceDateKind by) =>
        UsedModule.MarginPage + "?period=" + kind.ToString().ToLowerInvariant() + "&from=" + DocumentFormat.Iso(day) + "&by=" + by;
}
