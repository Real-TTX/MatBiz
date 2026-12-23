using System.Globalization;
using MatBiz.Domain.Documents;

namespace MatBiz.Web.Documents;

/// <summary>
/// How the document pages write and read numbers, in the language of the person, in one place for both ways (V-05): amounts to read with the sign of
/// their currency and grouping (German <c>1.234,56 €</c>, English <c>€1,234.56</c>); form fields without grouping (<c>1234,56</c>, <c>1234.56</c>), so
/// that <see cref="TryRead"/> gives back exactly what was written. <see cref="TryRead"/> reads the number the way of the language first (English: a
/// comma groups, a dot is the decimal sign; German the other way round) and only text that is no number in that language with <c>Amount.TryParse</c>.
/// </summary>
public static class DocumentFormat
{
    /// <summary>The places a form field writes: all a value has (saving without a change never rounds).</summary>
    private const string AllPlaces = "##########################";

    /// <summary>The culture of <paramref name="language"/> (English with the euro: <c>en-IE</c>).</summary>
    public static CultureInfo Culture(string? language) =>
        CultureInfo.GetCultureInfo(language is not null && language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-IE" : "de-DE");

    /// <summary>The classes of the pill of a state in its <paramref name="tone"/>.</summary>
    public static string Pill(DocumentTone tone) => tone switch
    {
        DocumentTone.Info => "mat-pill mat-pill--info",
        DocumentTone.Success => "mat-pill mat-pill--ok",
        DocumentTone.Warning => "mat-pill mat-pill--warn",
        DocumentTone.Danger => "mat-pill mat-pill--error",
        _ => "mat-pill mat-pill--plain",
    };

    /// <summary>The sign of a currency (<c>€</c> for EUR, else the code).</summary>
    public static string Symbol(string? currency) => currency?.ToUpperInvariant() switch
    {
        null or "" or "EUR" => "\u20ac",
        "USD" => "$",
        "GBP" => "\u00a3",
        "CHF" => "CHF",
        var other => other,
    };

    /// <summary>An amount with its currency (<c>5.500,20 €</c>, <c>€5,500.20</c>).</summary>
    public static string Money(decimal amount, string? currency, string? language)
    {
        var format = (NumberFormatInfo)Culture(language).NumberFormat.Clone();
        format.CurrencySymbol = Symbol(currency);
        return Glue(amount.ToString("C2", format));
    }

    /// <summary>An amount as a form field takes it (<c>1234,56</c>, without grouping); empty for zero when <paramref name="blankZero"/>.</summary>
    public static string Amount(decimal? amount, string? language, bool blankZero = false) =>
        amount is not { } value || (blankZero && value == 0m) ? string.Empty : value.ToString("0.00" + AllPlaces, Culture(language));

    /// <summary>A price as a form field takes it: two places, up to four when it has them (<c>0,325</c>), without grouping.</summary>
    public static string Price(decimal? price, string? language) =>
        price is { } value ? value.ToString("0.00" + AllPlaces, Culture(language)) : string.Empty;

    /// <summary>A quantity as a form field takes it, without needless places and without grouping (<c>1200</c>, <c>2,5</c>).</summary>
    public static string Quantity(decimal? quantity, string? language) =>
        quantity is { } value ? value.ToString("0." + AllPlaces, Culture(language)) : string.Empty;

    /// <summary>A quantity to read, with grouping (<c>1.200</c>, <c>2,5</c>).</summary>
    public static string QuantityText(decimal? quantity, string? language) =>
        quantity is { } value ? value.ToString("#,0.###", Culture(language)) : string.Empty;

    /// <summary>A number of a field of the type or of an extension as the form takes it (up to four places, without grouping).</summary>
    public static string Number(decimal? number, string? language) =>
        number is { } value ? value.ToString("0." + AllPlaces, Culture(language)) : string.Empty;

    /// <summary>A whole number as the form takes it (days).</summary>
    public static string Whole(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Reads <paramref name="text"/> as a number typed by a person of <paramref name="language"/>: in English <c>1,200.5</c> and <c>12.345</c>
    /// (a comma groups by three, a dot is the decimal sign), in German <c>1.200,5</c> and <c>12,345</c>; spaces, a currency sign and a percent
    /// sign are left out. Text that is no number in that language is read with <c>Amount.TryParse</c> (<c>1234.56</c> in German, <c>1,5</c> in English).
    /// </summary>
    public static bool TryRead(string? text, string? language, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = new string([.. text.Where(c => !char.IsWhiteSpace(c) && c is not ('\u20ac' or '%' or '\''))]);
        var english = IsEnglish(language);
        return Strict(s, english ? ',' : '.', english ? '.' : ',', out value) || MatBill.Domain.Billing.Amount.TryParse(text, out value);
    }

    /// <summary>Whether <paramref name="language"/> writes numbers the English way.</summary>
    public static bool IsEnglish(string? language) => language is not null && language.StartsWith("en", StringComparison.OrdinalIgnoreCase);

    /// <summary>A number with at most one decimal sign and, before it, digits grouped by three with <paramref name="group"/> (or no grouping).</summary>
    private static bool Strict(string s, char group, char point, out decimal value)
    {
        value = 0m;
        var negative = s.StartsWith('-');
        var body = negative ? s[1..] : s;
        var parts = body.Split(point);
        if (body.Length == 0 || parts.Length > 2 || parts[0].Length == 0 || (parts.Length == 2 && (parts[1].Length == 0 || !parts[1].All(char.IsAsciiDigit))))
        {
            return false;
        }

        var groups = parts[0].Split(group);
        // a group of thousands never starts with 0: "0.125" in German is 0.125 for Amount.TryParse, not 125
        if (groups.Any(g => g.Length == 0 || !g.All(char.IsAsciiDigit))
            || (groups.Length > 1 && (groups[0][0] == '0' || groups[0].Length > 3 || groups.Skip(1).Any(g => g.Length != 3))))
        {
            return false;
        }

        var invariant = string.Concat(groups) + (parts.Length == 2 ? "." + parts[1] : string.Empty);
        if (!decimal.TryParse(invariant, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        value = negative ? -value : value;
        return true;
    }

    /// <summary>A percent without needless places (<c>19</c>, <c>2,5</c>); empty for zero when <paramref name="blankZero"/>.</summary>
    public static string Percent(decimal? percent, string? language, bool blankZero = false) =>
        percent is not { } value || (blankZero && value == 0m) ? string.Empty : value.ToString("0." + AllPlaces, Culture(language));

    /// <summary>A percent with its sign that never breaks apart (<c>19 %</c>).</summary>
    public static string PercentSign(decimal percent, string? language) => Percent(percent, language) + Nbsp + "%";

    /// <summary>A quantity with its unit that never breaks apart (<c>12 Stück</c>).</summary>
    public static string QuantityUnit(decimal quantity, string? unit, string? language) =>
        string.IsNullOrWhiteSpace(unit) ? QuantityText(quantity, language) : QuantityText(quantity, language) + Nbsp + Glue(unit.Trim());

    /// <summary>The non-breaking space.</summary>
    public const string Nbsp = "\u00a0";

    /// <summary>The narrow non-breaking space (some cultures put it between an amount and its currency).</summary>
    public const string NarrowNbsp = "\u202f";

    /// <summary><paramref name="text"/> with non-breaking spaces: an amount and its currency stay on one line.</summary>
    public static string Glue(string text) => text.Replace(" ", Nbsp, StringComparison.Ordinal).Replace(NarrowNbsp, Nbsp, StringComparison.Ordinal);

    /// <summary>A date as the pickers post it (<c>2026-12-11</c>).</summary>
    public static string Iso(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>A date to read (<c>11.12.2026</c>, <c>11/12/2026</c>); a dash for none.</summary>
    public static string Date(DateOnly? date, string? language) => date?.ToString("d", Culture(language)) ?? "\u2013";
}
