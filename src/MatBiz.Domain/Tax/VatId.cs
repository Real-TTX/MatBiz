namespace MatBiz.Domain.Tax;

/// <summary>
/// The form of a VAT identification number. Only the form: whether the number exists is a question for VIES, which no package of the plan
/// asks yet.
/// </summary>
public static class VatId
{
    /// <summary>
    /// The number in upper case without spaces and dots ("de 123.456.789" → "DE123456789"); a Swiss UID loses its dash too
    /// ("CHE-123.456.789 MWST" → "CHE123456789MWST"); empty for null.
    /// </summary>
    public static string Normalize(string? vatId)
    {
        if (string.IsNullOrEmpty(vatId))
        {
            return string.Empty;
        }

        var chars = vatId.Where(c => !char.IsWhiteSpace(c) && c != '.').Select(char.ToUpperInvariant).ToArray();
        var normalized = new string(chars);
        return normalized.StartsWith(SwissPrefix, StringComparison.Ordinal) ? normalized.Replace("-", string.Empty, StringComparison.Ordinal) : normalized;
    }

    /// <summary>The prefix of a Swiss enterprise identification number (UID), which is the Swiss VAT number with the suffix MWST, TVA or IVA.</summary>
    private const string SwissPrefix = "CHE";

    /// <summary>The suffixes of a Swiss UID registered for VAT (German, French, Italian).</summary>
    private static readonly string[] SwissSuffixes = ["MWST", "TVA", "IVA"];

    /// <summary>
    /// The forms MatBiz checks beyond <see cref="IsPlausible"/> (X-04), by the start of the number: the letters after the country and the
    /// number of digits. DE: nine digits; AT: "U" and eight digits (UID-Nummer); CH: "E" and nine digits (UID, suffix MWST/TVA/IVA optional).
    /// </summary>
    private static readonly (string Country, string Letters, int Digits)[] Forms = [("DE", "", 9), ("AT", "U", 8), ("CH", "E", 9)];

    /// <summary>
    /// Whether both are the same number: a Swiss UID with and without its suffix, a Greek one with <c>EL</c> and <c>GR</c> (W-04). Two empty ones are not.
    /// </summary>
    public static bool Same(string? a, string? b) => Spellings(a) is { Count: > 0 } spellings && spellings.Contains(Normalize(b));

    /// <summary>Every normalized spelling of the number (<see cref="Same"/>), its own first; empty for none. To search among stored numbers.</summary>
    public static IReadOnlyList<string> Spellings(string? vatId)
    {
        var normalized = Normalize(vatId);
        var bare = WithoutSwissSuffix(normalized);
        IEnumerable<string> others = normalized.Length < 3 ? []
            : normalized.StartsWith(SwissPrefix, StringComparison.Ordinal) ? [bare, .. SwissSuffixes.Select(s => bare + s)]
            : normalized.StartsWith("EL", StringComparison.Ordinal) ? ["GR" + normalized[2..]]
            : normalized.StartsWith("GR", StringComparison.Ordinal) ? ["EL" + normalized[2..]]
            : [];
        return normalized.Length == 0 ? [] : [.. others.Prepend(normalized).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The number as a statement to the tax office writes it: normalized, and a Greek one always with <c>EL</c>, also when it is stored with <c>GR</c>.</summary>
    public static string Reported(string? vatId)
    {
        var normalized = Normalize(vatId);
        return normalized.StartsWith("GR", StringComparison.Ordinal) ? "EL" + normalized[2..] : normalized;
    }

    /// <summary>The ISO code of the country of the number (its first two characters; <c>EL</c> is Greece, <c>GR</c>); null when it is too short.</summary>
    public static string? Country(string? vatId)
    {
        var normalized = Normalize(vatId);
        return normalized.Length < 2 ? null : EuCountries.Normalize(normalized[..2]);
    }

    /// <summary>Whether the number has a plausible form: two letters, then 2 to 12 letters or digits.</summary>
    public static bool IsPlausible(string? vatId)
    {
        var normalized = WithoutSwissSuffix(Normalize(vatId));
        return normalized.Length is >= 4 and <= 14
            && IsLetter(normalized[0]) && IsLetter(normalized[1])
            && normalized.Skip(2).All(c => IsLetter(c) || c is >= '0' and <= '9');
    }

    /// <summary>
    /// Whether the number looks valid enough to be stored as a company's own (K-02): a plausible form (<see cref="IsPlausible"/>) and, for
    /// <c>DE</c>, exactly nine digits after the country, for <c>AT</c> "U" and eight digits, for <c>CH</c> "CHE" and nine digits (X-04). Whether it exists is not asked (that is S-01, at the Federal Central Tax Office).
    /// </summary>
    public static bool LooksValid(string? vatId)
    {
        if (!IsPlausible(vatId))
        {
            return false;
        }

        var normalized = WithoutSwissSuffix(Normalize(vatId));
        foreach (var (country, letters, digits) in Forms)
        {
            if (normalized.StartsWith(country, StringComparison.Ordinal))
            {
                var prefix = country + letters;
                return normalized.Length == prefix.Length + digits && normalized.StartsWith(prefix, StringComparison.Ordinal)
                    && normalized.Skip(prefix.Length).All(c => c is >= '0' and <= '9');
            }
        }

        return true;
    }

    /// <summary>
    /// The number as it is printed: a Swiss UID in its official form (<c>CHE123456789MWST</c> becomes <c>CHE-123.456.789 MWST</c>), every other
    /// number exactly as it is stored. With <paramref name="registered"/> (a company that charges MWST) a Swiss number stored without its suffix
    /// gets <c>MWST</c>: on an invoice the number in the register is the UID with the suffix. The stored and the e-invoice form stay normalized.
    /// </summary>
    public static string Format(string? vatId, bool registered = false)
    {
        var normalized = Normalize(vatId);
        var bare = WithoutSwissSuffix(normalized);
        if (!normalized.StartsWith(SwissPrefix, StringComparison.Ordinal) || bare.Length != SwissPrefix.Length + 9
            || !bare.Skip(SwissPrefix.Length).All(c => c is >= '0' and <= '9'))
        {
            return vatId?.Trim() ?? string.Empty;
        }

        var suffix = normalized[bare.Length..];
        if (suffix.Length == 0 && registered)
        {
            suffix = "MWST";
        }

        return $"{SwissPrefix}-{bare[3..6]}.{bare[6..9]}.{bare[9..12]}" + (suffix.Length > 0 ? " " + suffix : string.Empty);
    }

    private static string WithoutSwissSuffix(string normalized)
    {
        if (!normalized.StartsWith(SwissPrefix, StringComparison.Ordinal))
        {
            return normalized;
        }

        var suffix = SwissSuffixes.FirstOrDefault(s => normalized.EndsWith(s, StringComparison.Ordinal));
        return suffix is null ? normalized : normalized[..^suffix.Length];
    }

    private static bool IsLetter(char c) => c is >= 'A' and <= 'Z';
}
