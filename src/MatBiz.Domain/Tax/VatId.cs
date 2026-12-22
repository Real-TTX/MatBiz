namespace MatBiz.Domain.Tax;

/// <summary>
/// The form of a VAT identification number. Only the form: whether the number exists is a question for VIES, which no package of the plan
/// asks yet.
/// </summary>
public static class VatId
{
    /// <summary>The number in upper case without spaces and dots ("de 123.456.789" → "DE123456789"); empty for null.</summary>
    public static string Normalize(string? vatId)
    {
        if (string.IsNullOrEmpty(vatId))
        {
            return string.Empty;
        }

        var chars = vatId.Where(c => !char.IsWhiteSpace(c) && c != '.').Select(char.ToUpperInvariant).ToArray();
        return new string(chars);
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
        var normalized = Normalize(vatId);
        return normalized.Length is >= 4 and <= 14
            && IsLetter(normalized[0]) && IsLetter(normalized[1])
            && normalized.Skip(2).All(c => IsLetter(c) || c is >= '0' and <= '9');
    }

    /// <summary>
    /// Whether the number looks valid enough to be stored as a company's own (K-02): a plausible form (<see cref="IsPlausible"/>) and, for
    /// <c>DE</c>, exactly nine digits after the country. Whether it exists is not asked (that is S-01, at the Federal Central Tax Office).
    /// </summary>
    public static bool LooksValid(string? vatId)
    {
        if (!IsPlausible(vatId))
        {
            return false;
        }

        var normalized = Normalize(vatId);
        return !normalized.StartsWith("DE", StringComparison.Ordinal)
            || (normalized.Length == 11 && normalized.Skip(2).All(c => c is >= '0' and <= '9'));
    }

    private static bool IsLetter(char c) => c is >= 'A' and <= 'Z';
}
