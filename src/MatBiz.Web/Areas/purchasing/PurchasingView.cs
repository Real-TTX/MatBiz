using MatBiz.Kernel.Texts;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Purchasing;

/// <summary>What the pages of purchasing write the same way: prices, quantities, days and the ways to its pages.</summary>
public static class PurchasingView
{
    private static string Language => BizLanguages.Current;

    /// <summary>An amount of money, two places.</summary>
    public static string Money(decimal amount, string? currency) => DocumentFormat.Money(amount, currency, Language);

    /// <summary>An amount as a script reads it (<c>84.00</c>).</summary>
    public static string Invariant(decimal? amount) => (amount ?? 0m).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A price of one unit: two places, up to four when it has them.</summary>
    public static string Price(decimal price, string? currency) =>
        decimal.Round(price, 2) == price ? Money(price, currency) : DocumentFormat.Price(price, Language) + DocumentFormat.Nbsp + DocumentFormat.Symbol(currency);

    /// <summary>A quantity with its unit, never broken apart.</summary>
    public static string Quantity(decimal quantity, string? unit = null) => (quantity < 0m ? "\u2212" : null) + DocumentFormat.QuantityUnit(Math.Abs(quantity), unit, Language);

    /// <summary>A day; a dash for none.</summary>
    public static string Day(DateOnly? day) => DocumentFormat.Date(day, Language);

    /// <summary>How long goods take (<c>5 Tage</c>).</summary>
    public static string Days(int days) => days switch
    {
        0 => "\u2013",
        1 => Text.T("purchasing.Days.One"),
        _ => Text.T("purchasing.Days", days),
    };

    /// <summary>The page of a condition.</summary>
    public static string ConditionHref(Guid id, string? from = null) => "/purchasing/Conditions/Edit?id=" + id.ToString("D") + (from is null ? null : "&from=" + from);

    /// <summary>The page of the sources of an item.</summary>
    public static string ItemHref(Guid item) => "/purchasing/Item?id=" + item.ToString("D");

    /// <summary>The page of a supplier.</summary>
    public static string SupplierHref(Guid supplier) => "/purchasing/Supplier?id=" + supplier.ToString("D");
}
