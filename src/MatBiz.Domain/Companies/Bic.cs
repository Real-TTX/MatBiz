namespace MatBiz.Domain.Companies;

/// <summary>The business identifier code of a bank (ISO 9362, "BIC", "SWIFT code"): only its form.</summary>
public static class Bic
{
    /// <summary>The BIC as it is stored: upper case, without spaces; empty for null.</summary>
    public static string Normalize(string? bic) =>
        string.IsNullOrEmpty(bic) ? string.Empty : new string([.. bic.Where(c => !char.IsWhiteSpace(c)).Select(char.ToUpperInvariant)]);

    /// <summary>
    /// Whether <paramref name="bic"/> (in any form <see cref="Normalize"/> takes) has the form of a BIC: 8 or 11 characters, four letters of the
    /// bank, two letters of the country, two letters or digits of the place, and three of the branch when there are 11.
    /// </summary>
    public static bool IsValid(string? bic)
    {
        var value = Normalize(bic);
        return value.Length is 8 or 11
            && value[..6].All(c => c is >= 'A' and <= 'Z')
            && value[6..].All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9');
    }
}
