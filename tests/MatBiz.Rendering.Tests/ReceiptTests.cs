using UglyToad.PdfPig;

namespace MatBiz.Rendering.Tests;

/// <summary>A receipt of a till (E-10): one page as wide as the roll and as long as its text.</summary>
public sealed class ReceiptTests
{
    private static PrintReceipt Slip(string? notice = null) => new()
    {
        Header = ["Speicherstrasse 12", "20457 Hamburg"],
        Payments = [new PrintFact("Bar", "50,00"), new PrintFact("Rueckgeld", "12,30")],
        Notice = notice,
        Signature = ["Signatur 4711"],
        Footer = "Vielen Dank",
    };

    [Fact]
    public void It_is_one_page_as_wide_as_the_roll()
    {
        using var document = PdfDocument.Open(DocumentPdf.Render(Samples.Invoice() with { Receipt = Slip() }, Samples.Stationery()));
        var page = Assert.Single(document.GetPages());
        Assert.InRange(page.Width, 80 * Samples.Mm - 1, 80 * Samples.Mm + 1);
        var words = string.Join(' ', page.GetWords().Select(w => w.Text));
        foreach (var text in new[] { "Speicherstrasse 12", "Rueckgeld", "12,30", "Signatur 4711", "Vielen Dank" })
        {
            Assert.Contains(text, words, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Practice_is_said_at_both_ends()
    {
        using var document = PdfDocument.Open(DocumentPdf.Render(Samples.Invoice() with { Receipt = Slip("UEBUNGSBELEG") }, Samples.Stationery()));
        Assert.Equal(2, Assert.Single(document.GetPages()).GetWords().Count(w => w.Text.Contains("UEBUNGSBELEG", StringComparison.Ordinal)));
    }
}
