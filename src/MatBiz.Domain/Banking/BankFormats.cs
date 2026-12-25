using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using MatBiz.Domain.Companies;

namespace MatBiz.Domain.Banking;

/// <summary>What a statement file says besides its bookings: the account it belongs to and its closing balance.</summary>
/// <param name="Iban">The account the bookings belong to; null when the file does not say it.</param>
/// <param name="Balance">The closing balance, below zero when the account is overdrawn.</param>
/// <param name="BalanceDate">The day of the balance.</param>
public sealed record StatementInfo(string? Iban, decimal? Balance, DateOnly? BalanceDate)
{
    /// <summary>Every account the file has bookings of; more than one when a bank puts several accounts into one file.</summary>
    public IReadOnlyList<string> Accounts { get; init; } = [];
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
    /// when the file has any. Throws <see cref="StatementException"/> for what is no well-formed XML, has a DTD, is nested too deep or has too many bookings.
    /// </summary>
    public static (List<StatementLine> Lines, StatementInfo Info) Read(string xml, string? account = null)
    {
        var doc = Load(xml);
        var lines = new List<StatementLine>();
        var statements = doc.Descendants().Where(e => e.Name.LocalName is "Stmt" or "Rpt" or "Ntfctn").Select(e => (Element: e, Iban: Account(e))).ToList();
        var accounts = statements.Select(s => s.Iban).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var wanted = Iban.Normalize(account);
        if (accounts.Contains(wanted, StringComparer.Ordinal))
        {
            statements.RemoveAll(s => s.Iban is { } other && other != wanted);
        }

        (decimal Amount, DateOnly? Date, bool Booked)? closing = null;
        foreach (var (stmt, _) in statements)
        {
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
                ReadEntry(entry, lines);
                StatementLimits.CheckLines(lines.Count);
            }
        }

        return (lines, new StatementInfo(accounts.Contains(wanted, StringComparer.Ordinal) ? wanted : accounts.FirstOrDefault(), closing?.Amount, closing?.Date) { Accounts = accounts });
    }

    private static void ReadEntry(XElement entry, List<StatementLine> lines)
    {
        // only what the bank has booked: PDNG is still open, INFO is no booking
        var status = (Path(entry, "Sts", "Cd") ?? Child(entry, "Sts"))?.Value.Trim();
        var sign = Child(entry, "CdtDbtInd")?.Value.Trim() == "DBIT" ? -1m : 1m;
        var booking = Date(Child(entry, "BookgDt")) ?? Date(Child(entry, "ValDt"));
        if (status is "PDNG" or "INFO" || booking is not { } day || Amount(entry) is not { } total)
        {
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
            lines.Add(new StatementLine(day, valueDate, sign * total, currency, null, null, info is null ? null : SepaPurpose.Squeeze(info), entryRef));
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
                string.IsNullOrWhiteSpace(purpose) ? null : SepaPurpose.Squeeze(purpose), reference, endToEnd is "NOTPROVIDED" ? null : endToEnd));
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
            return XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new StatementException(StatementProblem.Unreadable, ex);
        }
    }

    private static string? Account(XElement statement) => Iban.Normalize(Path(statement, "Acct", "Id", "IBAN")?.Value) is { Length: > 0 and <= Iban.MaxLength } iban ? iban : null;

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
        return text is { Length: >= 10 } && DateOnly.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.Year is > 1990 and < 2100 ? day : null;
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
    /// when the file has any. Throws <see cref="StatementException"/> when it has too many bookings.
    /// </summary>
    public static (List<StatementLine> Lines, StatementInfo Info) Read(string text, string? account = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var statements = new List<Statement>();
        Statement? current = null;
        (DateOnly Date, DateOnly? Value, decimal Amount, string? Ref)? pending = null;
        var count = 0;

        void Flush(string? info)
        {
            if (pending is not { } p || current is null)
            {
                return;
            }

            var (name, iban, purpose, endToEnd) = Info86(info);
            current.Lines.Add(new StatementLine(p.Date, p.Value, p.Amount, current.Currency ?? "EUR", name, iban, purpose, p.Ref, endToEnd));
            StatementLimits.CheckLines(++count);
            pending = null;
        }

        for (var match = TagRegex().Match(normalized); match.Success;)
        {
            var tag = match.Groups["tag"].Value;
            var start = match.Index + match.Length;
            match = match.NextMatch();
            var value = normalized[start..(match.Success ? match.Index : normalized.Length)].TrimEnd('\n', '-', '}', ' ');
            if (tag is "20" || current is null)
            {
                // every message begins with :20: and has its own account
                Flush(null);
                statements.Add(current = new Statement());
                StatementLimits.CheckLines(statements.Count);
            }

            switch (tag)
            {
                case "25":
                    current.Iban ??= AccountOf(value);
                    break;
                case "60F" or "60M":
                    current.Currency ??= BalanceField().Match(value) is { Success: true } first ? first.Groups["cur"].Value : null;
                    break;
                case "61":
                    Flush(null);
                    pending = Booking(value.Replace("\n", string.Empty, StringComparison.Ordinal));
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
        var accounts = statements.Select(s => s.Iban).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var wanted = Iban.Normalize(account);
        if (accounts.Contains(wanted, StringComparer.Ordinal))
        {
            statements.RemoveAll(s => s.Iban is { } other && other != wanted);
        }

        var last = statements.Where(s => s.Balance is not null).OrderBy(s => s.BalanceDate).LastOrDefault();
        return ([.. statements.SelectMany(s => s.Lines)],
            new StatementInfo(accounts.Contains(wanted, StringComparer.Ordinal) ? wanted : accounts.FirstOrDefault(), last?.Balance, last?.BalanceDate) { Accounts = accounts });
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
            return (null, null, SepaPurpose.Clean(flat) is { Length: > 0 } whole ? whole : null, SepaPurpose.EndToEnd(flat));
        }

        var fields = new Dictionary<int, StringBuilder>();
        foreach (var part in flat.Split(separator).Skip(1))
        {
            if (part.Length >= 2 && char.IsAsciiDigit(part[0]) && char.IsAsciiDigit(part[1]))
            {
                var code = ((part[0] - '0') * 10) + (part[1] - '0');
                if (!fields.TryGetValue(code, out var sb))
                {
                    fields[code] = sb = new StringBuilder();
                }

                sb.Append(part.AsSpan(2));
            }
        }

        string Join(IEnumerable<int> codes) => string.Concat(codes.Where(fields.ContainsKey).Select(c => fields[c].ToString()));
        var raw = Join(Enumerable.Range(20, 10).Concat(Enumerable.Range(60, 4)));
        var purpose = SepaPurpose.Clean(raw);
        var name = Join([32, 33]).Trim();
        var iban = fields.TryGetValue(31, out var ib) ? ib.ToString().Trim() : null;
        return (name.Length == 0 ? null : name, string.IsNullOrWhiteSpace(iban) ? null : iban, purpose.Length == 0 ? null : purpose, SepaPurpose.EndToEnd(raw));
    }

    private static (DateOnly Date, DateOnly? Value, decimal Amount, string? Ref)? Booking(string value)
    {
        var m = Line61().Match(value);
        if (!m.Success || !TryYymmdd(m.Groups["date"].Value, out var valueDate) || !TryAmount(m.Groups["amount"].Value, out var amount))
        {
            return null;
        }

        var booking = valueDate;
        if (m.Groups["entry"].Success)
        {
            var month = int.Parse(m.Groups["entry"].ValueSpan[..2], CultureInfo.InvariantCulture);
            var day = int.Parse(m.Groups["entry"].ValueSpan[2..], CultureInfo.InvariantCulture);
            var year = valueDate.Year + (month == 1 && valueDate.Month == 12 ? 1 : month == 12 && valueDate.Month == 1 ? -1 : 0);
            if (month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month))
            {
                booking = new DateOnly(year, month, day);
            }
        }

        var rest = m.Groups["rest"].Value;
        var bankRef = rest.Contains("//", StringComparison.Ordinal) ? rest[(rest.IndexOf("//", StringComparison.Ordinal) + 2)..].Trim() : null;
        return (booking, valueDate, m.Groups["mark"].Value is "D" or "RC" ? -amount : amount, string.IsNullOrWhiteSpace(bankRef) || bankRef is "NONREF" ? null : bankRef);
    }

    /// <summary>The account of :25: when it is an IBAN, also with the currency behind it; bank code and account number are none.</summary>
    private static string? AccountOf(string value)
    {
        var text = Iban.Normalize(value);
        if (text.Length > Iban.MinLength + 3 && !Iban.IsValid(text) && Iban.IsValid(text[..^3]))
        {
            return text[..^3];
        }

        return text.Length is >= Iban.MinLength and <= Iban.MaxLength && text[..2].All(char.IsAsciiLetterUpper) && text[2..].All(char.IsAsciiLetterOrDigit) && char.IsAsciiDigit(text[2]) && char.IsAsciiDigit(text[3])
            ? text
            : null;
    }

    private static bool TryAmount(string text, out decimal amount) =>
        decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);

    private static bool TryYymmdd(string s, out DateOnly date) =>
        DateOnly.TryParseExact("20" + s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private sealed class Statement
    {
        public string? Iban { get; set; }

        public string? Currency { get; set; }

        public decimal? Balance { get; set; }

        public DateOnly? BalanceDate { get; set; }

        public List<StatementLine> Lines { get; } = [];
    }
}
