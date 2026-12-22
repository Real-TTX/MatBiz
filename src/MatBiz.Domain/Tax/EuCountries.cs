namespace MatBiz.Domain.Tax;

/// <summary>The 27 member states of the European Union as ISO 3166-1 codes (Greece is <c>GR</c>; the VAT prefix <c>EL</c> is accepted too).</summary>
public static class EuCountries
{
    /// <summary>The ISO codes of the member states.</summary>
    public static readonly IReadOnlyList<string> All =
    [
        "AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "ES", "FI", "FR", "GR", "HR", "HU",
        "IE", "IT", "LT", "LU", "LV", "MT", "NL", "PL", "PT", "RO", "SE", "SI", "SK",
    ];

    /// <summary>The ISO code of <paramref name="country"/>: upper case, trimmed, <c>EL</c> becomes <c>GR</c>; empty for null.</summary>
    public static string Normalize(string? country)
    {
        var code = (country ?? string.Empty).Trim().ToUpperInvariant();
        return code == "EL" ? "GR" : code;
    }

    /// <summary>Whether <paramref name="country"/> is a member state of the EU.</summary>
    public static bool Contains(string? country) => All.Contains(Normalize(country), StringComparer.Ordinal);
}
