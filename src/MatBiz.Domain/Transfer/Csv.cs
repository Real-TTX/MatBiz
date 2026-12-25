using System.Text;

namespace MatBiz.Domain.Transfer;

/// <summary>One row of a CSV file: the line of the file it starts on (the header is line 1) and its cells, as many as the headers.</summary>
/// <param name="Line">The line of the file the row starts on; a cell with a line break makes the next row start later.</param>
/// <param name="Cells">The cells, as many as the headers: missing ones are empty, extra ones are dropped.</param>
public sealed record CsvRow(int Line, IReadOnlyList<string> Cells)
{
    /// <summary>The cell <paramref name="index"/>.</summary>
    public string this[int index] => Cells[index];
}

/// <summary>A table read from a CSV file: the headers, the rows below them (empty rows left out) and the separator that was found.</summary>
/// <param name="Headers">The headers of the first line, trimmed.</param>
/// <param name="Rows">The rows below the headers.</param>
/// <param name="Separator">The separator: <c>;</c>, <c>,</c> or a tab.</param>
public sealed record CsvTable(IReadOnlyList<string> Headers, IReadOnlyList<CsvRow> Rows, char Separator);

/// <summary>
/// CSV as spreadsheets write it (port of generation 2's <c>Csv</c>). Reading: the separator <c>;</c>, <c>,</c> or tab is the one the first line has
/// most of; cells in quotes may hold the separator, doubled quotes and line breaks; UTF-8 with or without BOM, UTF-16 with BOM, else Windows-1252
/// (what German Excel writes as "CSV (Trennzeichen-getrennt)"). Writing: semicolon, UTF-8 with BOM, CRLF, a cell that a spreadsheet would run as a
/// formula made harmless by a leading apostrophe, except a cell that is wholly a number (<c>-238,00</c> stays a number). Reading takes exactly that
/// apostrophe away again, so a file that was exported is imported as it was.
/// </summary>
public static class Csv
{
    /// <summary>The characters a spreadsheet takes as the start of a formula.</summary>
    private static readonly char[] FormulaStarts = ['=', '+', '-', '@', '\t', '\r'];

    /// <summary>Windows-1252 between 0x80 and 0x9F (the rest is Latin-1); unassigned bytes stay as they are.</summary>
    private static readonly char[] Windows1252High =
    [
        '\u20AC', '\u0081', '\u201A', '\u0192', '\u201E', '\u2026', '\u2020', '\u2021', '\u02C6', '\u2030', '\u0160', '\u2039', '\u0152', '\u008D', '\u017D', '\u008F',
        '\u0090', '\u2018', '\u2019', '\u201C', '\u201D', '\u2022', '\u2013', '\u2014', '\u02DC', '\u2122', '\u0161', '\u203A', '\u0153', '\u009D', '\u017E', '\u0178',
    ];

    /// <summary>Reads <paramref name="bytes"/> as a table.</summary>
    public static CsvTable Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return Parse(Decode(bytes));
    }

    /// <summary>Reads <paramref name="text"/> as a table.</summary>
    public static CsvTable Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var firstLine = text.Split('\n', 2)[0];
        var separator = new[] { ';', ',', '\t' }.OrderByDescending(c => firstLine.Count(x => x == c)).First();
        var records = Records(text, separator);
        if (records.Count == 0)
        {
            return new CsvTable([], [], separator);
        }

        var headers = records[0].Cells.Select(h => h.Trim()).ToArray();
        var rows = records.Skip(1)
            .Where(r => r.Cells.Any(c => !string.IsNullOrWhiteSpace(c)))
            .Select(r => new CsvRow(r.Line, Fit([.. r.Cells.Select(Plain)], headers.Length)))
            .ToList();
        return new CsvTable(headers, rows, separator);
    }

    /// <summary>A file of <paramref name="columns"/> and <paramref name="rows"/>: semicolon, CRLF, UTF-8 with BOM, every cell through <see cref="Cell"/>.</summary>
    public static byte[] Write(IReadOnlyList<string> columns, IEnumerable<IReadOnlyList<string?>> rows)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        var sb = new StringBuilder();
        sb.Append(string.Join(';', columns.Select(Cell))).Append("\r\n");
        foreach (var row in rows)
        {
            sb.Append(string.Join(';', row.Select(Cell))).Append("\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    /// <summary>
    /// A cell as it goes into the file: with a leading apostrophe when a spreadsheet would run it as a formula (it starts with <c>=</c>, <c>+</c>,
    /// <c>-</c>, <c>@</c>, a tab or a carriage return) and is not wholly a number; in quotes when it holds a semicolon, a quote or a line break.
    /// </summary>
    public static string Cell(string? value)
    {
        value ??= string.Empty;
        if (IsFormula(value))
        {
            value = "'" + value;
        }

        return value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    /// <summary>The value of a cell of a file: without the apostrophe <see cref="Cell"/> put before it.</summary>
    private static string Plain(string cell) => cell is ['\'', ..] && IsFormula(cell[1..]) ? cell[1..] : cell;

    private static bool IsFormula(string value) => value.Length > 0 && Array.IndexOf(FormulaStarts, value[0]) >= 0 && !IsNumber(value);

    /// <summary>
    /// Whether <paramref name="value"/> is wholly a number a spreadsheet reads as one: a sign, digits with <c>.</c> or <c>,</c> between them
    /// (<c>-238,00</c>, <c>+1.234,56</c>, <c>-0.5</c>); nothing else, not even a space.
    /// </summary>
    public static bool IsNumber(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var i = value[0] is '+' or '-' ? 1 : 0;
        if (i >= value.Length || !char.IsAsciiDigit(value[i]) || !char.IsAsciiDigit(value[^1]))
        {
            return false;
        }

        for (; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsAsciiDigit(c))
            {
                continue;
            }

            // a separator stands between two digits
            if (c is not ('.' or ',') || !char.IsAsciiDigit(value[i - 1]) || !char.IsAsciiDigit(value[i + 1]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The text of <paramref name="bytes"/>: UTF-16 when it starts with its BOM, UTF-8 (with or without BOM) when it is valid UTF-8, else
    /// Windows-1252.
    /// </summary>
    public static string Decode(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes is [0xFF, 0xFE, ..])
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes is [0xFE, 0xFF, ..])
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        try
        {
            var start = bytes is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0;
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes, start, bytes.Length - start);
        }
        catch (DecoderFallbackException)
        {
            return Windows1252(bytes);
        }
    }

    private static string Windows1252(byte[] bytes)
    {
        var chars = new char[bytes.Length];
        for (var i = 0; i < bytes.Length; i++)
        {
            var b = bytes[i];
            chars[i] = b is >= 0x80 and <= 0x9F ? Windows1252High[b - 0x80] : (char)b;
        }

        return new string(chars);
    }

    private static string[] Fit(IReadOnlyList<string> cells, int count)
    {
        var fitted = new string[count];
        for (var i = 0; i < count; i++)
        {
            fitted[i] = i < cells.Count ? cells[i] : string.Empty;
        }

        return fitted;
    }

    private static List<CsvRow> Records(string text, char separator)
    {
        var records = new List<CsvRow>();
        var fields = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        var line = 1;
        var start = 1;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    if (c == '\n')
                    {
                        line++;
                    }

                    cell.Append(c);
                }
            }
            else if (c == '"' && cell.Length == 0)
            {
                quoted = true;
            }
            else if (c == separator)
            {
                fields.Add(cell.ToString());
                cell.Clear();
            }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                fields.Add(cell.ToString());
                cell.Clear();
                records.Add(new CsvRow(start, [.. fields]));
                fields.Clear();
                line++;
                start = line;
            }
            else
            {
                cell.Append(c);
            }
        }

        if (cell.Length > 0 || fields.Count > 0)
        {
            fields.Add(cell.ToString());
            records.Add(new CsvRow(start, [.. fields]));
        }

        return records;
    }
}
