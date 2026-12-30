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
                    var camt = CamtStatement.Read(text, account, problems);
                    return Of(format, camt.Lines, camt.Info, problems, account);
                case StatementFormat.Mt940:
                    var mt940 = Mt940Statement.Read(text, account, problems);
                    return Of(format, mt940.Lines, mt940.Info, problems, account);
                default:
                    if (text.AsSpan().TrimStart().StartsWith("<"))
                    {
                        throw new StatementException(StatementProblem.Unreadable);
                    }

                    var table = CsvStatement.Read(text);
                    mapping ??= CsvStatement.Guess(table);
                    var (rows, info) = OfAccount(table, account, problems);
                    return Of(format, CsvStatement.Lines(rows, mapping, problems, currency), info, problems, account) with { Table = table, Mapping = mapping };
            }
        }
        catch (StatementException ex)
        {
            return new StatementFile(format, [], new StatementInfo(null, null, null), [ex.Problem]);
        }
    }

    private static StatementFile Of(StatementFormat format, List<StatementLine> lines, StatementInfo info, List<string> problems, string? account)
    {
        // some exports write the account itself beside the counterparty: it is never the other side
        var own = new[] { Iban.Normalize(account), info.Iban }.OfType<string>().ToHashSet(StringComparer.Ordinal);
        var good = new List<StatementLine>(lines.Count);
        foreach (var line in lines)
        {
            if (line.Amount == 0m)
            {
                continue;
            }

            if (!SettlementRules.IsAmount(Math.Abs(line.Amount)))
            {
                problems.Add(StatementProblem.Of(StatementProblem.BadAmount, line.Line, line.Amount));
                continue;
            }

            var counterparty = Clean(line.CounterpartyIban, IbanLength);
            var isOwn = counterparty is not null && own.Contains(Iban.Normalize(counterparty));
            good.Add(line with
            {
                Currency = line.Currency.Length == 3 && line.Currency.All(char.IsAsciiLetterUpper) ? line.Currency : "EUR",
                CounterpartyName = Clean(line.CounterpartyName, NameLength),
                CounterpartyIban = isOwn ? null : counterparty,
                OwnIban = isOwn ? counterparty : null,
                Purpose = Clean(line.Purpose, PurposeLength),
                Reference = StatementDedup.Reference(Clean(line.Reference, PurposeLength)),
                EndToEndId = StatementDedup.Reference(Clean(line.EndToEndId, EndToEndLength)),
                BatchTotal = line.BatchTotal is { } total && SettlementRules.IsAmount(Math.Abs(total)) ? total : null,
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

    /// <summary>The rows of the table that belong to <paramref name="account"/>, by the column with the own account when the file has one.</summary>
    private static (CsvTable Rows, StatementInfo Info) OfAccount(CsvTable table, string? account, List<string> problems)
    {
        if (CsvStatement.OwnAccountColumn(table.Headers) is not { } column)
        {
            // one account for the whole file, named above the table
            return (table, table.AccountIban is { } iban ? StatementAccounts.Choose([iban], account).Info : new StatementInfo(null, null, null));
        }

        var ids = table.Rows.Select(r => column < r.Length ? StatementAccounts.Id(r[column]) : null).ToList();
        var (keep, info) = StatementAccounts.Choose(ids, account);
        var kept = Enumerable.Range(0, table.Rows.Count).Where(i => keep[i]).ToList();
        foreach (var i in Enumerable.Range(0, table.Rows.Count).Where(i => !keep[i] && ids[i] is null && table.Rows[i].Count(f => f.Length > 0) > 2))
        {
            problems.Add(StatementProblem.Of(StatementProblem.NoAccount, table.LineOf(i)));
        }

        return (table with { Rows = [.. kept.Select(i => table.Rows[i])], RowLines = [.. kept.Select(table.LineOf)] }, info);
    }
}
