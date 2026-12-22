using System.Text;

namespace MatBiz.Domain.Companies;

/// <summary>An international bank account number (ISO 13616): its stored form and its check digits (port of <c>IbanCheck</c> of MatBill).</summary>
public static class Iban
{
    /// <summary>The shortest IBAN (Norway).</summary>
    public const int MinLength = 15;

    /// <summary>The longest IBAN.</summary>
    public const int MaxLength = 34;

    /// <summary>The IBAN as it is stored: upper case, without spaces, dashes and dots (<c>de34 2005 0550 …</c> → <c>DE3420050550…</c>); empty for null.</summary>
    public static string Normalize(string? iban)
    {
        if (string.IsNullOrEmpty(iban))
        {
            return string.Empty;
        }

        var result = new StringBuilder(iban.Length);
        foreach (var c in iban)
        {
            if (!char.IsWhiteSpace(c) && c is not ('-' or '.'))
            {
                result.Append(char.ToUpperInvariant(c));
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// Whether <paramref name="iban"/> (in any form <see cref="Normalize"/> takes) is an IBAN: two letters of a country, two check digits,
    /// letters and digits, <see cref="MinLength"/> to <see cref="MaxLength"/> characters, and the remainder modulo 97 is 1.
    /// </summary>
    public static bool IsValid(string? iban)
    {
        var value = Normalize(iban);
        if (value.Length is < MinLength or > MaxLength
            || !IsLetter(value[0]) || !IsLetter(value[1]) || !IsDigit(value[2]) || !IsDigit(value[3])
            || !value.All(c => IsLetter(c) || IsDigit(c)))
        {
            return false;
        }

        // the first four characters go to the end; a letter counts as two digits (A = 10 … Z = 35)
        var remainder = 0;
        foreach (var c in value[4..] + value[..4])
        {
            var digit = IsDigit(c) ? c - '0' : c - 'A' + 10;
            remainder = digit > 9 ? ((remainder * 100) + digit) % 97 : ((remainder * 10) + digit) % 97;
        }

        return remainder == 1;
    }

    /// <summary>The IBAN in groups of four as it is printed (<c>DE34 2005 0550 1234 5678 90</c>).</summary>
    public static string Format(string? iban)
    {
        var value = Normalize(iban);
        var result = new StringBuilder(value.Length + (value.Length / 4));
        for (var i = 0; i < value.Length; i++)
        {
            if (i > 0 && i % 4 == 0)
            {
                result.Append(' ');
            }

            result.Append(value[i]);
        }

        return result.ToString();
    }

    private static bool IsLetter(char c) => c is >= 'A' and <= 'Z';

    private static bool IsDigit(char c) => c is >= '0' and <= '9';
}
