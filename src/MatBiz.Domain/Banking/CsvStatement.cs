using System.Globalization;
using System.Text;
using MatBill.Domain.Billing;

namespace MatBiz.Domain.Banking;

/// <summary>A CSV file as rows of fields: the header row (found below any lines a bank writes before it) and the data rows.</summary>
/// <param name="Headers">The headers.</param>
/// <param name="Rows">The rows below them, each with as many fields as the file gives it.</param>
/// <param name="Delimiter">The separator that was found.</param>
public sealed record CsvTable(IReadOnlyList<string> Headers, IReadOnlyList<string[]> Rows, char Delimiter);

/// <summary>Which column holds what. Columns are indexes into <see cref="CsvTable.Headers"/>; null means the file has no such column.</summary>
public sealed class CsvMapping
{
    /// <summary>The day of the booking.</summary>
    public int? BookingDate { get; set; }

    /// <summary>The value date.</summary>
    public int? ValueDate { get; set; }

    /// <summary>One column with a signed amount ...</summary>
    public int? Amount { get; set; }

    /// <summary>... or two columns, money out and money in (both written without sign or with).</summary>
    public int? Debit { get; set; }

    /// <summary>Money in.</summary>
    public int? Credit { get; set; }

    /// <summary>A column that says "S"/"H" or "Soll"/"Haben" or "D"/"C" for the amount (some banks write the sign there).</summary>
    public int? DebitCreditMark { get; set; }

    /// <summary>The counterparty.</summary>
    public int? Name { get; set; }

    /// <summary>The account of the counterparty.</summary>
    public int? Iban { get; set; }

    /// <summary>The purpose; several columns are joined (some banks split it over many).</summary>
    public List<int> Purpose { get; set; } = [];

    /// <summary>The currency.</summary>
    public int? Currency { get; set; }

    /// <summary>The id the bank gives a booking.</summary>
    public int? Reference { get; set; }

    /// <summary>Turn every amount around (a credit card statement that writes charges as positive numbers).</summary>
    public bool InvertSign { get; set; }

    /// <summary>Skip a row when this column says the booking is not final ("vorgemerkt", "pending").</summary>
    public int? Status { get; set; }

    /// <summary>Whether it names what every booking needs: a day and an amount.</summary>
    public bool IsUsable => BookingDate is not null && (Amount is not null || Debit is not null || Credit is not null);
}

/// <summary>
/// A problem of a statement file as a text key and its arguments in one string (the domain has no localizer, and the list of problems stays a list of strings):
/// the key, then each argument after a unit separator. <see cref="Split"/> takes it apart again; a text without the separator is a key or a finished text.
/// </summary>
public static class StatementProblem
{
    /// <summary>Stands between the key and its arguments.</summary>
    public const char Separator = '\u001F';

    /// <summary>What a problem shows at most of a text of the file.</summary>
    private const int LongestArgument = 60;

    /// <summary>No column for the day or none for the amount.</summary>
    public const string MissingColumns = "bank.problem.MissingColumns";

    /// <summary>{0} the row, {1} the text that is not a date.</summary>
    public const string BadDate = "bank.problem.BadDate";

    /// <summary>{0} the row, {1} the text that is not a number.</summary>
    public const string BadAmount = "bank.problem.BadAmount";

    /// <summary>The file is no statement: no text, no valid XML, or built to do harm.</summary>
    public const string Unreadable = "bank.problem.Unreadable";

    /// <summary>{0} the most megabytes a file may have.</summary>
    public const string TooLarge = "bank.problem.TooLarge";

    /// <summary>{0} the most bookings a file may have.</summary>
    public const string TooManyLines = "bank.problem.TooManyLines";

    /// <summary>The file has no booking.</summary>
    public const string NoLines = "bank.problem.NoLines";

    /// <summary>The problem <paramref name="key"/> with its arguments.</summary>
    public static string Of(string key, params object?[] arguments)
        => arguments.Length == 0
            ? key
            : key + Separator + string.Join(Separator, arguments.Select(a => StatementFile.Clean(Convert.ToString(a, CultureInfo.InvariantCulture), LongestArgument)));

    /// <summary>The key of a problem and its arguments.</summary>
    public static (string Key, string[] Arguments) Split(string problem)
    {
        var parts = problem.Split(Separator);
        return (parts[0], parts[1..]);
    }
}

/// <summary>Reads the CSV exports of any bank: the delimiter, the encoding, the header row, the columns, German or English numbers and dates.</summary>
public static class CsvStatement
{
    private static readonly char[] Delimiters = [';', ',', '\t', '|'];

    /// <summary>
    /// The text of a file: UTF-16 with its byte order mark (or as XML without one), UTF-8 when it is valid UTF-8 (with or without BOM), else the ISO 8859-15 an XML
    /// file declares, else Windows-1252, which most German banks still write. It takes any bytes.
    /// </summary>
    public static string Decode(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes is [0xFF, 0xFE, ..] or [(byte)'<', 0, ..])
        {
            return Encoding.Unicode.GetString(bytes).TrimStart('\ufeff');
        }

        if (bytes is [0xFE, 0xFF, ..] or [0, (byte)'<', ..])
        {
            return Encoding.BigEndianUnicode.GetString(bytes).TrimStart('\ufeff');
        }

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('\ufeff');
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var head = Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, 200));
            var latin9 = head.Contains("<?xml", StringComparison.Ordinal) && head.Contains("ISO-8859-15", StringComparison.OrdinalIgnoreCase);
            return Encoding.GetEncoding(latin9 ? 28605 : 1252).GetString(bytes);
        }
    }

    /// <summary>
    /// The table of <paramref name="text"/>: the delimiter that fits, the header row below what a bank writes above it, the rows. Throws
    /// <see cref="StatementException"/> for more columns or rows than <see cref="StatementLimits"/> allows.
    /// </summary>
    public static CsvTable Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var delimiter = DetectDelimiter(lines);
        var records = Parse(lines, delimiter);
        if (records.Count == 0)
        {
            return new CsvTable([], [], delimiter);
        }

        // The header is the first row (of the first 40) that has the most fields and is followed by a row with a date in it: banks put account details above it.
        var width = records.Take(40).Max(r => r.Length);
        var header = 0;
        for (var i = 0; i < Math.Min(records.Count - 1, 40); i++)
        {
            if (records[i].Length >= Math.Max(3, width - 1) && !records[i].Any(f => TryDate(f, out _)) && records[i + 1].Any(f => TryDate(f, out _)))
            {
                header = i;
                break;
            }
        }

        var headers = records[header].Select(h => h.Trim()).ToArray();
        var rows = records.Skip(header + 1).Where(r => r.Length >= Math.Min(headers.Length, 3)).ToList();
        return new CsvTable(headers, rows, delimiter);
    }

    private static char DetectDelimiter(string text)
    {
        var sample = Beginning(text);
        return Delimiters.OrderByDescending(d => sample.Select(l => CountOutsideQuotes(l, d)).Where(c => c > 0).GroupBy(c => c).Select(g => g.Count() * g.Key).DefaultIfEmpty(0).Max()).First();
    }

    /// <summary>The first thirty lines that say something, without cutting the whole file into lines.</summary>
    private static List<string> Beginning(string text)
    {
        var result = new List<string>();
        for (var at = 0; at < text.Length && result.Count < 30;)
        {
            var end = text.IndexOf('\n', at);
            end = end < 0 ? text.Length : end;
            if (end > at)
            {
                result.Add(text[at..end]);
            }

            at = end + 1;
        }

        return result;
    }

    private static int CountOutsideQuotes(string line, char d)
    {
        var count = 0;
        var quoted = false;
        foreach (var c in line)
        {
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (c == d && !quoted)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>RFC 4180 with the liberties of bank exports: quoted fields with "" for a quote and line breaks inside quotes.</summary>
    public static List<string[]> Parse(string text, char delimiter)
    {
        ArgumentNullException.ThrowIfNull(text);
        var result = new List<string[]>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"')
                {
                    field.Append(c);
                }
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                {
                    quoted = false;
                }
            }
            else if (c == '"' && field.Length == 0)
            {
                quoted = true;
            }
            else if (c == delimiter)
            {
                EndField();
            }
            else if (c == '\n')
            {
                EndRow();
            }
            else
            {
                field.Append(c);
            }
        }

        if (field.Length > 0 || fields.Count > 0)
        {
            EndRow();
        }

        return result;

        void EndField()
        {
            fields.Add(field.ToString().Trim());
            field.Clear();
            if (fields.Count > StatementLimits.Columns)
            {
                throw new StatementException(StatementProblem.Unreadable);
            }
        }

        void EndRow()
        {
            EndField();
            if (fields.Exists(f => f.Length > 0))
            {
                // the lines above the header do not count
                result.Add([.. fields]);
                StatementLimits.CheckLines(result.Count - 50);
            }

            fields.Clear();
        }
    }

    // ------------------------------------------------------------------------------------------------ the columns

    private static readonly (string Field, string[] Names)[] Synonyms =
    [
        ("BookingDate", ["buchungstag", "buchungsdatum", "buchung", "datum", "date", "booking date", "transaction date", "belegdatum", "umsatzdatum", "started date", "completed date"]),
        ("ValueDate", ["valuta", "valutadatum", "wertstellung", "wert", "value date"]),
        ("Amount", ["betrag", "betrag (eur)", "betrag in eur", "umsatz", "umsatz in eur", "amount", "amount (eur)", "betrag eur", "summe"]),
        ("Debit", ["soll", "ausgang", "lastschrift", "belastung", "debit", "abgang", "auszahlung"]),
        ("Credit", ["haben", "eingang", "gutschrift", "credit", "zugang", "einzahlung"]),
        ("DebitCreditMark", ["soll/haben", "s/h", "soll / haben", "credit/debit", "debit/credit"]),
        ("Name", ["beguenstigter/zahlungspflichtiger", "beg\u00fcnstigter/zahlungspflichtiger", "auftraggeber/empf\u00e4nger", "auftraggeber / beg\u00fcnstigter", "zahlungsempf\u00e4nger*in", "zahlungspflichtige*r", "name zahlungsbeteiligter", "empf\u00e4nger", "auftraggeber", "zahlungsempf\u00e4nger", "name", "counterparty", "payee", "beschreibung", "description", "gegenkonto name"]),
        ("Iban", ["kontonummer/iban", "iban zahlungsbeteiligter", "iban", "konto-nr.", "kontonummer", "iban/kontonummer", "gegenkonto iban", "account"]),
        ("Purpose", ["verwendungszweck", "buchungstext", "zahlungsreferenz", "purpose", "reference", "referenz", "text", "vorgang/verwendungszweck", "buchungsdetails", "verwendungszweck 1", "verwendungszweck 2"]),
        ("Currency", ["w\u00e4hrung", "waehrung", "currency", "whrg"]),
        ("Reference", ["kundenreferenz", "end-to-end-referenz", "transaktions-id", "transaction id", "id", "buchungsreferenz", "primanota"]),
        ("Status", ["status", "buchungsstatus", "state", "info"]),
    ];

    /// <summary>A first guess of the columns from the headers (German and English names of the common banks) and from what the rows hold.</summary>
    public static CsvMapping Guess(CsvTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var mapping = new CsvMapping();
        var names = table.Headers.Select(h => h.Trim().Trim('"').ToLowerInvariant()).ToArray();
        var used = new HashSet<int>();

        int? Find(string field, bool exactFirst = true)
        {
            var list = Synonyms.First(s => s.Field == field).Names;
            foreach (var n in list)
            {
                for (var i = 0; i < names.Length; i++)
                {
                    if (names[i] == n && used.Add(i))
                    {
                        return i;
                    }
                }
            }

            if (!exactFirst)
            {
                return null;
            }

            foreach (var n in list.Where(n => n.Length >= 4))
            {
                for (var i = 0; i < names.Length; i++)
                {
                    if (names[i].Contains(n, StringComparison.Ordinal) && used.Add(i))
                    {
                        return i;
                    }
                }
            }

            return null;
        }

        mapping.BookingDate = Find("BookingDate");
        mapping.ValueDate = Find("ValueDate");
        mapping.DebitCreditMark = Find("DebitCreditMark", exactFirst: false);
        mapping.Amount = Find("Amount");
        if (mapping.Amount is null)
        {
            mapping.Debit = Find("Debit");
            mapping.Credit = Find("Credit");
        }

        mapping.Iban = Find("Iban");
        mapping.Name = Find("Name");
        mapping.Currency = Find("Currency");
        mapping.Reference = Find("Reference", exactFirst: false);
        mapping.Status = Find("Status", exactFirst: false);
        while (Find("Purpose") is { } purpose)
        {
            mapping.Purpose.Add(purpose);
        }

        // Without a known name: the first column that holds dates and the first one that holds amounts.
        mapping.BookingDate ??= FirstColumn(table, used, f => TryDate(f, out _));
        if (mapping.Amount is null && mapping.Debit is null && mapping.Credit is null)
        {
            mapping.Amount = FirstColumn(table, used, f => f.Any(char.IsDigit) && TryAmount(f, out _) && (f.Contains(',') || f.Contains('.')));
        }

        return mapping;
    }

    private static int? FirstColumn(CsvTable table, HashSet<int> used, Func<string, bool> test)
    {
        for (var i = 0; i < table.Headers.Count; i++)
        {
            if (!used.Contains(i) && table.Rows.Take(10).Where(r => i < r.Length && r[i].Length > 0).DefaultIfEmpty().All(r => r is not null && test(r[i])) && table.Rows.Any(r => i < r.Length && r[i].Length > 0))
            {
                used.Add(i);
                return i;
            }
        }

        return null;
    }

    // ------------------------------------------------------------------------------------------------ the bookings

    /// <summary>The bookings of the table with <paramref name="mapping"/>. A row that cannot be read is skipped and named in <paramref name="problems"/> (as <see cref="StatementProblem"/>).</summary>
    public static List<StatementLine> Lines(CsvTable table, CsvMapping mapping, List<string> problems, string defaultCurrency = "EUR")
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(problems);
        var result = new List<StatementLine>();
        if (table.Headers.Count == 0 && table.Rows.Count == 0)
        {
            problems.Add(StatementProblem.NoLines);
            return result;
        }

        if (!mapping.IsUsable)
        {
            problems.Add(StatementProblem.Of(StatementProblem.MissingColumns));
            return result;
        }

        for (var r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            string? Get(int? i) => i is >= 0 and var x && x < row.Length && row[x].Length > 0 ? row[x] : null;

            if (Get(mapping.Status) is { } status && IsPending(status))
            {
                continue;
            }

            if (!TryDate(Get(mapping.BookingDate), out var date))
            {
                // the sum lines at the end of many exports have no date: no problem worth naming
                if (row.Count(f => f.Length > 0) > 2 && Get(mapping.BookingDate) is not null)
                {
                    problems.Add(StatementProblem.Of(StatementProblem.BadDate, r + 1, Get(mapping.BookingDate)));
                }

                continue;
            }

            decimal amount;
            if (mapping.Amount is not null)
            {
                if (!TryAmount(Get(mapping.Amount), out amount))
                {
                    problems.Add(StatementProblem.Of(StatementProblem.BadAmount, r + 1, Get(mapping.Amount)));
                    continue;
                }
            }
            else
            {
                // one of the two is empty; a text that is no number must not become a booking over nothing
                decimal debit = 0m, credit = 0m;
                var bad = Get(mapping.Debit) is { } d && !TryAmount(d, out debit) ? d : Get(mapping.Credit) is { } c && !TryAmount(c, out credit) ? c : null;
                if (bad is not null)
                {
                    problems.Add(StatementProblem.Of(StatementProblem.BadAmount, r + 1, bad));
                    continue;
                }

                amount = Math.Abs(credit) - Math.Abs(debit);
            }

            if (Get(mapping.DebitCreditMark) is { } mark)
            {
                var m = mark.Trim().ToUpperInvariant();
                if (m is "S" or "SOLL" or "D" or "DEBIT" or "DBIT" or "-")
                {
                    amount = -Math.Abs(amount);
                }
                else if (m is "H" or "HABEN" or "C" or "CREDIT" or "CRDT" or "+")
                {
                    amount = Math.Abs(amount);
                }
            }

            if (mapping.InvertSign)
            {
                amount = -amount;
            }

            TryDate(Get(mapping.ValueDate), out var valueDate);
            var purpose = string.Join(" ", mapping.Purpose.Distinct().Take(StatementLimits.Columns).Select(i => Get(i)).Where(p => p is not null));
            result.Add(new StatementLine(
                date,
                Get(mapping.ValueDate) is null ? null : valueDate,
                amount,
                Get(mapping.Currency)?.ToUpperInvariant() is { Length: 3 } currency && currency.All(char.IsAsciiLetterUpper) ? currency : defaultCurrency,
                Get(mapping.Name),
                Get(mapping.Iban)?.Replace(" ", "", StringComparison.Ordinal),
                purpose.Length == 0 ? null : SepaPurpose.Squeeze(purpose),
                Get(mapping.Reference),
                SepaPurpose.EndToEnd(purpose)));
        }

        return result;
    }

    /// <summary>An amount as banks write it, also with the sign behind it ("59,95-") or a currency next to it.</summary>
    private static bool TryAmount(string? text, out decimal amount)
    {
        amount = 0m;
        if (text is null || text.Length > 40)
        {
            return false;
        }

        var t = text.Trim();
        if (t.Length > 3 && t[..3].All(char.IsAsciiLetterUpper))
        {
            t = t[3..].Trim();
        }
        else if (t.Length > 3 && t[^3..].All(char.IsAsciiLetterUpper))
        {
            t = t[..^3].Trim();
        }

        return Amount.TryParse(t.Length > 1 && t[^1] is '-' or '+' ? (t[^1] == '-' ? "-" : string.Empty) + t[..^1] : t, out amount);
    }

    private static bool IsPending(string status)
    {
        var s = status.ToLowerInvariant();
        return s.Contains("vorgemerkt", StringComparison.Ordinal) || s.Contains("pending", StringComparison.Ordinal) || s.Contains("nicht gebucht", StringComparison.Ordinal);
    }

    private static readonly string[] DateFormats = ["dd.MM.yyyy", "d.M.yyyy", "dd.MM.yy", "d.M.yy", "yyyy-MM-dd", "dd/MM/yyyy", "yyyy/MM/dd", "dd-MM-yyyy", "yyyyMMdd", "yyyy-MM-dd HH:mm:ss", "dd.MM.yyyy HH:mm", "yyyy-MM-ddTHH:mm:ss"];

    /// <summary>A day in one of the forms banks write.</summary>
    public static bool TryDate(string? text, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 40)
        {
            return false;
        }

        var t = text.Trim().Trim('"');
        if (DateTime.TryParseExact(t, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dt) && dt.Year is > 1990 and < 2100)
        {
            date = DateOnly.FromDateTime(dt);
            return true;
        }

        return false;
    }
}
