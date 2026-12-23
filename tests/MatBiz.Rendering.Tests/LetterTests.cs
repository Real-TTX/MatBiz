using UglyToad.PdfPig;

namespace MatBiz.Rendering.Tests;

/// <summary>A letter that is no document (V-10, the dunning letter): the frame, the window and the design of every document, its own text, table and sums.</summary>
public sealed class LetterTests
{
    static LetterTests() => RenderingSetup.Configure();

    [Fact]
    public void A_letter_says_everything_it_was_given()
    {
        var text = Samples.Text(LetterPdf.Render(Letter(), Samples.Stationery()));
        foreach (var part in new[] { "Zahlungserinnerung", "MA-2026-0007", "Hotel Seeblick GmbH", "78462 Konstanz", "Alltag entgangen", "RE-2026-0431", "18.10.2026", "3.867,50", "Mahngeb\u00fchr", "3.872,50", "31.10.2026" })
        {
            Assert.Contains(part, text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(DocumentDesigns.Classic)]
    [InlineData(DocumentDesigns.Lines)]
    public void The_address_stands_in_the_window_of_the_envelope(string design)
    {
        using var document = PdfDocument.Open(LetterPdf.Render(Letter(), Samples.Stationery(design: design)));
        var page = document.GetPage(1);
        var city = page.GetWords().First(w => w.Text.Contains("Konstanz", StringComparison.Ordinal));
        Assert.InRange((page.Height - city.BoundingBox.Bottom) / Samples.Mm, 50, 90);
        Assert.InRange(city.BoundingBox.Left / Samples.Mm, 19.5, 105);
    }

    [Fact]
    public void Many_invoices_go_on_over_the_pages_with_the_headings_again()
    {
        var rows = Enumerable.Range(1, 90).Select(i => (IReadOnlyList<string>)[$"RE-2026-{i:0000}", "01.09.2026", "15.09.2026", "100,00 \u20ac"]).ToList();
        using var document = PdfDocument.Open(LetterPdf.Render(Letter() with { Rows = rows }, Samples.Stationery()));
        Assert.True(document.NumberOfPages > 1);
        var pages = document.GetPages().Select(p => string.Join(' ', p.GetWords().Select(w => w.Text))).ToList();
        Assert.All(rows, r => Assert.Single(pages, p => p.Contains(r[0], StringComparison.Ordinal)));
        Assert.Contains("F\u00e4llig", pages[1], StringComparison.Ordinal);
        Assert.Contains("3.872,50", pages[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void A_letter_does_not_say_thank_you()
    {
        var stationery = Samples.Stationery() with { Signature = "Danke!" };
        Assert.DoesNotContain("Danke!", Samples.Text(LetterPdf.Render(Letter(), stationery)), StringComparison.Ordinal);
        Assert.Contains("Danke!", Samples.Text(DocumentPdf.Render(Samples.Invoice(), stationery)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_letter_without_a_table_is_a_letter()
    {
        var text = Samples.Text(LetterPdf.Render(Letter() with { Columns = [], Rows = [], Sums = [] }, Samples.Stationery()));
        Assert.Contains("Alltag entgangen", text, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => LetterPdf.Render(Letter() with { Rows = [["nur einer"]] }, Samples.Stationery()));
    }

    [Fact]
    public void A_picture_of_a_letter_for_a_person_to_look_at()
    {
        foreach (var design in DocumentDesigns.All)
        {
            var pages = LetterPdf.RenderImages(Letter(), Samples.Stationery(design: design));
            Assert.Single(pages);
            Samples.KeepPicture("letter-" + design, pages[0]);
        }
    }

    private static PrintLetter Letter() => new()
    {
        Title = "Zahlungserinnerung",
        Number = "MA-2026-0007",
        Facts = [new PrintFact("Nummer", "MA-2026-0007"), new PrintFact("Datum", "24.10.2026"), new PrintFact("Kundennummer", "K-10023")],
        RecipientLines = ["Hotel Seeblick GmbH", "Seestra\u00dfe 14", "78462 Konstanz"],
        Text = "Guten Tag,\n\nsicher ist es Ihnen im Alltag entgangen: F\u00fcr die folgenden Rechnungen fehlt uns noch die Zahlung.",
        Columns = [new PrintLetterColumn("Rechnung", 1.6f), new PrintLetterColumn("Datum", 1.2f), new PrintLetterColumn("F\u00e4llig am", 1.2f), new PrintLetterColumn("Offen", 1.4f, Right: true)],
        Rows = [["RE-2026-0431", "04.10.2026", "18.10.2026", "3.867,50 \u20ac"]],
        Sums = [new PrintLetterSum("Offene Rechnungen", "3.867,50 \u20ac"), new PrintLetterSum("Mahngeb\u00fchr", "5,00 \u20ac"), new PrintLetterSum("Zu zahlen", "3.872,50 \u20ac", Strong: true)],
        ClosingText = "Bitte \u00fcberweisen Sie den Betrag bis zum 31.10.2026.",
    };
}
