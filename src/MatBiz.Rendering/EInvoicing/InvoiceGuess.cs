using System.Globalization;
using System.Text.RegularExpressions;

namespace MatBiz.Rendering.EInvoicing;

/// <summary>
/// What the text of a PDF without data looks like (W-04, from MatBill's <c>EInvoice.Guess</c>): number, dates, total, tax and who wrote it, after the patterns
/// of German invoices and the rates 19 and 7 %. A person looks at every value; what is not clear stays empty. No expression here can run longer than the text
/// is long (no backtracking).
/// </summary>
internal static partial class InvoiceGuess
{
    private const int MaxLines = 1500;

    private const int MaxLineLength = 400;

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    private static readonly decimal[] Rates = [19m, 7m];

    /// <summary>What <paramref name="lines"/> look like; null when there is no text (a scan).</summary>
    public static ReadInvoice? Of(IEnumerable<string> lines, EInvoiceReadOptions options)
    {
        var text = lines.Select(l => l.Trim()).Where(l => l.Length > 0).Take(MaxLines).Select(l => l.Length > MaxLineLength ? l[..MaxLineLength] : l).ToList();
        if (text.Count == 0)
        {
            return null;
        }

        var own = options.Own.Where(o => !string.IsNullOrWhiteSpace(o)).Select(Key).ToHashSet(StringComparer.Ordinal);
        var credit = text.Take(40).Any(l => CreditTitle().IsMatch(l));
        var sign = credit ? -1m : 1m;
        var gross = Gross(text);
        var taxes = Taxes(text, gross);
        var dates = text.SelectMany(l => Dates().Matches(l).Select(Day)).OfType<DateOnly>().ToList();
        var date = Labelled(text, InvoiceDate()) ?? (dates.Count > 0 ? dates[0] : null);
        var net = taxes.Count > 0 ? taxes.Sum(t => t.Net) : (decimal?)null;
        var tax = taxes.Count > 0 ? taxes.Sum(t => t.Tax) : (decimal?)null;
        var skonto = text.SelectMany(l => Skonto().Matches(l).Where(m => !AreNet(l[(m.Index + m.Length)..]))).FirstOrDefault();
        return new ReadInvoice
        {
            Origin = ReadInvoiceOrigin.PdfText,
            IsCreditNote = credit,
            Seller = new ReadInvoiceParty
            {
                Name = text.FirstOrDefault(l => l.Length is >= 3 and < 60 && LegalForm().IsMatch(l) && !own.Contains(Key(l))),
                VatId = text.SelectMany(l => VatIds().Matches(l).Select(m => Compact(m.Value))).FirstOrDefault(v => !own.Contains(Key(v))),
                Iban = text.SelectMany(l => Ibans().Matches(l).Select(m => Compact(m.Value))).FirstOrDefault(i => !own.Contains(Key(i)) && IsIban(i)),
            },
            Number = text.Select(l => Number().Match(l)).Where(m => m.Success).Select(m => m.Groups[1].Value.TrimEnd('.', '-', '/')).FirstOrDefault(n => n.Any(char.IsAsciiDigit)),
            InvoiceDate = date,
            SupplyDate = Labelled(text, SupplyDate()),
            DueDate = Labelled(text, DueDate()) is { } due && (date is null || due >= date) ? due : null,
            OrderReference = text.Select(l => Order().Match(l)).Where(m => m.Success).Select(m => m.Groups[1].Value.TrimEnd('.', '-', '/')).FirstOrDefault(n => n.Any(char.IsAsciiDigit)),
            Currency = text.Any(l => l.Contains("CHF", StringComparison.Ordinal)) && !text.Any(l => l.Contains("EUR", StringComparison.Ordinal) || l.Contains('\u20ac', StringComparison.Ordinal)) ? "CHF" : null,
            LinesOmitted = true,
            Taxes = [.. taxes.Select(t => t with { Net = sign * t.Net, Tax = sign * t.Tax })],
            Totals = gross is null ? null : new ReadInvoiceTotals(null, sign * net, sign * tax, sign * gross, Payable: sign * gross),
            CashDiscountPercent = skonto is not null && Amount(skonto.Groups[1].Value) is { } percent and > 0m and < 20m ? percent : 0m,
            CashDiscountDays = skonto is not null && int.TryParse(skonto.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days <= 365 ? days : 0,
        };
    }

    /// <summary>Whether <paramref name="after"/> says of the days before it that they are those without a discount; with days of its own it speaks of these.</summary>
    private static bool AreNet(string after) => NetDays().Match(after) is { Success: true } net && !net.Groups[1].Success;

    /// <summary>The largest amount in a line that speaks of the total; without one the largest amount after such a word at the end of a line before it.</summary>
    private static decimal? Gross(List<string> text)
    {
        var strong = Largest(text.Where((l, i) => TotalWord().IsMatch(l) && !NetWord().IsMatch(l)));
        return strong ?? Largest(text.Where((_, i) => i > 0 && TotalWord().IsMatch(text[i - 1]) && !NetWord().IsMatch(text[i - 1]) && !Amounts().IsMatch(text[i - 1])));

        static decimal? Largest(IEnumerable<string> lines)
        {
            var amounts = lines.SelectMany(l => Amounts().Matches(l).Select(m => Amount(m.Value))).OfType<decimal>().ToList();
            return amounts.Count == 0 ? null : amounts.Max();
        }
    }

    /// <summary>
    /// Net and tax per rate, only when they give the total: a line with the rate that names both, else the tax alone; with one rate on the whole paper they
    /// are worked out from the total.
    /// </summary>
    private static List<ReadInvoiceTax> Taxes(List<string> text, decimal? gross)
    {
        if (gross is not { } total || total <= 0m)
        {
            return [];
        }

        var named = Rates.Where(r => text.Any(l => RateIn(l, r))).ToList();
        var found = new List<ReadInvoiceTax>();
        foreach (var rate in named)
        {
            foreach (var line in text.Where(l => RateIn(l, rate)))
            {
                var amounts = Amounts().Matches(line).Select(m => Amount(m.Value)).OfType<decimal>().Where(a => a != rate && a > 0m).ToList();
                var pair = amounts.SelectMany(_ => amounts, (net, tax) => (Net: net, Tax: tax)).FirstOrDefault(p => p.Tax < p.Net && Math.Abs((p.Net * rate / 100m) - p.Tax) <= 0.02m);
                if (pair.Net > 0m)
                {
                    found.Add(new ReadInvoiceTax("S", rate, pair.Net, pair.Tax));
                    break;
                }
            }
        }

        if (found.Count > 0 && Math.Abs(found.Sum(t => t.Net + t.Tax) - total) <= 0.02m)
        {
            return found;
        }

        if (named is not [var only])
        {
            return [];
        }

        var netOfOne = Math.Round(total * 100m / (100m + only), 2, MidpointRounding.AwayFromZero);
        return [new ReadInvoiceTax("S", only, netOfOne, total - netOfOne)];
    }

    private static bool RateIn(string line, decimal rate) =>
        Percents().Matches(line).Any(m => Amount(m.Groups[1].Value) == rate) && TaxWord().IsMatch(line);

    private static DateOnly? Labelled(List<string> text, Regex label) =>
        text.Select(l => label.Match(l)).Where(m => m.Success).Select(m => Dates().Match(m.Value)).Where(m => m.Success).Select(Day).FirstOrDefault(d => d is not null);

    private static DateOnly? Day(Match match) =>
        DateOnly.TryParseExact(match.Value, ["d.M.yyyy", "dd.MM.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>An amount as Germans write it (<c>1.234,56</c>, <c>19</c>).</summary>
    private static decimal? Amount(string text) =>
        decimal.TryParse(text.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) && amount < 1_000_000_000_000m
            ? amount
            : null;

    /// <summary>What two spellings of one name or number have in common: a Swiss UID stands with hyphen and dots on the paper and without them in the company.</summary>
    private static string Key(string text) => new([.. text.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);

    private static string Compact(string text) => new([.. text.Where(c => !char.IsWhiteSpace(c)).Select(char.ToUpperInvariant)]);

    /// <summary>The check digits of an account (ISO 13616): letters count from 10, the number modulo 97 is 1.</summary>
    private static bool IsIban(string iban)
    {
        if (iban.Length is < 15 or > 34 || !iban.All(char.IsAsciiLetterOrDigit))
        {
            return false;
        }

        var rest = 0;
        foreach (var c in iban[4..] + iban[..4])
        {
            rest = char.IsAsciiDigit(c) ? ((rest * 10) + (c - '0')) % 97 : ((rest * 100) + (char.ToUpperInvariant(c) - 'A' + 10)) % 97;
        }

        return rest == 1;
    }

    [GeneratedRegex(@"\b\d{1,2}\.\d{1,2}\.20\d{2}\b", Options)]
    private static partial Regex Dates();

    [GeneratedRegex(@"(?:\b\d{1,3}(?:\.\d{3}){1,4}|\b\d{1,10}),\d{2}\b", Options)]
    private static partial Regex Amounts();

    [GeneratedRegex(@"\b(\d{1,2}(?:,\d{1,2})?) ?%", Options)]
    private static partial Regex Percents();

    [GeneratedRegex(@"(?:Rechnungs?[- ]{0,2}(?:nummer|nr\.?|no\.?)|Gutschrifts?[- ]{0,2}(?:nummer|nr\.?)|Beleg[- ]{0,2}(?:nummer|nr\.?)|Invoice ?(?:No\.?|Number))[ :#]{0,6}([A-Z0-9][A-Z0-9\-/_.]{2,30})", Options)]
    private static partial Regex Number();

    [GeneratedRegex(@"(?:Ihre? Bestellung|Bestell[- ]{0,2}(?:nummer|nr\.?)|Ihre? Bestell[- ]{0,2}(?:nummer|nr\.?)|Ihr Auftrag|Purchase Order|PO[- ]?(?:No\.?|Number))[ :#]{0,6}([A-Z0-9][A-Z0-9\-/_.]{2,30})", Options)]
    private static partial Regex Order();

    [GeneratedRegex(@"(?:Rechnungsdatum|Belegdatum|Rechnung vom|Datum)[^0-9]{0,20}\d{1,2}\.\d{1,2}\.20\d{2}", Options)]
    private static partial Regex InvoiceDate();

    [GeneratedRegex(@"(?:Lieferdatum|Leistungsdatum|Liefertag|Geliefert am|Leistung vom)[^0-9]{0,20}\d{1,2}\.\d{1,2}\.20\d{2}", Options)]
    private static partial Regex SupplyDate();

    [GeneratedRegex(@"(?:F\u00e4llig|Zahlbar bis|F\u00e4lligkeit|Zahlungsziel|Zahlen Sie bis)[^0-9]{0,30}\d{1,2}\.\d{1,2}\.20\d{2}", Options)]
    private static partial Regex DueDate();

    [GeneratedRegex(@"(?:Gesamt(?:betrag|summe)?|Rechnungsbetrag|Rechnungssumme|Endbetrag|Endsumme|Zahlbetrag|zu zahlen|Summe|Total|Brutto|Gutschriftsbetrag)", Options)]
    private static partial Regex TotalWord();

    [GeneratedRegex(@"\b(?:Netto|Zwischensumme|Net)", Options)]
    private static partial Regex NetWord();

    [GeneratedRegex(@"(?:MwSt|USt|Umsatzsteuer|Mehrwertsteuer|VAT|Steuer)", Options)]
    private static partial Regex TaxWord();

    [GeneratedRegex(@"^(?:Rechnungskorrektur|Gutschrift|Stornorechnung|Credit Note)\b", Options)]
    private static partial Regex CreditTitle();

    [GeneratedRegex(@"\b(?:GmbH|AG|UG|KG|OHG|e\. ?K\.|GbR|Ltd|Inc|SE)(?:\W|$)", Options)]
    private static partial Regex LegalForm();

    [GeneratedRegex(@"\b(?:DE ?[0-9]{3} ?[0-9]{3} ?[0-9]{3}|ATU ?[0-9]{8}|CHE-?[0-9]{3}\.?[0-9]{3}\.?[0-9]{3}|NL ?[0-9]{9}B[0-9]{2}|FR ?[0-9A-Z]{2} ?[0-9]{9}|IT ?[0-9]{11}|PL ?[0-9]{10}|BE ?0[0-9]{9}|DK ?[0-9]{8}|CZ ?[0-9]{8,10}|LU ?[0-9]{8})\b", Options)]
    private static partial Regex VatIds();

    [GeneratedRegex(@"\b[A-Z]{2}[0-9]{2}(?: ?[0-9A-Z]{4}){2,7}(?: ?[0-9A-Z]{1,3})?\b", Options)]
    private static partial Regex Ibans();

    [GeneratedRegex(@"(\d{1,2}(?:,\d{1,2})?) ?% ?Skonto[^0-9]{0,40}(\d{1,3}) ?Tage", Options)]
    private static partial Regex Skonto();

    [GeneratedRegex(@"^n?[ ,]{0,3}(?:rein )?(?:netto|ohne Abzug)(?:[ ,:]{1,3}(?:innerhalb |binnen |von |in ){0,3}(\d{1,3}) ?Tag)?", Options)]
    private static partial Regex NetDays();
}
