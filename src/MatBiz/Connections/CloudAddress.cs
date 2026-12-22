using System.Text.RegularExpressions;

namespace MatBiz.Host.Connections;

/// <summary>
/// What MatBiz accepts as an address of a MatCloud, typed by an administrator or sent by the other side, before it asks there or draws a link
/// (C-04): the server itself makes the request, so nothing but a plain address on the web.
/// </summary>
internal static partial class CloudAddress
{
    /// <summary>The longest address.</summary>
    public const int MaxLength = 200;

    /// <summary>The longest name (account, device) a page shows.</summary>
    public const int MaxNameLength = 100;

    [GeneratedRegex("^[A-Za-z0-9-]{4,20}$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    /// <summary>
    /// The address of a MatCloud as MatBiz keeps it, without a slash at the end: absolute with <c>http://</c> or <c>https://</c>, no user or password in
    /// it, no query, no fragment. Null for anything else.
    /// </summary>
    public static string? Server(string? typed) =>
        Web(typed) is { Query: "", Fragment: "" } uri ? $"{uri.Scheme}://{uri.Authority}{uri.AbsolutePath.TrimEnd('/')}" : null;

    /// <summary>The page of MatCloud that confirms a code, as it goes into a link: absolute with http or https, no user or password. Null for anything else.</summary>
    public static string? Page(string? sent) => Web(sent)?.AbsoluteUri;

    /// <summary>The code of a sign-in: letters, digits and dashes. Null for anything else.</summary>
    public static string? Code(string? sent) => sent is not null && CodePattern().IsMatch(sent) ? sent : null;

    /// <summary>A name of the other side for a page: without control characters, cut to <see cref="MaxNameLength"/>; null for none.</summary>
    public static string? Name(string? sent)
    {
        var clean = new string([.. (sent ?? string.Empty).Where(c => !char.IsControl(c)).Take(MaxNameLength)]).Trim();
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>The host and port of an address, for a sentence.</summary>
    public static string Host(string server) => new Uri(server).Authority;

    private static Uri? Web(string? text)
    {
        var address = text?.Trim();
        return !string.IsNullOrEmpty(address)
            && address.Length <= MaxLength
            && (address.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || address.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            && !address.Contains('@', StringComparison.Ordinal)
            && !address.Contains('\\', StringComparison.Ordinal)
            && Uri.TryCreate(address, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https"
            && uri.UserInfo.Length == 0
            && uri.Host.Length > 0
            ? uri
            : null;
    }
}
