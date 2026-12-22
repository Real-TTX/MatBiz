using System.Text.RegularExpressions;

namespace MatBiz.Rendering;

/// <summary>
/// The footer of every page: the company with its address, how to reach it, the bank and the tax numbers, each a column of lines (an empty
/// column is left out). This is the one place where the paper shows the full address: the head carries the logo, the window the short sender
/// line (DIN 5008). A column is a text with placeholders (<c>{Name}</c>, <c>{Iban}</c> …); a line whose placeholders are all empty falls away,
/// so one text fits companies with and without every detail.
/// </summary>
public static partial class DocumentFooter
{
    /// <summary>The most columns a footer has.</summary>
    public const int MaxColumns = 4;

    /// <summary>The placeholders a column may use.</summary>
    public static IReadOnlyList<string> Placeholders { get; } =
    [
        "Name", "NameLine2", "Street", "PostalCode", "City", "Country", "Manager", "Phone", "Email", "Website",
        "BankName", "Iban", "Bic", "AccountHolder", "Bank2Name", "Bank2Iban", "Bank2Bic", "TaxNumber", "VatId", "Register",
    ];

    /// <summary>The standard columns in <paramref name="language"/>: address, contact, bank (a second account under the first), tax and register.</summary>
    public static IReadOnlyList<string> Default(string? language = "de") => PrintLabels.For(language).DefaultFooter;

    /// <summary>
    /// The columns of a footer: <paramref name="templates"/> when one of them has text, else the standard of <paramref name="language"/>, with
    /// the placeholders filled from <paramref name="values"/> (by name, case ignored). At most <see cref="MaxColumns"/>.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> Fill(IReadOnlyDictionary<string, string?> values, IEnumerable<string?>? templates = null, string? language = "de")
    {
        ArgumentNullException.ThrowIfNull(values);
        var own = templates?.ToList() ?? [];
        var texts = own.Any(t => !string.IsNullOrWhiteSpace(t)) ? own : [.. Default(language)];
        var lookup = new Dictionary<string, string?>(values, StringComparer.OrdinalIgnoreCase);
        var columns = new List<IReadOnlyList<string>>();
        foreach (var text in texts.Take(MaxColumns))
        {
            var lines = new List<string>();
            foreach (var raw in (text ?? string.Empty).Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                var tokens = PlaceholderRegex().Matches(line).Select(m => m.Groups[1].Value).ToList();
                if (tokens.Count > 0 && tokens.All(t => string.IsNullOrWhiteSpace(lookup.GetValueOrDefault(t))))
                {
                    continue;
                }

                var filled = PlaceholderRegex().Replace(line, m => lookup.TryGetValue(m.Groups[1].Value, out var v) ? v?.Trim() ?? string.Empty : m.Value).Trim();
                if (filled.Length > 0)
                {
                    lines.Add(filled);
                }
            }

            if (lines.Count > 0)
            {
                columns.Add(lines);
            }
        }

        return columns;
    }

    /// <summary>Whether <paramref name="columns"/> are the standard of <paramref name="language"/> (line ends and spaces at the ends aside): such a footer is kept as none.</summary>
    public static bool IsDefault(IReadOnlyList<string?> columns, string? language = "de")
    {
        ArgumentNullException.ThrowIfNull(columns);
        var standard = Default(language);
        return columns.Count == standard.Count && columns.Zip(standard).All(p => (p.First ?? string.Empty).ReplaceLineEndings("\n").Trim() == p.Second);
    }

    /// <summary>How much of the width a column gets: as much as its longest line needs (within bounds), so an IBAN stays on one line.</summary>
    public static int Weight(IReadOnlyList<string> column)
    {
        ArgumentNullException.ThrowIfNull(column);
        return Math.Clamp(column.Count == 0 ? 10 : column.Max(l => l.Length), 10, 48);
    }

    [GeneratedRegex(@"\{([A-Za-z0-9]+)\}")]
    private static partial Regex PlaceholderRegex();
}
