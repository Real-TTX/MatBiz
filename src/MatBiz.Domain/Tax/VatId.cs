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

    private static bool IsLetter(char c) => c is >= 'A' and <= 'Z';
}
