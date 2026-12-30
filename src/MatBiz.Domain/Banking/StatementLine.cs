using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MatBiz.Domain.Banking;

/// <summary>
/// One booking of a bank statement, whatever it came from (CSV, CAMT, MT940; port of MatBill's banking core).
/// </summary>
/// <param name="BookingDate">The day the bank booked it.</param>
/// <param name="ValueDate">The value date; null when the file has none.</param>
/// <param name="Amount">Signed: money that came in is positive.</param>
/// <param name="Currency">The currency of the amount.</param>
/// <param name="CounterpartyName">Who paid or was paid.</param>
/// <param name="CounterpartyIban">The account of the other side.</param>
/// <param name="Purpose">The purpose.</param>
/// <param name="Reference">The id the bank gives the booking.</param>
/// <param name="EndToEndId">The end-to-end reference of the payer.</param>
public sealed record StatementLine(
    DateOnly BookingDate,
    DateOnly? ValueDate,
    decimal Amount,
    string Currency,
    string? CounterpartyName,
    string? CounterpartyIban,
    string? Purpose,
    string? Reference = null,
    string? EndToEndId = null)
{
    /// <summary>The line of the file the booking stands in; 0 when it is not known.</summary>
    public int Line { get; init; }

    /// <summary>The signed total of the entry this is a part of, when a batch was split; null for a booking of its own. Other files may have the total only.</summary>
    public decimal? BatchTotal { get; init; }

    /// <summary>
    /// The account of the file itself, as it stood beside the counterparty and was taken out of <see cref="CounterpartyIban"/>; null when it did not stand there. Bookings read before
    /// the account was known have it in their key.
    /// </summary>
    public string? OwnIban { get; init; }

    /// <summary>
    /// What identifies a booking when the source gives no id of its own: date, amount, counterparty and purpose. Two equal bookings on one day are told apart
    /// by their place among the equal ones (<see cref="StatementDedup"/>).
    /// </summary>
    public string Fingerprint() => StatementDedup.Hash(string.Join('|', StatementDedup.Day(BookingDate), StatementDedup.Money(Amount),
        Normalize(CounterpartyName), Normalize(CounterpartyIban), Normalize(Purpose)));

    private static string Normalize(string? s) => Regex.Replace((s ?? string.Empty).ToLowerInvariant(), @"\s+", string.Empty);
}

/// <summary>The keys that keep a booking from being imported twice, also when the same file (or an overlapping one) comes again.</summary>
public static class StatementDedup
{
    /// <summary>What banks write where they have no reference, in letters and digits only.</summary>
    private static readonly HashSet<string> NoReference = new(StringComparer.Ordinal) { "notprovided", "nonref", "nichtangegeben", "keineangabe", "notavailable", "nichtverfuegbar", "none", "na" };

    /// <summary>The reference in <paramref name="text"/>, or null when the bank says in any of the usual ways that there is none.</summary>
    public static string? Reference(string? text) => PaymentMatcher.Compact(text) is { Length: > 0 } said && !NoReference.Contains(said) ? text!.Trim() : null;

    /// <summary>
    /// One key per line: the fingerprint, with the id of the bank before it when there is one, then its number among lines equal in all of that ("...:1", "...:2"),
    /// so that two equal coffee payments on one day stay two bookings. The fingerprint belongs to the key of a reference, because some banks write the same
    /// "reference" at many bookings: a number that hung on it alone would change with what else the file holds.
    /// </summary>
    public static IReadOnlyList<string> Keys(IReadOnlyList<StatementLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var keys = new List<string>(lines.Count);
        foreach (var line in lines)
        {
            var key = Reference(line.Reference) is { } reference ? $"ref:{Hash(reference)}:{line.Fingerprint()}" : "fp:" + line.Fingerprint();
            var n = seen.TryGetValue(key, out var count) ? count + 1 : 1;
            seen[key] = n;
            keys.Add(key + ":" + n.ToString(CultureInfo.InvariantCulture));
        }

        return keys;
    }

    internal static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    internal static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32].ToLowerInvariant();
}

/// <summary>The purpose of a SEPA transfer as banks write it: tags such as "EREF+", "SVWZ+", "MREF+" are taken apart.</summary>
public static partial class SepaPurpose
{
    private const string Tags = @"(EREF|KREF|MREF|CRED|DEBT|SVWZ|ABWA|ABWE|IBAN|BIC|COAM|OAMT)\+";

    // Not within a word of letters. Upper case only, as banks write the tags.
    [GeneratedRegex("(?<![A-Za-z])" + Tags)]
    private static partial Regex TagRegex();

    [GeneratedRegex("^" + Tags)]
    private static partial Regex FirstTagRegex();

    /// <summary>
    /// The pieces of a purpose (subfields or lines of MT940) as one text. A piece that begins with a tag stands apart from what is before it ("EREF+NOTPROVIDED", "SVWZ+..."); all
    /// others follow without a space, because banks cut words and numbers in two.
    /// </summary>
    public static string Join(IEnumerable<string> pieces)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        return string.Concat(pieces.Select(p => FirstTagRegex().IsMatch(p) ? " " + p : p)).TrimStart();
    }

    /// <summary>The text of the purpose ("SVWZ+") without the other tags; the whole text when it has no tags.</summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var tags = Split(text);
        if (tags.Count == 0)
        {
            return Squeeze(text);
        }

        return tags.TryGetValue("SVWZ", out var svwz) ? svwz : Squeeze(TagRegex().Split(text)[0]);
    }

    /// <summary>The end-to-end reference ("EREF+"), or null when there is none or it says NOTPROVIDED.</summary>
    public static string? EndToEnd(string? text) => text is not null && Split(text).TryGetValue("EREF", out var eref) ? StatementDedup.Reference(eref) : null;

    /// <summary>The tags of the text and what stands behind each.</summary>
    public static Dictionary<string, string> Split(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var matches = TagRegex().Matches(text);
        for (var i = 0; i < matches.Count; i++)
        {
            var start = matches[i].Index + matches[i].Length;
            var end = i + 1 < matches.Count ? matches[i + 1].Index : text.Length;
            result[matches[i].Groups[1].Value.ToUpperInvariant()] = Squeeze(text[start..end]);
        }

        return result;
    }

    /// <summary>Every run of white space as one space, none at the ends.</summary>
    public static string Squeeze(string text) => Regex.Replace(text, @"\s+", " ").Trim();
}
