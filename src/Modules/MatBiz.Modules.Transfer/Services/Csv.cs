using System.Text;

namespace MatBiz.Modules.Transfer.Services;

/// <summary>A table read from a CSV file: the headers and the rows (each as long as the headers).</summary>
public sealed record CsvTable(IReadOnlyList<string> Headers, IReadOnlyList<string[]> Rows, char Separator);

/// <summary>
/// CSV as spreadsheets write it: separator ; , or tab (found in the first line), quotes with doubled quotes inside, line breaks inside quotes,
/// UTF-8 with or without BOM (Windows-1252 when the file is not UTF-8). Writing: semicolon, UTF-8 with BOM, cells that a spreadsheet would run as a
/// formula (= + - @) made harmless.
/// </summary>
public static class Csv
{
    public static CsvTable Read(byte[] bytes)
    {
        var text = Decode(bytes);
        var firstLine = text.Split('\n', 2)[0];
        var separator = new[] { ';', ',', '\t' }.OrderByDescending(c => firstLine.Count(x => x == c)).First();
        var records = Parse(text, separator);
        if (records.Count == 0)
        {
            return new CsvTable([], [], separator);
        }

        var headers = records[0].Select(h => h.Trim()).ToArray();
        var rows = records.Skip(1)
            .Where(r => r.Any(c => !string.IsNullOrWhiteSpace(c)))
            .Select(r => r.Length >= headers.Length ? r[..headers.Length] : [.. r, .. new string[headers.Length - r.Length].Select(_ => string.Empty)])
            .ToList();
        return new CsvTable(headers, rows, separator);
    }

    public static byte[] Write(IReadOnlyList<string> columns, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', columns.Select(Cell)));
        foreach (var row in rows)
        {
            sb.AppendLine(string.Join(';', row.Select(Cell)));
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    public static string Cell(string? value)
    {
        value ??= string.Empty;
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@')
        {
            value = "'" + value;
        }

        return value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    private static string Decode(byte[] bytes)
    {
        try
        {
            var text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
            return text.TrimStart('﻿');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    private static List<string[]> Parse(string text, char separator)
    {
        var records = new List<string[]>();
        var fields = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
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
                records.Add([.. fields]);
                fields.Clear();
            }
            else
            {
                cell.Append(c);
            }
        }

        if (cell.Length > 0 || fields.Count > 0)
        {
            fields.Add(cell.ToString());
            records.Add([.. fields]);
        }

        return records;
    }
}
