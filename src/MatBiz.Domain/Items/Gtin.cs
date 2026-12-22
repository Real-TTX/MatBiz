namespace MatBiz.Domain.Items;

/// <summary>EAN/GTIN: 8, 12, 13 or 14 digits, the last is the check digit (weights 3 and 1 from the right). Port of generation 2's <c>Gtin</c>.</summary>
public static class Gtin
{
    /// <summary>Whether <paramref name="text"/> (spaces allowed) is a GTIN with a valid check digit.</summary>
    public static bool IsValid(string? text)
    {
        var digits = Clean(text);
        if (digits.Length is not (8 or 12 or 13 or 14) || !digits.All(char.IsAsciiDigit))
        {
            return false;
        }

        var sum = 0;
        for (var i = digits.Length - 2; i >= 0; i--)
        {
            var weight = (digits.Length - 2 - i) % 2 == 0 ? 3 : 1;
            sum += (digits[i] - '0') * weight;
        }

        return (10 - sum % 10) % 10 == digits[^1] - '0';
    }

    /// <summary><paramref name="text"/> without spaces (the form that is stored).</summary>
    public static string Clean(string? text) => (text ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal).Trim();
}
