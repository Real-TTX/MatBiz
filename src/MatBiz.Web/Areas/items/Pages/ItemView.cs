using System.Globalization;
using MatBiz.Contracts.Items;
using MatBiz.Domain;
using MatBiz.Kernel.Texts;

namespace MatBiz.Web.Areas.Items.Pages;

/// <summary>What the pages of items write the same way: amounts, labels of kinds, states, rate classes and price modes, numbers of a form.</summary>
public static class ItemView
{
    /// <summary>The culture amounts are written in (German, or English with the euro).</summary>
    public static CultureInfo Culture(string language) => CultureInfo.GetCultureInfo(language == "en" ? "en-IE" : "de-DE");

    /// <summary>An amount as money (<c>89,00 €</c>); a dash for none.</summary>
    public static string Money(decimal? amount, string language) => amount is { } value ? value.ToString("C2", Culture(language)) : "\u2013";

    /// <summary>A number without needless places (<c>12</c>, <c>2,5</c>); empty for none.</summary>
    public static string Number(decimal? value, string language) => value is { } v ? v.ToString("0.###", Culture(language)) : string.Empty;

    /// <summary>A number as a form field takes it (<c>2.5</c>): invariant, without needless places.</summary>
    public static string Field(decimal? value) => value is { } v ? v.ToString("0.####", CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>A price as a form field takes it (<c>89.00</c>, <c>0.0125</c>): invariant, at least the cents.</summary>
    public static string PriceField(decimal? value) => value is { } v ? v.ToString("0.00##", CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>A percent with one place (<c>40,0 %</c>); a dash for none.</summary>
    public static string Percent(decimal? value, string language) => value is { } v ? v.ToString("0.0", Culture(language)) + " %" : "\u2013";

    /// <summary>
    /// A number typed into a form: <c>89.00</c>, <c>89,00</c> and <c>1.248,00</c> all count; null for empty, and for text that is no number
    /// (<paramref name="valid"/> false).
    /// </summary>
    public static decimal? Parse(string? text, out bool valid)
    {
        valid = true;
        var t = text?.Trim().Replace(" ", string.Empty, StringComparison.Ordinal).Replace("\u00a0", string.Empty, StringComparison.Ordinal) ?? string.Empty;
        if (t.Length == 0)
        {
            return null;
        }

        if (t.Contains(',', StringComparison.Ordinal))
        {
            t = t.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.');
        }

        if (decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }

        valid = false;
        return null;
    }

    /// <summary>The word of a kind.</summary>
    public static string Kind(ItemKind kind) => Text.T(kind == ItemKind.Service ? "items.Kind.Service" : "items.Kind.Goods");

    /// <summary>The word of a status.</summary>
    public static string Status(ItemStatus status) => status switch
    {
        ItemStatus.Inactive => Text.T("items.Status.Inactive"),
        ItemStatus.Discontinued => Text.T("items.Status.Discontinued"),
        _ => Text.T("items.Status.Active"),
    };

    /// <summary>The tone of the badge of a status.</summary>
    public static string Tone(ItemStatus status) => status switch
    {
        ItemStatus.Active => "mat-badge--ok",
        ItemStatus.Discontinued => "mat-badge--warn",
        _ => "mat-badge--soft",
    };

    /// <summary>
    /// The name of a rate class: the country's own (<paramref name="countryName"/>, X-04), else the module's (<c>Regelsatz</c>), else the general
    /// one of the tax engine (<c>Beherbergung</c>); never the key.
    /// </summary>
    public static string RateClass(string rateClass, string? countryName = null)
    {
        if (!string.IsNullOrWhiteSpace(countryName))
        {
            return countryName;
        }

        var key = "items.RateClass." + rateClass;
        var text = Text.T(key);
        return text != key ? text : Domain.Tax.TaxTexts.Get(Domain.Tax.TaxTexts.ClassName(rateClass), BizLanguages.Current);
    }

    /// <summary>The word of a price mode.</summary>
    public static string PriceMode(PriceMode mode) => Text.T(mode == Domain.PriceMode.Gross ? "items.PriceMode.Gross" : "items.PriceMode.Net");

    /// <summary>The word of a price mode inside a sentence (<c>netto</c>).</summary>
    public static string PriceModeInText(PriceMode mode, string language) => PriceMode(mode).ToLower(Culture(language));
}
