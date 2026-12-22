using System.Globalization;

namespace MatBiz.Domain.Transfer;

/// <summary>
/// Reads the values of an import row the way people write them in a spreadsheet (port of generation 2's <c>ImportValue</c>): numbers in German
/// and international writing, yes and no in several words, enums by their name or their label, lists in one cell. Every <c>Try…</c> takes an
/// empty cell as "no value" (true with null).
/// </summary>
public static class ImportValue
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>The trimmed text of the field <paramref name="name"/> of <paramref name="row"/>; null when it is missing or empty.</summary>
    public static string? Text(IReadOnlyDictionary<string, string?> row, string name)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
    }

    /// <summary>
    /// A number in German (<c>1.234,56</c>) or international (<c>1234.56</c>, <c>1,234.5</c>) writing; a currency sign or <c>EUR</c> and a percent
    /// sign are ignored, so are spaces.
    /// </summary>
    public static bool TryDecimal(string? text, out decimal? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var clean = text.Trim().Replace("EUR", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("\u20AC", string.Empty, StringComparison.Ordinal)
            .Replace("%", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("\u00A0", string.Empty, StringComparison.Ordinal)
            .Trim();
        var german = clean.Contains(',', StringComparison.Ordinal)
                     && (!clean.Contains('.', StringComparison.Ordinal) || clean.LastIndexOf(',') > clean.LastIndexOf('.'));
        if (decimal.TryParse(clean, NumberStyles.Number, german ? German : CultureInfo.InvariantCulture, out var parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    /// <summary>A whole number (<c>42</c>, <c>-3</c>).</summary>
    public static bool TryInt(string? text, out int? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    /// <summary>A member of <typeparamref name="TEnum"/> by its name or by one of its labels (<paramref name="labels"/>, e.g. German and English), ignoring case.</summary>
    public static bool TryEnum<TEnum>(string? text, Func<TEnum, IEnumerable<string>> labels, out TEnum? value)
        where TEnum : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(labels);
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var t = text.Trim();
        foreach (var candidate in Enum.GetValues<TEnum>())
        {
            if (string.Equals(candidate.ToString(), t, StringComparison.OrdinalIgnoreCase)
                || labels(candidate).Any(l => string.Equals(l, t, StringComparison.OrdinalIgnoreCase)))
            {
                value = candidate;
                return true;
            }
        }

        return false;
    }

    /// <summary>Yes or no the way a spreadsheet writes it: ja, j, x, 1, true, wahr, yes, y; nein, n, 0, false, falsch, no, -.</summary>
    public static bool TryBool(string? text, out bool? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        switch (text.Trim().ToLowerInvariant())
        {
            case "ja" or "j" or "x" or "1" or "true" or "wahr" or "yes" or "y":
                value = true;
                return true;
            case "nein" or "n" or "0" or "false" or "falsch" or "no" or "-":
                value = false;
                return true;
            default:
                return false;
        }
    }

    /// <summary>A list in one cell, separated by commas, semicolons or bars, each entry trimmed.</summary>
    public static string[] List(string? text) =>
        (text ?? string.Empty).Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
