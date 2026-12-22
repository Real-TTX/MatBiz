using System.Globalization;

namespace MatBiz.Rendering;

/// <summary>
/// How the paper writes dates, money, quantities and rates: in the language of the document (<see cref="PrintDocument.Language"/>), never in
/// the language of the person who prints it. German writes 18.10.2026 and 1.234,50 €, English (en-GB) 18/10/2026 and 1,234.50 €.
/// </summary>
public sealed class DocFmt
{
    private DocFmt(CultureInfo culture) => Culture = culture;

    /// <summary>The culture of the document.</summary>
    public CultureInfo Culture { get; }

    /// <summary>
    /// The format of <paramref name="language"/>: a culture name (<c>de-DE</c>, <c>en-GB</c>, <c>de-AT</c>), or <c>de</c>/<c>en</c> for
    /// <c>de-DE</c>/<c>en-GB</c>; anything unknown is <c>de-DE</c>.
    /// </summary>
    public static DocFmt For(string? language) => new(CultureOf(language));

    /// <summary>The culture of <paramref name="language"/> as <see cref="For"/> takes it.</summary>
    public static CultureInfo CultureOf(string? language)
    {
        var name = language?.Trim() ?? string.Empty;
        if (name.Length == 0 || name.Equals("de", StringComparison.OrdinalIgnoreCase))
        {
            return CultureInfo.GetCultureInfo("de-DE");
        }

        if (name.Equals("en", StringComparison.OrdinalIgnoreCase))
        {
            return CultureInfo.GetCultureInfo("en-GB");
        }

        try
        {
            var culture = CultureInfo.GetCultureInfo(name);
            return culture.IsNeutralCulture || culture.Equals(CultureInfo.InvariantCulture) ? CultureInfo.GetCultureInfo("de-DE") : culture;
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.GetCultureInfo("de-DE");
        }
    }

    /// <summary>A date; empty for none. German and British write the day first (18.10.2026, 18/10/2026).</summary>
    public string Date(DateOnly? date) => date is null
        ? string.Empty
        : date.Value.ToString(
            Culture.Name switch
            {
                "de-DE" => "dd.MM.yyyy",
                "en-GB" => "dd/MM/yyyy",
                _ => Culture.DateTimeFormat.ShortDatePattern,
            },
            Culture);

    /// <summary>Money with two places and its currency (<c>1.234,50 €</c>; other currencies by their code).</summary>
    public string Money(decimal amount, string? currency = "EUR") => WithCurrency(amount.ToString("N2", Culture), currency);

    /// <summary>The price of one unit: two places, up to four when it has them (<c>1.200,00 €</c>, <c>0,0045 €</c>).</summary>
    public string Price(decimal amount, string? currency = "EUR") => WithCurrency(amount.ToString("#,##0.00##", Culture), currency);

    private static string WithCurrency(string amount, string? currency) =>
        amount + " " + (string.IsNullOrEmpty(currency) || currency == "EUR" ? "\u20ac" : currency);

    /// <summary>A quantity without trailing zeros (<c>2</c>, <c>1,5</c>, <c>1.000</c>).</summary>
    public string Quantity(decimal value) => value.ToString("#,0.###", Culture);

    /// <summary>A rate without trailing zeros (<c>19</c>, <c>7</c>, <c>2,5</c>).</summary>
    public string Percent(decimal value) => value.ToString("0.##", Culture);

    /// <summary>A whole number.</summary>
    public string Integer(long value) => value.ToString(Culture);
}
