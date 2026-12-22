using System.Text;
using s2industries.ZUGFeRD;

namespace MatBiz.Rendering.EInvoicing;

/// <summary>
/// The countries an e-invoice can name (ISO 3166-1 alpha-2 as EN 16931 lists them). A few codes people type are the ones of another list:
/// <c>EL</c> (Greece in VAT ids) is <c>GR</c>, <c>UK</c> is <c>GB</c>, and <c>XK</c> (Kosovo, user-assigned) is <c>1A</c>, the code EN 16931 has for it.
/// Every other code the writer cannot express is no country: <see cref="EInvoiceRules"/> names it, and the writer refuses it.
/// </summary>
public static class EInvoiceCountries
{
    /// <summary>
    /// The countries with postal codes, which a ZUGFeRD buyer there must have: the EU, the EEA, Switzerland and the United Kingdom, but Ireland,
    /// where an address is complete without its Eircode.
    /// </summary>
    private static readonly HashSet<string> WithPostalCodes = new(StringComparer.Ordinal)
    {
        "AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "ES", "FI", "FR", "GR", "HR", "HU", "IT", "LT", "LU", "LV", "MT", "NL", "PL", "PT", "RO",
        "SE", "SI", "SK", "GB", "CH", "NO", "IS", "LI",
    };

    /// <summary>The code as the e-invoice writes it: upper case, <c>EL</c> → <c>GR</c>, <c>UK</c> → <c>GB</c>, <c>XK</c> → <c>1A</c>; null for nothing.</summary>
    public static string? Normalize(string? code)
    {
        var c = EInvoiceText.Clean(code)?.ToUpperInvariant();
        return c switch
        {
            null => null,
            "EL" => "GR",
            "UK" => "GB",
            "XK" => "1A",
            _ => c,
        };
    }

    /// <summary>Whether <paramref name="code"/> (after <see cref="Normalize"/>) is a country the writer can express.</summary>
    public static bool IsKnown(string? code) => Of(code) is not null;

    /// <summary>Whether addresses in the country of <paramref name="code"/> have a postal code.</summary>
    public static bool HasPostalCodes(string? code) => Normalize(code) is { } c && WithPostalCodes.Contains(c);

    /// <summary>The code of the library; null when it is no country.</summary>
    internal static CountryCodes? Of(string? code)
    {
        if (Normalize(code) is not { Length: 2 } c || !c.All(char.IsAsciiLetterOrDigit))
        {
            return null;
        }

        var name = char.IsAsciiDigit(c[0]) ? "_" + c : c;
        return Enum.GetNames<CountryCodes>().Contains(name, StringComparer.Ordinal) ? Enum.Parse<CountryCodes>(name) : null;
    }
}

/// <summary>The currencies an e-invoice can name (ISO 4217 as the library knows them).</summary>
public static class EInvoiceCurrencies
{
    /// <summary>Whether <paramref name="code"/> is a currency the writer can express.</summary>
    public static bool IsKnown(string? code) => Of(code) is not null;

    /// <summary>The code of the library; null when it is no currency.</summary>
    internal static CurrencyCodes? Of(string? code) =>
        EInvoiceText.Clean(code)?.ToUpperInvariant() is { Length: 3 } c && c.All(char.IsAsciiLetterUpper) && Enum.GetNames<CurrencyCodes>().Contains(c, StringComparer.Ordinal)
            ? Enum.Parse<CurrencyCodes>(c)
            : null;
}

/// <summary>
/// The texts of an e-invoice, cleaned in one place: XML 1.0 forbids most control characters, and the library would refuse the whole invoice for
/// one of them (a soft line break pasted from a word processor). A vertical tab and a form feed become a line break, every other forbidden
/// character is removed, surrogate pairs (emoji) stay; the ends are trimmed, and what is left empty is nothing.
/// </summary>
public static class EInvoiceText
{
    /// <summary>The text without the characters XML forbids, trimmed; null when nothing is left.</summary>
    public static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                result.Append(c).Append(text[++i]);
            }
            else if (c is '\v' or '\f')
            {
                result.Append('\n');
            }
            else if (System.Xml.XmlConvert.IsXmlChar(c))
            {
                result.Append(c);
            }
        }

        var cleaned = result.ToString().Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }

    /// <summary><paramref name="data"/> with every text cleaned (<see cref="Clean"/>); the rules and the writer see only this.</summary>
    public static EInvoiceData Cleaned(EInvoiceData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data with
        {
            Number = Clean(data.Number) ?? string.Empty,
            Currency = Clean(data.Currency) ?? string.Empty,
            Language = Clean(data.Language) ?? "de",
            BuyerReference = Clean(data.BuyerReference),
            OrderReference = Clean(data.OrderReference),
            SalesOrderReference = Clean(data.SalesOrderReference),
            CorrectedInvoiceNumber = Clean(data.CorrectedInvoiceNumber),
            Notes = [.. data.Notes.Select(Clean).OfType<string>()],
            Seller = Party(data.Seller),
            Buyer = Party(data.Buyer),
            DeliverTo = data.DeliverTo is { } place ? Address(place) : null,
            Lines =
            [
                .. data.Lines.Select(l => l with
                {
                    Id = Clean(l.Id) ?? string.Empty,
                    ItemNumber = Clean(l.ItemNumber),
                    Name = Clean(l.Name) ?? string.Empty,
                    Description = Clean(l.Description),
                    Unit = Clean(l.Unit),
                }),
            ],
            Allowances = [.. data.Allowances.Select(a => a with { Reason = Clean(a.Reason) })],
            Taxes = [.. data.Taxes.Select(t => t with { ExemptionReason = Clean(t.ExemptionReason), ExemptionCode = Clean(t.ExemptionCode) })],
            PaymentTerms = data.PaymentTerms is { } terms ? terms with { Text = Clean(terms.Text) } : null,
            BankAccounts =
            [
                .. data.BankAccounts.Select(b => new EInvoiceBankAccount(Clean(b.Iban) ?? string.Empty, Clean(b.Bic), Clean(b.BankName), Clean(b.AccountHolder))),
            ],
        };
    }

    private static EInvoiceParty Party(EInvoiceParty party) => party with
    {
        Name = Clean(party.Name) ?? string.Empty,
        Id = Clean(party.Id),
        Address = Address(party.Address),
        VatId = Clean(party.VatId),
        TaxNumber = Clean(party.TaxNumber),
        ContactName = Clean(party.ContactName),
        Phone = Clean(party.Phone),
        Email = Clean(party.Email),
        ElectronicAddress = Clean(party.ElectronicAddress),
    };

    private static EInvoiceAddress Address(EInvoiceAddress address) => new(
        Clean(address.Street), Clean(address.Street2), Clean(address.PostalCode), Clean(address.City), Clean(address.Country), Clean(address.Name));
}
