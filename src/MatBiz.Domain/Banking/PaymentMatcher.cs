using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MatBiz.Domain.Banking;

/// <summary>
/// Something a payment can settle: an open invoice (money comes in) or an open expense (money goes out). <see cref="Amount"/> is positive, <see cref="Paid"/> is
/// what earlier bookings paid of it.
/// </summary>
/// <param name="Id">The id of the item.</param>
/// <param name="Kind">What it is, as the caller names it (an invoice, a supplier invoice).</param>
/// <param name="Number">The number of the document.</param>
/// <param name="Amount">What the document asks for.</param>
/// <param name="PartyName">The customer or the supplier.</param>
/// <param name="Date">The date of the document.</param>
/// <param name="PartyIban">The account of the other side.</param>
/// <param name="Paid">What is settled of it.</param>
public sealed record OpenItem(Guid Id, string Kind, string? Number, decimal Amount, string? PartyName, DateOnly Date, string? PartyIban = null, decimal Paid = 0)
{
    /// <summary>What is still to pay.</summary>
    public decimal Rest => Amount - Paid;

    /// <summary>More accounts of the other side: a partner may pay from several.</summary>
    public IReadOnlyCollection<string> PartyIbans { get; init; } = [];
}

/// <summary>A booking as the matcher sees it.</summary>
/// <param name="Amount">The amount, signed or not.</param>
/// <param name="Date">The day of the booking.</param>
/// <param name="Name">The counterparty.</param>
/// <param name="Iban">Its account.</param>
/// <param name="Purpose">The purpose.</param>
public sealed record PaymentInfo(decimal Amount, DateOnly Date, string? Name, string? Iban, string? Purpose);

/// <summary>
/// An item the booking could pay, its points and why. <see cref="Reasons"/> are text keys of the interface (<see cref="MatchReason"/>), translated by the page;
/// <see cref="MatchReason.Number"/> takes the number of the item as its argument. <see cref="AmountFits"/>: the booking settles the item, with nothing left over.
/// </summary>
/// <param name="Item">The item.</param>
/// <param name="Score">Its points.</param>
/// <param name="Reasons">Why, as text keys.</param>
/// <param name="AmountFits">Whether the booking settles it with nothing left over.</param>
public sealed record MatchCandidate(OpenItem Item, int Score, IReadOnlyList<string> Reasons, bool AmountFits);

/// <summary>The reasons of a match as text keys (the pages of the bank module translate them).</summary>
public static class MatchReason
{
    /// <summary>The number of the item is in the purpose; the text takes the number as {0}.</summary>
    public const string Number = "bank.reason.Number";

    /// <summary>The amount is what is still to pay.</summary>
    public const string ExactAmount = "bank.reason.ExactAmount";

    /// <summary>No other open item has this amount.</summary>
    public const string OnlyItemWithAmount = "bank.reason.OnlyItemWithAmount";

    /// <summary>The amount is what is still to pay less a cash discount.</summary>
    public const string CashDiscount = "bank.reason.CashDiscount";

    /// <summary>It is the account of the partner.</summary>
    public const string PartnerIban = "bank.reason.PartnerIban";

    /// <summary>It is the name of the partner.</summary>
    public const string PartnerName = "bank.reason.PartnerName";

    /// <summary>It was paid before the document was written.</summary>
    public const string PaidBeforeDocument = "bank.reason.PaidBeforeDocument";

    /// <summary>The purpose seems to name another document: a person has to decide.</summary>
    public const string OtherNumber = "bank.reason.OtherNumber";
}

/// <summary>
/// Finds what a booking pays. Each open item gets points: its number in the purpose (60), the exact amount still to pay (40), that amount after a discount of
/// up to 3 % (15), the name or the IBAN of the counterparty (25), the only open item with this amount (20); a payment long before the item was written loses 30.
/// A booking is assigned by itself when the best item has 80 points or more and 20 more than the second, and only when its amount settles that item: with any
/// other amount the item is a suggestion, however clear the number and the name are. In doubt it stays a suggestion too: when the purpose seems to name another
/// document (<see cref="DocumentNumbers"/>), and when the money came before the document was written and does not name it.
/// </summary>
public static partial class PaymentMatcher
{
    /// <summary>The points an item needs to be assigned without asking.</summary>
    public const int AutoThreshold = 80;

    /// <summary>How many points it needs more than the second.</summary>
    public const int AutoMargin = 20;

    /// <summary>The largest cash discount ("Skonto") a payment may take off and still settle the item.</summary>
    public const decimal MaxCashDiscount = 0.03m;

    /// <summary>For how many of the best items the purpose is searched for other numbers: the rest is far from being assigned.</summary>
    private const int CheckedForOtherNumbers = 5;

    private static readonly HashSet<string> Noise = new(StringComparer.Ordinal)
    {
        "gmbh", "ag", "kg", "ug", "ohg", "gbr", "ek", "e", "k", "co", "und", "the", "ltd", "inc", "mbh", "haftungsbeschrankt", "herr", "frau", "dr", "von", "der", "die", "das", "partner",
    };

    /// <summary>What <paramref name="payment"/> could pay of <paramref name="items"/>, the best first.</summary>
    public static IReadOnlyList<MatchCandidate> Candidates(PaymentInfo payment, IEnumerable<OpenItem> items) => Candidates(payment, new OpenItemSet(items));

    /// <summary>What <paramref name="payment"/> could pay of <paramref name="items"/>, the best first.</summary>
    public static IReadOnlyList<MatchCandidate> Candidates(PaymentInfo payment, OpenItemSet items)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(items);
        var amount = Math.Abs(payment.Amount);
        var said = Fold(payment.Purpose);
        var purpose = NonAlnum().Replace(said, string.Empty);
        var nameTokens = Tokens(payment.Name);
        var purposeTokens = Tokens(payment.Purpose);
        var iban = (payment.Iban ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal);
        var sameAmount = items.Prepared.Count(i => i.Item.Rest == amount);
        var result = new List<(MatchCandidate Match, Lazy<DocumentNumbers> Numbers)>();

        foreach (var (item, itemNumber, itemTokens, numbers) in items.Prepared)
        {
            var score = 0;
            var reasons = new List<string>();
            var fits = Fits(item.Amount, item.Paid, amount);
            if (itemNumber.Length >= 4 && purpose.Contains(itemNumber, StringComparison.Ordinal))
            {
                score += 60;
                reasons.Add(MatchReason.Number);
            }

            if (item.Rest == amount)
            {
                score += 40;
                reasons.Add(MatchReason.ExactAmount);
                if (sameAmount == 1)
                {
                    score += 20;
                    reasons.Add(MatchReason.OnlyItemWithAmount);
                }
            }
            else if (fits)
            {
                score += 15;
                reasons.Add(MatchReason.CashDiscount);
            }

            if (iban.Length > 10 && item.PartyIbans.Append(item.PartyIban).Any(i => string.Equals(iban, i?.Replace(" ", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase)))
            {
                score += 25;
                reasons.Add(MatchReason.PartnerIban);
            }
            else if (NameMatches(nameTokens, itemTokens) || NameMatches(itemTokens, purposeTokens, all: true))
            {
                score += 25;
                reasons.Add(MatchReason.PartnerName);
            }

            if (payment.Date < item.Date.AddDays(-7))
            {
                score -= 30;
                reasons.Add(MatchReason.PaidBeforeDocument);
            }
            else if (payment.Date < item.Date && !reasons.Contains(MatchReason.Number))
            {
                reasons.Add(MatchReason.PaidBeforeDocument);
            }

            if (score >= 25)
            {
                result.Add((new MatchCandidate(item, score, reasons, fits), numbers));
            }
        }

        return
        [
            .. result.OrderByDescending(c => c.Match.Score).ThenBy(c => Math.Abs(c.Match.Item.Date.DayNumber - payment.Date.DayNumber))
                .Select((c, i) => i < CheckedForOtherNumbers && c.Numbers.Value.NamesAnother(said) ? c.Match with { Reasons = [.. c.Match.Reasons, MatchReason.OtherNumber] } : c.Match),
        ];
    }

    /// <summary>
    /// Whether a payment settles an item of which <paramref name="paid"/> was paid before: it pays all that is left, or all but a cash discount (rounded up to
    /// the cent, as payers do). An item that is open although that much was paid before waits for its full rest: somebody did not accept the discount.
    /// </summary>
    public static bool Settles(decimal total, decimal paid, decimal amount)
    {
        var enough = total - Math.Ceiling(total * MaxCashDiscount * 100) / 100;
        return paid + amount >= total || (paid < enough && paid + amount >= enough);
    }

    /// <summary>Whether a payment settles an item and nothing is left over: only then it is assigned without asking.</summary>
    public static bool Fits(decimal total, decimal paid, decimal amount) => paid + amount <= total && Settles(total, paid, amount);

    /// <summary>The item to assign without asking, or null when none is clear enough, the amount does not fit or something speaks against it.</summary>
    public static MatchCandidate? Auto(IReadOnlyList<MatchCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (candidates.Count == 0 || candidates[0].Score < AutoThreshold || !candidates[0].AmountFits)
        {
            return null;
        }

        var reasons = candidates[0].Reasons;
        if (reasons.Contains(MatchReason.OtherNumber) || (reasons.Contains(MatchReason.PaidBeforeDocument) && !reasons.Contains(MatchReason.Number)))
        {
            return null;
        }

        return candidates.Count == 1 || candidates[0].Score - candidates[1].Score >= AutoMargin ? candidates[0] : null;
    }

    /// <summary>Letters and digits only, lower case: "RE-2026 / 0042" and "re20260042" are the same.</summary>
    public static string Compact(string? text) => NonAlnum().Replace(Fold(text), "");

    internal static HashSet<string> Tokens(string? text)
        => [.. Separators().Split(Fold(text)).Where(t => t.Length >= 3 && !Noise.Contains(t))];

    /// <summary>The words of a name are found: at least half of them (or all of the item's in the purpose, with <paramref name="all"/>).</summary>
    private static bool NameMatches(HashSet<string> a, HashSet<string> b, bool all = false)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            return false;
        }

        var common = a.Count(b.Contains);
        return all ? common == a.Count : common * 2 >= Math.Min(a.Count, b.Count) && common > 0;
    }

    /// <summary>Lower case without accents, everything else as it is written.</summary>
    internal static string Fold(string? text)
    {
        // German spelling first: "Müller" and "Mueller" are the same name.
        var s = (text ?? "").ToLowerInvariant().Replace("\u00df", "ss", StringComparison.Ordinal).Replace("\u00e4", "ae", StringComparison.Ordinal)
            .Replace("\u00f6", "oe", StringComparison.Ordinal).Replace("\u00fc", "ue", StringComparison.Ordinal).Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    [GeneratedRegex("[^a-z0-9]")]
    private static partial Regex NonAlnum();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex Separators();
}

/// <summary>The open items, prepared for many bookings: their numbers and names are taken apart once, not once per booking.</summary>
public sealed class OpenItemSet
{
    /// <summary>The items of which something is left to pay.</summary>
    public OpenItemSet(IEnumerable<OpenItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        Prepared = [.. items.Where(i => i.Rest > 0).Select(i => (i, PaymentMatcher.Compact(i.Number), PaymentMatcher.Tokens(i.PartyName), new Lazy<DocumentNumbers>(() => new DocumentNumbers(PaymentMatcher.Fold(i.Number)))))];
    }

    internal List<(OpenItem Item, string Number, HashSet<string> Tokens, Lazy<DocumentNumbers> Numbers)> Prepared { get; }

    /// <summary>Takes an item out: a booking settled it.</summary>
    public void Remove(Guid id) => Prepared.RemoveAll(i => i.Item.Id == id);
}
