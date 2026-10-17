using System.Text;
using MatBiz.Modules.Crm.Services;
using MatBiz.Modules.Transfer.Services;
using MatBiz.Sdk.Contracts;

namespace MatBiz.Tests.Platform;

public sealed class CsvTests
{
    [Fact]
    public void A_spreadsheet_file_with_semicolons_quotes_and_line_breaks_is_read()
    {
        var text = "﻿Name;Ort;Bemerkung\r\n\"Müller; Söhne\";Köln;\"zwei\r\nZeilen\"\r\nSchmidt;Bonn\r\n;;\r\n";
        var table = Csv.Read(Encoding.UTF8.GetBytes(text));
        Assert.Equal(';', table.Separator);
        Assert.Equal(["Name", "Ort", "Bemerkung"], table.Headers);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal("Müller; Söhne", table.Rows[0][0]);
        Assert.Equal("zwei\r\nZeilen".Replace("\r", "", StringComparison.Ordinal), table.Rows[0][2].Replace("\r", "", StringComparison.Ordinal));
        Assert.Equal(["Schmidt", "Bonn", ""], table.Rows[1]);
    }

    [Fact]
    public void Commas_and_windows_1252_are_understood()
    {
        var bytes = Encoding.Latin1.GetBytes("Name,Straße\nGrün AG,\"Hauptstr. 1, Hinterhaus\"\n");
        var table = Csv.Read(bytes);
        Assert.Equal(',', table.Separator);
        Assert.Equal("Straße", table.Headers[1]);
        Assert.Equal("Grün AG", table.Rows[0][0]);
        Assert.Equal("Hauptstr. 1, Hinterhaus", table.Rows[0][1]);
    }

    [Fact]
    public void Written_cells_cannot_become_formulas()
    {
        var csv = Encoding.UTF8.GetString(Csv.Write(["A", "B"], [["=SUMME(1)", "a;b"]]));
        Assert.Contains("'=SUMME(1);\"a;b\"", csv);
    }

    [Theory]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("1234.56", 1234.56)]
    [InlineData("12,5 €", 12.5)]
    [InlineData("19%", 19)]
    [InlineData("1,234.5", 1234.5)]
    public void Numbers_are_read_in_german_and_international_writing(string text, double expected)
    {
        Assert.True(ImportValue.TryDecimal(text, out var value));
        Assert.Equal((decimal)expected, value);
    }

    [Fact]
    public void Columns_are_matched_by_name_label_or_alias()
    {
        var target = new CustomerImport(null!);
        var map = TransferService.AutoMap(target, ["Firma", "E-Mail-Adresse", "PLZ", "Unbekannt", "Stadt"]);
        Assert.Equal(0, map["name"]);
        Assert.Equal(1, map["email"]);
        Assert.Equal(2, map["postalCode"]);
        Assert.Equal(4, map["city"]);
        Assert.False(map.ContainsKey("phone"));
    }
}
