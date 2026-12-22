using System.Text.RegularExpressions;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Settings;

namespace MatBiz.Contacts.Business;

/// <summary>
/// The checks of the fields of contacts, addresses and links (port of generation 2's <c>CustomerService.Validate</c>, with text keys and codes
/// instead of German sentences): each failure is a <see cref="BizException"/> that names its field and its code.
/// </summary>
internal static partial class ContactRules
{
    /// <summary>The code of a value that has the wrong form (e-mail, web address, country, VAT id, IBAN …).</summary>
    public const string Invalid = "invalid";

    /// <summary>The code of a missing value.</summary>
    public const string Required = "required";

    /// <summary>The code of a value that is too long.</summary>
    public const string TooLong = "too_long";

    /// <summary>The code of a key that is not in its value list.</summary>
    public const string NotInList = "not_in_list";

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailPattern();

    [GeneratedRegex("^[A-Z]{2}$")]
    private static partial Regex CountryPattern();

    [GeneratedRegex("^[a-z]{2}$")]
    private static partial Regex LanguagePattern();

    /// <summary>Trimmed; empty becomes null.</summary>
    public static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>A text of at most <paramref name="max"/> characters (trimmed, empty is null).</summary>
    /// <exception cref="BizException"><c>too_long</c>.</exception>
    public static string? Text(string? value, int max, string field)
    {
        var text = Text(value);
        return text is not null && text.Length > max
            ? throw new BizException(TooLong, "contacts.Error.TooLong", max) { Field = field }
            : text;
    }

    /// <summary>An e-mail address in lower case; null for none.</summary>
    /// <exception cref="BizException"><c>invalid</c>, <c>too_long</c>.</exception>
    public static string? Email(string? value, string field)
    {
        var email = Text(value, 200, field);
        return email is null ? null
            : EmailPattern().IsMatch(email) ? email.ToLowerInvariant()
            : throw new BizException(Invalid, "contacts.Error.Email") { Field = field };
    }

    /// <summary>A web address with <c>https://</c> in front when it has no scheme; null for none.</summary>
    /// <exception cref="BizException"><c>invalid</c>.</exception>
    public static string? Website(string? value, string field)
    {
        var text = Text(value, 300, field);
        if (text is null)
        {
            return null;
        }

        var address = text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? text
            : "https://" + text;
        return Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Contains('.', StringComparison.Ordinal)
            ? address
            : throw new BizException(Invalid, "contacts.Error.Website") { Field = field };
    }

    /// <summary>
    /// The country of a new contact and of an address without one: the value the company stored itself (<see cref="ContactsModule.DefaultCountry"/>),
    /// else the country of the company. A value of the whole installation does not count (X-04): until then the setting had "DE" as its default,
    /// which the page of the installation saved with any other setting, and it must not make the customers of a company in Zurich German.
    /// </summary>
    public static async Task<string> DefaultCountryAsync(IModuleSettings<ContactsModule> settings, ICompanyReader companies, CancellationToken ct) =>
        settings.GetOwn(ContactsModule.DefaultCountry) is { Length: 2 } own ? own : (await companies.CurrentAsync(ct)).Country;

    /// <summary>The ISO code of a country, two letters in upper case; <paramref name="fallback"/> for none.</summary>
    /// <exception cref="BizException"><c>invalid</c>.</exception>
    public static string? Country(string? value, string? fallback, string field)
    {
        var text = Text(value)?.ToUpperInvariant();
        return text is null ? fallback
            : CountryPattern().IsMatch(text) ? text
            : throw new BizException(Invalid, "contacts.Error.Country") { Field = field };
    }

    /// <summary>A language of documents (<c>de</c>, <c>en</c>), two small letters; null for none.</summary>
    /// <exception cref="BizException"><c>invalid</c>.</exception>
    public static string? Language(string? value, string field)
    {
        var text = Text(value)?.ToLowerInvariant();
        return text is null || LanguagePattern().IsMatch(text) ? text : throw new BizException(Invalid, "contacts.Error.Language") { Field = field };
    }
}
