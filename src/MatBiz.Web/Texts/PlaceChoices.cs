using System.Globalization;
using MatBiz.Kernel.Texts;
using MatUi.Razor;

namespace MatBiz.Web.Texts;

/// <summary>
/// The lists of countries, currencies and time zones for a form (<c>places.de.json</c>, <c>places.en.json</c>): a person picks a name and never
/// types a code. The usual ones stand first, the rest by name in the language of the page; a stored value that no list knows is offered too, so
/// saving a form never changes it.
/// </summary>
public static class PlaceChoices
{
    private const string Country = "places.Country.";
    private const string Currency = "places.Currency.";
    private const string Zone = "places.Zone.";

    /// <summary>The countries (ISO 3166); <paramref name="value"/> is the stored code.</summary>
    public static IReadOnlyList<Choice> Countries(string? value) => List(Country, ["DE", "AT", "CH"], value);

    /// <summary>The currencies (ISO 4217); <paramref name="value"/> is the stored code.</summary>
    public static IReadOnlyList<Choice> Currencies(string? value) => List(Currency, ["EUR", "CHF"], value);

    /// <summary>The time zones by their city; <paramref name="value"/> is the stored IANA name.</summary>
    public static IReadOnlyList<Choice> TimeZones(string? value) => List(Zone, ["Europe/Berlin", "Europe/Vienna", "Europe/Zurich"], value);

    /// <summary>The name of a country in the language of the page; a code without a name as it is, null for none.</summary>
    public static string? CountryName(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : TextCatalog.Find(Country + code, BizLanguages.Current) ?? code;

    /// <summary>The city of a time zone: its text, else the last part of the IANA name (<c>Indian/Reunion</c> is "Reunion").</summary>
    public static string TimeZoneName(string timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        return TextCatalog.Find(Zone + timeZone, BizLanguages.Current) ?? timeZone[(timeZone.LastIndexOf('/') + 1)..].Replace('_', ' ');
    }

    private static List<Choice> List(string prefix, string[] first, string? value)
    {
        var language = BizLanguages.Current;
        var rest = TextCatalog.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.Ordinal))
            .Select(k => k[prefix.Length..])
            .Except(first, StringComparer.Ordinal)
            .Select(Named)
            .OrderBy(c => c.Label, StringComparer.Create(CultureInfo.GetCultureInfo(language), ignoreCase: true));
        List<Choice> choices = [.. first.Select(Named), .. rest];
        if (!string.IsNullOrWhiteSpace(value) && choices.TrueForAll(c => c.Value != value))
        {
            choices.Add(new Choice(value, prefix == Zone ? TimeZoneName(value) : value));
        }

        return choices;

        Choice Named(string code) => new(code, TextCatalog.Find(prefix + code, language) ?? code);
    }
}
