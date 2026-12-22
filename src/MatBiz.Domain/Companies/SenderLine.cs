namespace MatBiz.Domain.Companies;

/// <summary>The small line of the sender above the address in the window of an envelope (DIN 5008): <c>Klangwerk HiFi GmbH · Speicherstraße 12 · 20457 Hamburg</c>.</summary>
public static class SenderLine
{
    /// <summary>The separator between the parts.</summary>
    public const string Separator = " \u00b7 ";

    /// <summary>Name · street · postal code and city; empty parts drop out, and so does the separator before them.</summary>
    public static string Build(string? name, string? street, string? postalCode, string? city)
    {
        var place = string.Join(' ', new[] { postalCode, city }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));
        return string.Join(Separator, new[] { name, street, place }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));
    }
}
