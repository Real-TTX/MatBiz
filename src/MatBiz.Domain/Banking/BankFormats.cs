using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MatBiz.Domain.Banking;

/// <summary>What a statement file says besides its bookings: the account it belongs to and its closing balance.</summary>
/// <param name="Iban">The account the bookings belong to; null when the file does not say it.</param>
/// <param name="Balance">The closing balance, below zero when the account is overdrawn.</param>
/// <param name="BalanceDate">The day of the balance.</param>
public sealed record StatementInfo(string? Iban, decimal? Balance, DateOnly? BalanceDate)
{
    /// <summary>
    /// Every account the file has bookings of, as the bank writes it (an IBAN, or bank code and account number); more than one when a bank puts several accounts
    /// into one file.
    /// </summary>
    public IReadOnlyList<string> Accounts { get; init; } = [];

    /// <summary>The file has several accounts and none of them is known to be the one it is read for: its bookings must not go into one account.</summary>
    public bool HasSeveral { get; init; }

    /// <summary>The file belongs to another account than the one it is read for.</summary>
    public bool IsOther { get; init; }

    /// <summary>Whether the file has bookings of the account with <paramref name="iban"/>.</summary>
    public bool Names(string? iban) => Domain.Companies.Iban.Normalize(iban) is { Length: > 0 } wanted && Accounts.Any(id => StatementAccounts.Compare(wanted, id) == AccountMatch.Same);
}

/// <summary>The kinds of statement files.</summary>
public enum StatementFormat
{
    /// <summary>A table as text.</summary>
    Csv,

    /// <summary>ISO 20022 (camt.052, camt.053, camt.054).</summary>
    Camt,

    /// <summary>SWIFT MT940.</summary>
    Mt940,
}

/// <summary>A file that is no statement at all, or one that breaks a limit: the text key says which (<see cref="StatementProblem"/>).</summary>
public sealed class StatementException : FormatException
{
    /// <summary>A file with the problem <paramref name="problem"/>.</summary>
    public StatementException(string problem)
        : base(problem) => Problem = problem;

    /// <summary>A file with the problem <paramref name="problem"/> because of <paramref name="inner"/>.</summary>
    public StatementException(string problem, Exception inner)
        : base(problem, inner) => Problem = problem;

    /// <summary>The problem as <see cref="StatementProblem"/> writes it.</summary>
    public string Problem { get; }
}

/// <summary>Tells the formats of statement files apart by their content.</summary>
public static partial class StatementFormats
{
    [GeneratedRegex(@"(^|[\r\n]):(20|25|60F|61):")]
    private static partial Regex Mt940Tag();

    /// <summary>The format of <paramref name="text"/>; what is neither CAMT nor MT940 is read as CSV.</summary>
    public static StatementFormat Detect(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var head = text.AsSpan().TrimStart("\ufeff \r\n\t");
        head = head[..Math.Min(head.Length, 4000)];
        if (head.StartsWith("<") && (head.Contains("camt.05", StringComparison.Ordinal) || head.Contains("BkToCstmr", StringComparison.Ordinal)))
        {
            return StatementFormat.Camt;
        }

        return Mt940Tag().IsMatch(head) ? StatementFormat.Mt940 : StatementFormat.Csv;
    }
}

/// <summary>
/// ISO 20022 statements (camt.052, camt.053, camt.054), the format every European bank exports. Entries with several transactions (a batch) become one line per
/// transaction when the transactions carry their own amounts and these add up to the entry. Namespaces of all versions are accepted (the names of the elements decide).
/// </summary>
public static class CamtStatement
{
    /// <summary>
    /// The bookings, the account and the closing balance of <paramref name="xml"/>. With <paramref name="account"/> only the statements of that account are read
    /// when the file has any. Booked entries that cannot be read are named in <paramref name="problems"/>. Throws <see cref="StatementException"/> for what is no
    /// well-formed XML, has a DTD, is nested too deep or has too many bookings.
    /// </summary>
    public static (List<StatementLine> Lines, StatementInfo Info) Read(string xml, string? account = null, List<string>? problems = null)
    {
        var doc = Load(xml);
        var lines = new List<StatementLine>();
        problems ??= [];
        var statements = doc.Descendants().Where(e => e.Name.LocalName is "Stmt" or "Rpt" or "Ntfctn").ToList();
        var ids = statements.ConvertAll(Account);
        var (keep, info) = StatementAccounts.Choose(ids, account);
        (decimal Amount, DateOnly? Date, bool Booked)? closing = null;
        for (var i = 0; i < statements.Count; i++)
        {
            var stmt = statements[i];
            if (!keep[i])
            {
                if (ids[i] is null && Children(stmt, "Ntry").Any())
                {
                    problems.Add(StatementProblem.Of(StatementProblem.NoAccount, Line(stmt)));
                }

                continue;
            }

            foreach (var bal in Children(stmt, "Bal"))
            {
                var code = Path(bal, "Tp", "CdOrPrtry", "Cd")?.Value.Trim();
                if (code is not ("CLBD" or "CLAV") || Amount(bal) is not { } amount)
                {
                    continue;
                }

                // the booked balance counts, the available one only without it; of several days the last
                var next = (Amount: Child(bal, "CdtDbtInd")?.Value.Trim() == "DBIT" ? -Math.Abs(amount) : amount, Date: Date(Child(bal, "Dt")), Booked: code == "CLBD");
                if (closing is not { } old || (next.Booked && !old.Booked) || (next.Booked == old.Booked && (next.Date ?? DateOnly.MinValue) >= (old.Date ?? DateOnly.MinValue)))
                {
                    closing = next;
                }
            }

            foreach (var entry in Children(stmt, "Ntry"))
            {
                ReadEntry(entry, lines, problems);
                StatementLimits.CheckLines(lines.Count);
            }
        }

        return (lines, info with { Balance = closing?.Amount, BalanceDate = closing?.Date });
    }

    private static void ReadEntry(XElement entry, List<StatementLine> lines, List<string> problems)
    {
        // only what the bank has booked: PDNG is still open, INFO is no booking
        var status = (Path(entry, "Sts", "Cd") ?? Child(entry, "Sts"))?.Value.Trim();
        var sign = Child(entry, "CdtDbtInd")?.Value.Trim() == "DBIT" ? -1m : 1m;
        var booking = Date(Child(entry, "BookgDt")) ?? Date(Child(entry, "ValDt"));
        if (status is "PDNG" or "INFO")
        {
            return;
        }

        if (booking is not { } day)
        {
            problems.Add(StatementProblem.Of(StatementProblem.BadDate, Line(entry), (Child(entry, "BookgDt") ?? Child(entry, "ValDt"))?.Value));
            return;
        }

        if (Amount(entry) is not { } total)
        {
            problems.Add(StatementProblem.Of(StatementProblem.BadAmount, Line(entry), Child(entry, "Amt")?.Value));
            return;
        }

        var valueDate = Date(Child(entry, "ValDt"));
        var currency = Currency(entry) ?? "EUR";
        var entryRef = Text(Child(entry, "AcctSvcrRef"));
        var info = Text(Child(entry, "AddtlNtryInf"));
        var details = Children(entry, "NtryDtls").SelectMany(d => Children(d, "TxDtls")).ToList();
        decimal Sign(XElement tx) => Child(tx, "CdtDbtInd")?.Value.Trim() is { Length: > 0 } own ? (own == "DBIT" ? -1m : 1m) : sign;

        // a batch is split only when its parts are the entry to the cent: else money would appear or disappear
        var split = details.Count > 1
            && details.All(d => Amount(d) is not null && (Currency(d) ?? currency) == currency)
            && details.Sum(d => Sign(d) * Amount(d)!.Value) == sign * total;
        if (details.Count == 0 || (details.Count > 1 && !split))
        {
            lines.Add(new StatementLine(day, valueDate, sign * total, currency, null, null, info is null ? null : SepaPurpose.Squeeze(info), entryRef) { Line = Line(entry) });
            return;
        }

        for (var i = 0; i < details.Count; i++)
        {
            var tx = details[i];
            var txSign = split ? Sign(tx) : sign;
            var party = txSign > 0 ? "Dbtr" : "Cdtr";
            var name = PartyName(tx, party) ?? PartyName(tx, txSign > 0 ? "UltmtDbtr" : "UltmtCdtr");
            var iban = Text(Path(tx, "RltdPties", party + "Acct", "Id", "IBAN"));
            var remittance = Child(tx, "RmtInf");
            var purpose = remittance is null ? string.Empty : string.Join(" ", remittance.Descendants().Where(e => e.Name.LocalName == "Ustrd").Select(e => e.Value.Trim()));
            if (string.IsNullOrWhiteSpace(purpose))
            {
                purpose = Text(remittance?.Descendants().FirstOrDefault(e => e.Name.LocalName == "CdtrRefInf")?.Descendants().FirstOrDefault(e => e.Name.LocalName == "Ref")) ?? info ?? string.Empty;
            }

            var reference = Text(Path(tx, "Refs", "AcctSvcrRef")) ?? (entryRef is null ? null : split ? string.Create(CultureInfo.InvariantCulture, $"{entryRef}/{i + 1}") : entryRef);
            var endToEnd = Text(Path(tx, "Refs", "EndToEndId"));
            lines.Add(new StatementLine(day, valueDate, split ? txSign * Amount(tx)!.Value : sign * total, currency, name, iban,
                string.IsNullOrWhiteSpace(purpose) ? null : SepaPurpose.Squeeze(purpose), reference, StatementDedup.Reference(endToEnd)) { Line = Line(tx), BatchTotal = split ? sign * total : null });
        }
    }

    /// <summary>The document without anything that makes a small file expensive: no DTD (no entities), no other files, a limit for depth and size.</summary>
    private static XDocument Load(string xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = StatementLimits.Bytes, IgnoreComments = true, IgnoreProcessingInstructions = true };
        try
        {
            using (var probe = XmlReader.Create(new StringReader(xml), settings))
            {
                while (probe.Read())
                {
                    if (probe.Depth > StatementLimits.Depth)
                    {
                        throw new StatementException(StatementProblem.Unreadable);
                    }
                }
            }

            using var reader = XmlReader.Create(new StringReader(xml), settings);
            return XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException ex)
        {
            throw new StatementException(StatementProblem.Unreadable, ex);
        }
    }

    private static string? Account(XElement statement) => StatementAccounts.Id(Path(statement, "Acct", "Id", "IBAN")?.Value ?? Path(statement, "Acct", "Id", "Othr", "Id")?.Value);

    private static int Line(XElement e) => ((IXmlLineInfo)e).LineNumber;

    private static string? PartyName(XElement tx, string party) =>
        Text((Path(tx, "RltdPties", party) is { } p ? Child(p, "Nm") ?? Path(p, "Pty", "Nm") : null));

    private static string? Text(XElement? e) => e?.Value.Trim() is { Length: > 0 } text ? text : null;

    private static IEnumerable<XElement> Children(XElement e, string name) => e.Elements().Where(x => x.Name.LocalName == name);

    private static XElement? Child(XElement e, string name) => e.Elements().FirstOrDefault(x => x.Name.LocalName == name);

    private static XElement? Path(XElement e, params string[] names)
    {
        XElement? current = e;
        foreach (var n in names)
        {
            current = current is null ? null : Child(current, n);
        }

        return current;
    }

    private static XElement? AmountElement(XElement e) => Child(e, "Amt") ?? Path(e, "AmtDtls", "TxAmt", "Amt");

    private static string? Currency(XElement e) => AmountElement(e)?.Attribute("Ccy")?.Value.Trim() is { Length: 3 } currency ? currency.ToUpperInvariant() : null;

    private static decimal? Amount(XElement e) =>
        AmountElement(e) is { } amt && decimal.TryParse(amt.Value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var v)
            ? v
            : null;

    /// <summary>The day as the bank wrote it: of a point in time its first ten characters, never turned into another time zone.</summary>
    private static DateOnly? Date(XElement? e)
    {
        var text = (e is null ? null : (Child(e, "Dt") ?? Child(e, "DtTm"))?.Value ?? (e.HasElements ? null : e.Value))?.Trim();
        return text is { Length: >= 10 } && text[4] == '-' && text[7] == '-' && Number(text[..4]) is { } year && Number(text[5..7]) is { } month && Number(text[8..10]) is { } day
            ? CsvStatement.BankDay(year, month, day)
            : null;

        static int? Number(string digits) => digits.All(char.IsAsciiDigit) ? int.Parse(digits, CultureInfo.InvariantCulture) : null;
    }
}

/// <summary>
/// SWIFT MT940, the older statement format that many banks and accounting programs still offer. The German structured field :86: (?20 to ?29 purpose,
/// ?31 IBAN, ?32 and ?33 name, SEPA tags inside the purpose) is read; an unstructured :86: is the purpose as a whole.
/// </summary>
public static partial class Mt940Statement
{
    [GeneratedRegex(@"^(?<date>[0-9]{6})(?<entry>[0-9]{4})?(?<mark>R?[CD])(?<fund>[A-Z])?(?<amount>[0-9]{1,15},[0-9]*)(?<type>[A-Z][A-Z0-9]{3})?(?<rest>.*)$", RegexOptions.Singleline)]
    private static partial Regex Line61();

    [GeneratedRegex(@"^(?<mark>[CD])(?<date>[0-9]{6})(?<cur>[A-Z]{3})(?<amount>[0-9]{1,15},[0-9]*)")]
    private static partial Regex BalanceField();

    [GeneratedRegex(@"^:(?<tag>[0-9]{2}[A-Z]?):", RegexOptions.Multiline)]
    private static partial Regex TagRegex();

    /// <summary>
    /// The bookings, the account and the closing balance of <paramref name="text"/>. With <paramref name="account"/> only the statements of that account are read
    /// when the file has any. A :61: that cannot be read is named in <paramref name="problems"/>. Throws <see cref="StatementException"/> when it has too many bookings.
    /// </summary>
    public static (List<StatementLine> Lines, StatementInfo Info) Read(string text, string? account = null, List<string>? problems = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var statements = new List<Statement>();
        Statement? current = null;
        (DateOnly Date, DateOnly? Value, decimal Amount, string? Ref, int Line)? pending = null;
        var (count, line, counted) = (0, 1, 0);

        void Flush(string? info)
        {
            if (pending is not { } p || current is null)
            {
                return;
            }

            var (name, iban, purpose, endToEnd) = Info86(info);
            current.Lines.Add(new StatementLine(p.Date, p.Value, p.Amount, current.Currency ?? "EUR", name, iban, purpose, p.Ref, endToEnd) { Line = p.Line });
            StatementLimits.CheckLines(++count);
            pending = null;
        }

        for (var match = TagRegex().Match(normalized); match.Success;)
        {
            var tag = match.Groups["tag"].Value;
            var start = match.Index + match.Length;
            line += normalized.AsSpan(counted, match.Index - counted).Count('\n');
            counted = match.Index;
            match = match.NextMatch();
            var value = normalized[start..(match.Success ? match.Index : normalized.Length)].TrimEnd('\n', '-', '}', ' ');
            if (tag is "20" || current is null)
            {
                // every message begins with :20: and has its own account
                Flush(null);
                statements.Add(current = new Statement { Line = line });
                StatementLimits.CheckLines(statements.Count);
            }

            switch (tag)
            {
                case "25":
                    current.Account ??= StatementAccounts.Id(value);
                    break;
                case "60F" or "60M":
                    current.Currency ??= BalanceField().Match(value) is { Success: true } first ? first.Groups["cur"].Value : null;
                    break;
                case "61":
                    Flush(null);
                    pending = Booking(value.Replace("\n", string.Empty, StringComparison.Ordinal), line, current.Problems);
                    break;
                case "86":
                    Flush(value);
                    break;
                case "62F":
                    Flush(null);
                    if (BalanceField().Match(value) is { Success: true } b && TryYymmdd(b.Groups["date"].Value, out var day) && TryAmount(b.Groups["amount"].Value, out var amount))
                    {
                        (current.Balance, current.BalanceDate) = (b.Groups["mark"].Value == "D" ? -amount : amount, day);
                    }

                    break;
                default:
                    break;
            }
        }

        Flush(null);

        // a message without :25: goes on with the account of the one before it
        for (var i = 1; i < statements.Count; i++)
        {
            statements[i].Account ??= statements[i - 1].Account;
        }

        var (keep, about) = StatementAccounts.Choose([.. statements.Select(s => s.Account)], account);
        var kept = statements.Where((_, i) => keep[i]).ToList();
        problems?.AddRange(kept.SelectMany(s => s.Problems));
        problems?.AddRange(statements.Where((s, i) => !keep[i] && s.Account is null && s.Lines.Count > 0).Select(s => StatementProblem.Of(StatementProblem.NoAccount, s.Line)));
        var last = kept.Where(s => s.Balance is not null).OrderBy(s => s.BalanceDate).LastOrDefault();
        return ([.. kept.SelectMany(s => s.Lines)], about with { Balance = last?.Balance, BalanceDate = last?.BalanceDate });
    }

    /// <summary>The field :86:: structured (German "?20" subfields) or plain text.</summary>
    public static (string? Name, string? Iban, string? Purpose, string? EndToEnd) Info86(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return (null, null, null, null);
        }

        var flat = text.Replace("\n", string.Empty, StringComparison.Ordinal);
        var separator = flat.Length > 3 && !char.IsLetterOrDigit(flat[3]) && flat[3] != ' ' ? flat[3] : '?';
        if (!flat.Contains(separator + "20", StringComparison.Ordinal) && !flat.Contains(separator + "32", StringComparison.Ordinal))
        {
            var plain = SepaPurpose.Join(text.Split('\n'));
            return (null, null, SepaPurpose.Clean(plain) is { Length: > 0 } whole ? whole : null, SepaPurpose.EndToEnd(plain));
        }

        var fields = new Dictionary<int, List<string>>();
        foreach (var part in flat.Split(separator).Skip(1))
        {
            if (part.Length >= 2 && char.IsAsciiDigit(part[0]) && char.IsAsciiDigit(part[1]))
            {
                var code = ((part[0] - '0') * 10) + (part[1] - '0');
                if (!fields.TryGetValue(code, out var pieces))
                {
                    fields[code] = pieces = [];
                }

                pieces.Add(part[2..]);
            }
        }

        IEnumerable<string> Pieces(IEnumerable<int> codes) => codes.Where(fields.ContainsKey).SelectMany(c => fields[c]);
        var raw = SepaPurpose.Join(Pieces(Enumerable.Range(20, 10).Concat(Enumerable.Range(60, 4))));
        var purpose = SepaPurpose.Clean(raw);
        var name = string.Concat(Pieces([32, 33])).Trim();
        var iban = string.Concat(Pieces([31])).Trim();
        return (name.Length == 0 ? null : name, string.IsNullOrWhiteSpace(iban) ? null : iban, purpose.Length == 0 ? null : purpose, SepaPurpose.EndToEnd(raw));
    }

    private static (DateOnly Date, DateOnly? Value, decimal Amount, string? Ref, int Line)? Booking(string value, int line, List<string> problems)
    {
        // the value date may be 30 February: banks count thirty days a month
        var date = value[..Math.Min(value.Length, 6)];
        if (date.Length < 6 || !date.All(char.IsAsciiDigit) || BankDay(2000 + Two(date, 0), Two(date, 2), Two(date, 4)) is not { } valueDate)
        {
            problems.Add(StatementProblem.Of(StatementProblem.BadDate, line, date));
            return null;
        }

        var m = Line61().Match(value);
        if (!m.Success || !TryAmount(m.Groups["amount"].Value, out var amount))
        {
            problems.Add(StatementProblem.Of(StatementProblem.BadAmount, line, value));
            return null;
        }

        var booking = valueDate;
        if (m.Groups["entry"].Success)
        {
            var (month, day) = (Two(m.Groups["entry"].Value, 0), Two(m.Groups["entry"].Value, 2));
            var year = valueDate.Year + (month == 1 && valueDate.Month == 12 ? 1 : month == 12 && valueDate.Month == 1 ? -1 : 0);
            booking = BankDay(year, month, day) ?? valueDate;
        }

        var rest = m.Groups["rest"].Value;
        var bankRef = rest.Contains("//", StringComparison.Ordinal) ? rest[(rest.IndexOf("//", StringComparison.Ordinal) + 2)..].Trim() : null;
        return (booking, valueDate, m.Groups["mark"].Value is "D" or "RC" ? -amount : amount, StatementDedup.Reference(bankRef), line);

        static int Two(string digits, int at) => ((digits[at] - '0') * 10) + (digits[at + 1] - '0');
        static DateOnly? BankDay(int year, int month, int day) => CsvStatement.BankDay(year, month, day);
    }

    private static bool TryAmount(string text, out decimal amount) =>
        decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);

    private static bool TryYymmdd(string s, out DateOnly date) =>
        DateOnly.TryParseExact("20" + s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private sealed class Statement
    {
        public string? Account { get; set; }

        public int Line { get; init; }

        public string? Currency { get; set; }

        public decimal? Balance { get; set; }

        public DateOnly? BalanceDate { get; set; }

        public List<StatementLine> Lines { get; } = [];

        public List<string> Problems { get; } = [];
    }
}
