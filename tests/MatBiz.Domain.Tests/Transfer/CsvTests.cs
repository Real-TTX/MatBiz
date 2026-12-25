using System.Text;
using MatBiz.Domain.Transfer;

namespace MatBiz.Domain.Tests.Transfer;

/// <summary>CSV, values and the matching of columns (port of generation 2's <c>CsvTests</c>).</summary>
public sealed class CsvTests
{
    [Fact]
    public void A_spreadsheet_file_with_semicolons_quotes_and_line_breaks_is_read()
    {
        var text = "\uFEFFName;Ort;Bemerkung\r\n\"M\u00fcller; S\u00f6hne\";K\u00f6ln;\"zwei\r\nZeilen\"\r\nSchmidt;Bonn\r\n;;\r\nMeier;\"Sagt \"\"hallo\"\"\";x;zu viel\r\n";
        var table = Csv.Read(Encoding.UTF8.GetBytes(text));
        Assert.Equal(';', table.Separator);
        Assert.Equal(["Name", "Ort", "Bemerkung"], table.Headers);
        Assert.Equal(3, table.Rows.Count);
        Assert.Equal("M\u00fcller; S\u00f6hne", table.Rows[0][0]);
        Assert.Equal("zwei\nZeilen", table.Rows[0][2].Replace("\r", string.Empty, StringComparison.Ordinal));
        Assert.Equal(["Schmidt", "Bonn", string.Empty], table.Rows[1].Cells);
        Assert.Equal(["Meier", "Sagt \"hallo\"", "x"], table.Rows[2].Cells);

        // the line of the file each row starts on: the header is line 1, the cell with a line break takes two lines, the empty row is left out
        Assert.Equal([2, 4, 6], table.Rows.Select(r => r.Line));
    }

    [Fact]
    public void Commas_and_windows_1252_are_understood()
    {
        // what German Excel writes as "CSV (Trennzeichen-getrennt)": Windows-1252, here with a comma; the euro sign is 0x80
        byte[] bytes = [.. Encoding.Latin1.GetBytes("Name,Stra\u00dfe,Preis\nGr\u00fcn AG,\"Hauptstr. 1, Hinterhaus\",12 "), 0x80, (byte)'\n'];
        var table = Csv.Read(bytes);
        Assert.Equal(',', table.Separator);
        Assert.Equal("Stra\u00dfe", table.Headers[1]);
        Assert.Equal("Gr\u00fcn AG", table.Rows[0][0]);
        Assert.Equal("Hauptstr. 1, Hinterhaus", table.Rows[0][1]);
        Assert.Equal("12 \u20AC", table.Rows[0][2]);

        // tabs and UTF-16 with BOM (Excel's "Unicode-Text")
        var unicode = Csv.Read([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("A\tB\n\u00e4\t2\n")]);
        Assert.Equal('\t', unicode.Separator);
        Assert.Equal(["\u00e4", "2"], unicode.Rows[0].Cells);
    }

    [Fact]
    public void Written_cells_cannot_become_formulas()
    {
        var csv = Encoding.UTF8.GetString(Csv.Write(["A", "B", "C", "D"], [["=SUMME(1)", "a;b", "@cmd", "-2+3"]]));
        Assert.StartsWith("\uFEFF", csv, StringComparison.Ordinal);
        Assert.Contains("'=SUMME(1);\"a;b\";'@cmd;'-2+3\r\n", csv, StringComparison.Ordinal);
        Assert.Equal("\"zwei\nZeilen\"", Csv.Cell("zwei\nZeilen"));
        Assert.Equal("\"sagt \"\"ja\"\"\"", Csv.Cell("sagt \"ja\""));
    }

    [Fact]
    public void A_negative_number_is_written_as_a_number()
    {
        Assert.Equal("-238,00", Csv.Cell("-238,00"));
        Assert.Equal("-1.234,56", Csv.Cell("-1.234,56"));
        Assert.Equal("+5", Csv.Cell("+5"));
        Assert.Equal("-0.5", Csv.Cell("-0.5"));

        // not wholly a number: still made harmless
        Assert.Equal("'-1,", Csv.Cell("-1,"));
        Assert.Equal("'-1 2", Csv.Cell("-1 2"));
        Assert.Equal("'+49 30 1234", Csv.Cell("+49 30 1234"));
        Assert.Equal("'-", Csv.Cell("-"));

        var back = Csv.Read(Csv.Write(["Betrag"], [["-238,00"]]));
        Assert.Equal("-238,00", back.Rows[0][0]);
    }

    [Fact]
    public void What_was_written_is_read_as_it_was()
    {
        string[] texts = ["-A123", "+49 30 1234", "=x", "- Haube; verkratzt", "@cmd", "\tTab", "-238,00", "'n Abend", "'", "'238"];
        var back = Csv.Read(Csv.Write(["Text", "Ende"], texts.Select(t => (IReadOnlyList<string?>)[t, "x"])));
        Assert.Equal(texts, back.Rows.Select(r => r[0]));

        // a second time adds nothing either
        Assert.Equal(texts, Csv.Read(Csv.Write(back.Headers, back.Rows.Select(r => (IReadOnlyList<string?>)[.. r.Cells]))).Rows.Select(r => r[0]));
    }

    [Theory]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("1234.56", 1234.56)]
    [InlineData("12,5 \u20AC", 12.5)]
    [InlineData("19%", 19)]
    [InlineData("1,234.5", 1234.5)]
    [InlineData("-238,00", -238)]
    [InlineData("EUR 7", 7)]
    public void Numbers_are_read_in_german_and_international_writing(string text, double expected)
    {
        Assert.True(ImportValue.TryDecimal(text, out var value));
        Assert.Equal((decimal)expected, value);
    }

    [Fact]
    public void Other_values_are_read_as_a_spreadsheet_writes_them()
    {
        Assert.True(ImportValue.TryDecimal("  ", out var none));
        Assert.Null(none);
        Assert.False(ImportValue.TryDecimal("zwei", out _));
        Assert.True(ImportValue.TryInt("42", out var n));
        Assert.Equal(42, n);
        Assert.False(ImportValue.TryInt("4,2", out _));
        Assert.True(ImportValue.TryBool("Ja", out var yes));
        Assert.True(yes);
        Assert.True(ImportValue.TryBool("x", out var x));
        Assert.True(x);
        Assert.True(ImportValue.TryBool("falsch", out var no));
        Assert.False(no);
        Assert.False(ImportValue.TryBool("vielleicht", out _));
        Assert.True(ImportValue.TryEnum<DayOfWeek>("montag", d => d == DayOfWeek.Monday ? ["Montag"] : [], out var day));
        Assert.Equal(DayOfWeek.Monday, day);
        Assert.True(ImportValue.TryEnum<DayOfWeek>("FRIDAY", _ => [], out var friday));
        Assert.Equal(DayOfWeek.Friday, friday);
        Assert.False(ImportValue.TryEnum<DayOfWeek>("Feiertag", _ => [], out _));
        Assert.Equal(["a", "b", "c"], ImportValue.List("a, b;c|"));
        Assert.Equal("Wert", ImportValue.Text(new Dictionary<string, string?> { ["f"] = " Wert " }, "f"));
        Assert.Null(ImportValue.Text(new Dictionary<string, string?> { ["f"] = " " }, "f"));
    }

    [Fact]
    public void Columns_are_matched_by_name_label_or_alias()
    {
        ColumnField[] fields =
        [
            new("name", ["Firma", "Company", "Name"]),
            new("email", ["E-Mail", "E-Mail-Adresse", "Mail"]),
            new("postalCode", ["PLZ", "Postleitzahl", "Postal code"]),
            new("city", ["Ort", "City", "Stadt"]),
            new("phone", ["Telefon", "Phone"]),
        ];
        var map = ColumnMatch.AutoMap(fields, ["firma", "E-Mail-Adresse", "Postal Code", "Unbekannt", "Stadt", "postalcode"]);
        Assert.Equal(0, map["name"]);
        Assert.Equal(1, map["email"]);
        Assert.Equal(2, map["postalCode"]);
        Assert.Equal(4, map["city"]);
        Assert.False(map.ContainsKey("phone"));

        // one column goes to one field only; an empty header matches nothing
        var twice = ColumnMatch.AutoMap([new("a", ["X"]), new("b", ["X"]), new("c", [string.Empty])], ["x", string.Empty]);
        Assert.Equal(0, twice["a"]);
        Assert.False(twice.ContainsKey("b"));
        Assert.False(twice.ContainsKey("c"));
    }
}
