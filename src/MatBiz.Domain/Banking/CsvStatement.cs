using System.Globalization;
using System.Text;
using MatBill.Domain.Billing;
using MatBiz.Domain.Companies;

namespace MatBiz.Domain.Banking;

/// <summary>A CSV file as rows of fields: the header row (found below any lines a bank writes before it) and the data rows.</summary>
/// <param name="Headers">The headers.</param>
/// <param name="Rows">The rows below them, each with as many fields as the file gives it.</param>
/// <param name="Delimiter">The separator that was found.</param>
public sealed record CsvTable(IReadOnlyList<string> Headers, IReadOnlyList<string[]> Rows, char Delimiter)
{
    /// <summary>The line of the file each row begins in.</summary>
    public IReadOnlyList<int> RowLines { get; init; } = [];

    /// <summary>The IBAN the bank writes above the header row (DKB, ING, Postbank before): the account of all rows; null for none or for several.</summary>
    public string? AccountIban { get; init; }

    /// <summary>The line of the file the row begins in; its place among the rows when the lines are not known.</summary>
    public int LineOf(int row) => row < RowLines.Count ? RowLines[row] : row + 1;
}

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

    /// <summary>The counterparty; with <see cref="Payee"/> beside it the payer.</summary>
    public int? Name { get; set; }

    /// <summary>Who was paid, when the file names both sides in two columns: money that goes out has its counterparty here, money that comes in at <see cref="Name"/>.</summary>
    public int? Payee { get; set; }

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

    /// <summary>{0} the line of the file, {1} the text that is not a date.</summary>
    public const string BadDate = "bank.problem.BadDate";

    /// <summary>{0} the line of the file, {1} the text that is not a number.</summary>
    public const string BadAmount = "bank.problem.BadAmount";

    /// <summary>{0} the line of the file: a booking without an account in a file of several.</summary>
    public const string NoAccount = "bank.problem.NoAccount";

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
        var numbers = new List<int>();
        var records = Parse(lines, delimiter, numbers);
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

        // a short row is a remark of the bank, unless it begins with a day: then the file broke off in a booking, which has to be named
        var rows = Enumerable.Range(header + 1, records.Count - header - 1).Where(i => (records[i].Length >= Math.Min(headers.Length, 3) || TryDate(records[i][0], out _)) && !IsBalance(records[i])).ToList();
        return new CsvTable(headers, [.. rows.Select(i => records[i])], delimiter) { RowLines = [.. rows.Select(i => numbers[i])], AccountIban = IbanAbove(records.Take(header)) };
    }

    /// <summary>The one IBAN in the lines above the header: alone in its field, behind "IBAN:" or before "/ Girokonto". With two of them nobody knows which one it is.</summary>
    private static string? IbanAbove(IEnumerable<string[]> records)
    {
        var found = records.SelectMany(r => r).Where(f => f.Length <= 200).SelectMany(f => f.Split('/', ':', '(', ')')).Select(StatementAccounts.Id).OfType<string>()
            .Where(id => StatementAccounts.IsIban(id) && Iban.IsValid(id)).Distinct(StringComparer.Ordinal).Take(2).ToList();
        return found.Count == 1 ? found[0] : null;
    }

    private static readonly string[] Balances = ["kontostand", "saldo", "anfangssaldo", "endsaldo", "schlusssaldo", "abschlusssaldo", "opening balance", "closing balance"];

    private static readonly string[] BeforeBalance = ["alter ", "neuer ", "letzter ", "aktueller "];

    private static readonly string[] AfterBalance = [" vom ", " am ", " zum ", " per "];

    /// <summary>Whether a row is the balance some banks write among the bookings ("Kontostand;17.10.2026;;;1.234,56;EUR"): its first text says so and nothing else.</summary>
    private static bool IsBalance(string[] row)
    {
        var text = (row.FirstOrDefault(f => f.Length > 0) ?? string.Empty).ToLowerInvariant().TrimEnd(':', ' ');
        text = BeforeBalance.FirstOrDefault(b => text.StartsWith(b, StringComparison.Ordinal)) is { } before ? text[before.Length..] : text;
        text = AfterBalance.Select(a => text.IndexOf(a, StringComparison.Ordinal)).Where(i => i > 0).DefaultIfEmpty(-1).Min() is > 0 and var at && TryDate(text[at..].Trim().Split(' ')[^1], out _) ? text[..at] : text;
        return Balances.Contains(text, StringComparer.Ordinal);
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
    /// <param name="text">The text, with a line feed at the end of each line.</param>
    /// <param name="delimiter">What separates the fields.</param>
    /// <param name="numbers">Takes the line each row begins in.</param>
    public static List<string[]> Parse(string text, char delimiter, List<int>? numbers = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (line, begin) = (1, 1);
        var result = new List<string[]>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            line += c == '\n' ? 1 : 0;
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
                numbers?.Add(begin);
                StatementLimits.CheckLines(result.Count - 50);
            }

            fields.Clear();
            begin = line;
        }
    }

    // ------------------------------------------------------------------------------------------------ the columns

    private static readonly (string Field, string[] Names)[] Synonyms =
    [
        ("BookingDate", ["buchungstag", "buchungsdatum", "buchung", "datum", "date", "booking date", "transaction date", "belegdatum", "umsatzdatum", "started date", "completed date"]),
        ("ValueDate", ["valuta", "valutadatum", "wertstellung", "wert", "value date"]),
        ("Amount", ["betrag", "betrag (\u20ac)", "betrag (eur)", "betrag in eur", "umsatz", "umsatz in eur", "amount", "amount (eur)", "betrag eur", "summe"]),
        ("Debit", ["soll", "ausgang", "lastschrift", "belastung", "debit", "abgang", "auszahlung"]),
        ("Credit", ["haben", "eingang", "gutschrift", "credit", "zugang", "einzahlung"]),
        ("DebitCreditMark", ["soll/haben", "s/h", "soll / haben", "credit/debit", "debit/credit"]),
        ("Name", ["beg\u00fcnstigter / auftraggeber", "beguenstigter/zahlungspflichtiger", "beg\u00fcnstigter/zahlungspflichtiger", "auftraggeber/empf\u00e4nger", "auftraggeber / beg\u00fcnstigter", "zahlungsempf\u00e4nger*in", "zahlungspflichtige*r", "name zahlungsbeteiligter", "empf\u00e4nger", "auftraggeber", "zahlungsempf\u00e4nger", "name", "counterparty", "payee", "beschreibung", "description", "gegenkonto name"]),
        ("Iban", ["kontonummer/iban", "iban / kontonummer", "iban zahlungsbeteiligter", "iban", "konto-nr.", "kontonummer", "iban/kontonummer", "gegenkonto iban", "account"]),
        ("Purpose", ["verwendungszweck", "buchungstext", "zahlungsreferenz", "purpose", "reference", "referenz", "text", "vorgang/verwendungszweck", "buchungsdetails", "verwendungszweck 1", "verwendungszweck 2"]),
        ("Currency", ["w\u00e4hrung", "waehrung", "currency", "whrg"]),
        ("Reference", ["kundenreferenz", "end-to-end-referenz", "transaktions-id", "transaction id", "id", "buchungsreferenz", "primanota"]),
        ("Status", ["status", "buchungsstatus", "state", "info"]),
    ];

    /// <summary>The headers of exports that name both sides of a booking: who paid, who was paid.</summary>
    private static readonly (string Payer, string Payee)[] BothSides =
    [
        ("zahlungspflichtige*r", "zahlungsempf\u00e4nger*in"), ("zahlungspflichtiger", "zahlungsempf\u00e4nger"), ("zahlungspflichtiger", "beg\u00fcnstigter"),
        ("auftraggeber", "empf\u00e4nger"), ("auftraggeber", "beg\u00fcnstigter"), ("absender", "empf\u00e4nger"), ("payer", "payee"),
    ];

    /// <summary>What the headers of the own account hold: it stands beside the counterparty in many exports and must never be taken for it.</summary>
    private static readonly string[] OwnAccount = ["auftragskonto", "auftraggeberkonto", "kontoinhaber"];

    /// <summary>The column with the account the bookings belong to, the one with the IBAN first; null when the file has none.</summary>
    internal static int? OwnAccountColumn(IReadOnlyList<string> headers)
    {
        var names = headers.Select(Plain).ToList();
        var column = names.FindIndex(n => n.Contains("iban", StringComparison.Ordinal) && IsOwnAccount(n));
        column = column >= 0 ? column : names.FindIndex(n => n is "auftragskonto" or "auftraggeberkonto");
        return column >= 0 ? column : null;
    }

    private static bool IsOwnAccount(string name) => OwnAccount.Any(o => name.Contains(o, StringComparison.Ordinal));

    private static string Plain(string header) => header.Trim().Trim('"').ToLowerInvariant();

    /// <summary>A first guess of the columns from the headers (German and English names of the common banks) and from what the rows hold.</summary>
    public static CsvMapping Guess(CsvTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var mapping = new CsvMapping();
        var names = table.Headers.Select(Plain).ToArray();
        var used = Enumerable.Range(0, names.Length).Where(i => IsOwnAccount(names[i])).ToHashSet();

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

        int? Exactly(string name) => Array.IndexOf(names, name) is >= 0 and var i && !used.Contains(i) ? i : null;

        mapping.BookingDate = Find("BookingDate");
        mapping.ValueDate = Find("ValueDate");
        mapping.DebitCreditMark = Find("DebitCreditMark", exactFirst: false);
        mapping.Amount = Find("Amount");
        if (mapping.Amount is null)
        {
            mapping.Debit = Find("Debit");
            mapping.Credit = Find("Credit");
        }
        else if (Exactly("soll") is { } debit && Exactly("haben") is { } credit && used.Add(debit) && used.Add(credit))
        {
            // the amount column beside them holds only the original amount of some bookings
            (mapping.Debit, mapping.Credit) = (debit, credit);
        }

        mapping.Iban = Find("Iban");
        foreach (var (payer, payee) in BothSides)
        {
            if (Exactly(payer) is { } from && Exactly(payee) is { } to && used.Add(from) && used.Add(to))
            {
                (mapping.Name, mapping.Payee) = (from, to);
                break;
            }
        }

        mapping.Name ??= Find("Name");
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
            var line = table.LineOf(r);
            string? Get(int? i) => i is >= 0 and var x && x < row.Length && row[x].Length > 0 ? row[x] : null;

            if (Get(mapping.Status) is { } status && IsPending(status))
            {
                continue;
            }

            if (!TryDate(Get(mapping.BookingDate), out var date))
            {
                // a remark of one or two cells without an amount is no booking; everything else is named, whether its day is wrong or missing
                if (row.Count(f => f.Length > 0) > 2 || (Get(mapping.Amount) ?? Get(mapping.Debit) ?? Get(mapping.Credit)) is not null || Get(mapping.BookingDate)?.Any(char.IsAsciiDigit) == true)
                {
                    problems.Add(StatementProblem.Of(StatementProblem.BadDate, line, Get(mapping.BookingDate)));
                }

                continue;
            }

            // one of the two is empty; a text that is no number must not become a booking over nothing
            decimal amount, debit = 0m, credit = 0m;
            var (paid, received) = (Get(mapping.Debit), Get(mapping.Credit));
            var bad = paid is not null && !TryAmount(paid, out debit) ? paid : received is not null && !TryAmount(received, out credit) ? received : null;
            if (bad is not null)
            {
                problems.Add(StatementProblem.Of(StatementProblem.BadAmount, line, bad));
                continue;
            }

            amount = Math.Abs(credit) - Math.Abs(debit);
            if (amount == 0m && (mapping.Amount is not null || (paid is null && received is null)) && !TryAmount(Get(mapping.Amount), out amount))
            {
                problems.Add(StatementProblem.Of(StatementProblem.BadAmount, line, Get(mapping.Amount)));
                continue;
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

            var purpose = string.Join(" ", mapping.Purpose.Distinct().Take(StatementLimits.Columns).Select(i => Get(i)).Where(p => StatementDedup.Reference(p) is not null));
            result.Add(new StatementLine(
                date,
                ValueDate(Get(mapping.ValueDate)),
                amount,
                Get(mapping.Currency)?.ToUpperInvariant() is { Length: 3 } currency && currency.All(char.IsAsciiLetterUpper) ? currency : defaultCurrency,
                Get(mapping.Payee is not null && amount < 0m ? mapping.Payee : mapping.Name),
                Get(mapping.Iban)?.Replace(" ", "", StringComparison.Ordinal),
                purpose.Length == 0 ? null : SepaPurpose.Squeeze(purpose),
                Get(mapping.Reference),
                SepaPurpose.EndToEnd(purpose)) { Line = line });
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

    /// <summary>A value date: 30.02. is the last day of February (banks count thirty days a month); null for what is no day at all.</summary>
    private static DateOnly? ValueDate(string? text)
    {
        if (TryDate(text, out var day))
        {
            return day;
        }

        var parts = (text ?? string.Empty).Trim().Split('.', '-');
        if (parts.Length == 3 && parts[0].Length == 4)
        {
            Array.Reverse(parts);
        }

        return parts.Length == 3 && parts.All(p => p.Length is 1 or 2 or 4 && p.All(char.IsAsciiDigit)) && parts[2].Length != 1
            ? BankDay(int.Parse(parts[2], CultureInfo.InvariantCulture) + (parts[2].Length == 2 ? 2000 : 0), int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[0], CultureInfo.InvariantCulture))
            : null;
    }

    /// <summary>The day, with the 29th to 31st of a shorter month as its last day; null for what no calendar and no bank knows.</summary>
    internal static DateOnly? BankDay(int year, int month, int day) =>
        year is > 1990 and < 2100 && month is >= 1 and <= 12 && day is >= 1 and <= 31 ? new DateOnly(year, month, Math.Min(day, DateTime.DaysInMonth(year, month))) : null;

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
