using System.Text;
using MatBiz.Domain.Companies;
using MatBiz.Domain.Payments;

namespace MatBiz.Domain.Banking;

/// <summary>What a statement file may have at most: files come from outside, a crafted one must not cost more than a real one.</summary>
public static class StatementLimits
{
    /// <summary>The largest file: 10 MB.</summary>
    public const int Bytes = 10 * 1024 * 1024;

    /// <summary>The most bookings of one file.</summary>
    public const int Lines = 10_000;

    /// <summary>The most columns of a table.</summary>
    public const int Columns = 200;

    /// <summary>How deep XML may be nested; a CAMT file has about fifteen levels.</summary>
    public const int Depth = 64;

    /// <summary>The most problems that are named one by one.</summary>
    public const int Problems = 50;

    internal static void CheckLines(int count)
    {
        if (count > Lines)
        {
            throw new StatementException(StatementProblem.Of(StatementProblem.TooManyLines, Lines));
        }
    }
}

/// <summary>A statement file, read: its format, its bookings (texts cleaned and cut to what is stored) and what was wrong with it.</summary>
/// <param name="Format">The format its content has.</param>
/// <param name="Lines">The bookings; a booking over nothing is left out.</param>
/// <param name="Info">The account and the closing balance.</param>
/// <param name="Problems">What could not be read, as <see cref="StatementProblem"/>; at most <see cref="StatementLimits.Problems"/>.</param>
/// <param name="Table">The table of a CSV file; null for the other formats.</param>
/// <param name="Mapping">The columns the bookings of a CSV file were read with; null for the other formats.</param>
public sealed record StatementFile(
    StatementFormat Format,
    IReadOnlyList<StatementLine> Lines,
    StatementInfo Info,
    IReadOnlyList<string> Problems,
    CsvTable? Table = null,
    CsvMapping? Mapping = null)
{
    /// <summary>The longest name of a counterparty that is stored.</summary>
    public const int NameLength = 300;

    /// <summary>The longest account of a counterparty that is stored.</summary>
    public const int IbanLength = 40;

    /// <summary>The longest purpose that is stored.</summary>
    public const int PurposeLength = 2000;

    /// <summary>The longest end-to-end reference that is stored.</summary>
    public const int EndToEndLength = 100;

    /// <summary>The columns in which banks write the account the export belongs to.</summary>
    private static readonly string[] OwnAccount = ["auftragskonto", "iban auftragskonto"];

    /// <summary>
    /// Reads any statement file: decodes it, tells the format, takes the bookings. It never throws for the content of a file: what is no statement has no lines
    /// and a problem.
    /// </summary>
    /// <param name="content">The bytes of the file.</param>
    /// <param name="mapping">The columns of a CSV file; null lets the headers decide.</param>
    /// <param name="account">The IBAN of the account the file is read for: a file with several accounts gives its bookings.</param>
    /// <param name="currency">The currency of a table without one.</param>
    public static StatementFile Read(byte[] content, CsvMapping? mapping = null, string? account = null, string currency = "EUR")
    {
        ArgumentNullException.ThrowIfNull(content);
        var format = StatementFormat.Csv;
        try
        {
            if (content.Length > StatementLimits.Bytes)
            {
                throw new StatementException(StatementProblem.Of(StatementProblem.TooLarge, StatementLimits.Bytes / 1024 / 1024));
            }

            var text = CsvStatement.Decode(content);
            if (text.Contains('\0') || text.StartsWith("%PDF", StringComparison.Ordinal))
            {
                throw new StatementException(StatementProblem.Unreadable);
            }

            format = StatementFormats.Detect(text);
            var problems = new List<string>();
            switch (format)
            {
                case StatementFormat.Camt:
                    var camt = CamtStatement.Read(text, account);
                    return Of(format, camt.Lines, camt.Info, problems);
                case StatementFormat.Mt940:
                    var mt940 = Mt940Statement.Read(text, account);
                    return Of(format, mt940.Lines, mt940.Info, problems);
                default:
                    if (text.AsSpan().TrimStart().StartsWith("<"))
                    {
                        throw new StatementException(StatementProblem.Unreadable);
                    }

                    var table = CsvStatement.Read(text);
                    mapping ??= CsvStatement.Guess(table);
                    var lines = CsvStatement.Lines(table, mapping, problems, currency);
                    var own = Own(table);
                    return Of(format, lines, new StatementInfo(own, null, null) { Accounts = own is null ? [] : [own] }, problems) with { Table = table, Mapping = mapping };
            }
        }
        catch (StatementException ex)
        {
            return new StatementFile(format, [], new StatementInfo(null, null, null), [ex.Problem]);
        }
    }

    private static StatementFile Of(StatementFormat format, List<StatementLine> lines, StatementInfo info, List<string> problems)
    {
        var good = new List<StatementLine>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Amount == 0m)
            {
                continue;
            }

            if (!SettlementRules.IsAmount(Math.Abs(line.Amount)))
            {
                problems.Add(StatementProblem.Of(StatementProblem.BadAmount, i + 1, line.Amount));
                continue;
            }

            good.Add(line with
            {
                Currency = line.Currency.Length == 3 && line.Currency.All(char.IsAsciiLetterUpper) ? line.Currency : "EUR",
                CounterpartyName = Clean(line.CounterpartyName, NameLength),
                CounterpartyIban = Clean(line.CounterpartyIban, IbanLength),
                Purpose = Clean(line.Purpose, PurposeLength),
                Reference = Clean(line.Reference, PurposeLength),
                EndToEndId = Clean(line.EndToEndId, EndToEndLength),
            });
        }

        if (good.Count == 0 && problems.Count == 0)
        {
            problems.Add(StatementProblem.NoLines);
        }

        var balance = info.Balance is { } b && Math.Abs(b) <= SettlementRules.Largest ? Rounding.Commercial(b) : (decimal?)null;
        return new StatementFile(format, good, info with { Balance = balance, BalanceDate = balance is null ? null : info.BalanceDate }, [.. problems.Take(StatementLimits.Problems)]);
    }

    /// <summary>The text without control characters, spaces squeezed, cut to <paramref name="length"/> without splitting a character; null when nothing is left.</summary>
    internal static string? Clean(string? text, int length)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var result = new StringBuilder(Math.Min(text.Length, length));
        foreach (var rune in text.EnumerateRunes())
        {
            // a lone half of a pair comes as U+FFFD
            if (Rune.IsControl(rune) || Rune.IsWhiteSpace(rune))
            {
                if (result.Length > 0 && result[^1] != ' ')
                {
                    result.Append(' ');
                }

                continue;
            }

            if (result.Length + rune.Utf16SequenceLength > length)
            {
                break;
            }

            result.Append(rune.ToString());
        }

        return result.ToString().Trim() is { Length: > 0 } clean ? clean : null;
    }

    private static string? Own(CsvTable table)
    {
        for (var i = 0; i < table.Headers.Count; i++)
        {
            if (OwnAccount.Contains(table.Headers[i].ToLowerInvariant()))
            {
                var values = table.Rows.Where(r => i < r.Length && r[i].Length > 0).Select(r => Iban.Normalize(r[i])).Distinct(StringComparer.Ordinal).Take(2).ToList();
                return values.Count == 1 && Iban.IsValid(values[0]) ? values[0] : null;
            }
        }

        return null;
    }
}
