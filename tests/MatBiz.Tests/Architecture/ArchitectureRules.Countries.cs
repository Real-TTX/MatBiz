using System.Text.RegularExpressions;

namespace MatBiz.Tests.Architecture;

/// <summary>The rule of the countries (X-04): what differs between Germany, Austria and Switzerland is data of the tax profile, never a branch.</summary>
public static partial class ArchitectureRules
{
    /// <summary>
    /// No line of <paramref name="files"/> branches on a country code: a comparison of something named <c>country</c> with a literal of two
    /// capital letters (<c>country == "AT"</c>, <c>"CH" != company.Country</c>, <c>Equals(country, "DE")</c>, <c>country is "CH"</c>) or a
    /// <c>case "DE"</c>/<c>"AT"</c>/<c>"CH"</c>/<c>"LI"</c>. Comment lines do not count. Whatever is special in a country belongs into
    /// <c>TaxProfiles</c> (MatBiz.Domain): rates, cases, notes, the word for the tax, currency, rounding, the payment part.
    /// </summary>
    public static IReadOnlyList<string> CountryBranches(IEnumerable<string> files) =>
        [.. files
            .SelectMany(Lines)
            .Where(l => BranchesOnCountry(l.Text))
            .Select(l => $"{l.Where}: {l.Text.Trim()}")];

    /// <summary>Whether <paramref name="line"/> (not a comment) branches on a country code (<see cref="CountryBranches"/>).</summary>
    public static bool BranchesOnCountry(string line) => !IsCommentLine(line) && CountryBranchRegex().IsMatch(line);

    [GeneratedRegex("""
        [Cc]ountry[\w.?()]*\s*(==|!=)\s*"[A-Z]{2}"
        |"[A-Z]{2}"\s*(==|!=)\s*[\w.?]*[Cc]ountry
        |Equals\(.*[Cc]ountry.*"[A-Z]{2}"
        |Equals\(.*"[A-Z]{2}".*[Cc]ountry
        |[Cc]ountry[\w.?()]*\s+is\s+(not\s+)?"[A-Z]{2}"
        |\bcase\s+"(DE|AT|CH|LI)"
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant)]
    private static partial Regex CountryBranchRegex();
}
