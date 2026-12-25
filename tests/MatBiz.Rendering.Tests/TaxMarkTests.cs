namespace MatBiz.Rendering.Tests;

/// <summary>Positions on which no tax may be stated (margin scheme, E-01): a mark instead of a rate, and no figure the tax could be worked out from.</summary>
public sealed class TaxMarkTests
{
    private const string Mark = "\u00a7 25a";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Beside_taxed_positions_the_mark_stands_in_the_column_of_the_rates(bool gross)
    {
        var text = Render(
            [Marked("Thorens TD 160", 449m), Samples.Item(2, "Versand", 1, gross ? 11.90m : 10m)],
            new PrintTotals { LinesTotal = gross ? 460.90m : 459m, Net = 459m, Tax = 1.90m, Gross = 460.90m, HasUnstatedTax = true, TaxLines = [new(null, 19m, 10m, 1.90m)] },
            gross);

        Assert.Contains(Mark, text, StringComparison.Ordinal);
        Assert.Contains("460,90", text, StringComparison.Ordinal);
        Assert.Contains("1,90", text, StringComparison.Ordinal);
        Assert.Contains("10,00", text, StringComparison.Ordinal);
        Assert.DoesNotContain("0 %", text.Replace("19 %", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);

        // no net amount: 459.00 would be no net amount at all
        Assert.DoesNotContain(PrintLabels.For("de").NetTotal, text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Alone_the_mark_stands_under_the_position_and_no_tax_is_named(bool gross)
    {
        var text = Render(
            [Marked("Thorens TD 160", 449m), Marked("Dual 1219", 189m) with { Position = 2 }],
            new PrintTotals { LinesTotal = 638m, Net = 638m, Gross = 638m, HasUnstatedTax = true },
            gross);

        Assert.Equal(2, text.Split(Mark).Length - 1);
        Assert.Contains("638,00", text, StringComparison.Ordinal);
        Assert.DoesNotContain(PrintLabels.For("de").NetTotal, text, StringComparison.Ordinal);
        Assert.DoesNotContain(PrintLabels.For("de").Vat + " ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("0 %", text, StringComparison.Ordinal);
    }

    private static PrintLine Marked(string name, decimal price) => Samples.Item(1, name, 1, price, tax: 0m) with { TaxMark = Mark };

    private static string Render(PrintLine[] lines, PrintTotals totals, bool gross) => Samples.Text(DocumentPdf.Render(Samples.Invoice(lines, totals) with { PricesGross = gross }, Samples.Stationery()));
}
