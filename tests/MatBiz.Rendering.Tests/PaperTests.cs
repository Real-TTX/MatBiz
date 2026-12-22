namespace MatBiz.Rendering.Tests;

/// <summary>What the paper of MatBiz does beyond MatBill's: discounts, gross prices, delivery notes, notes of tax cases, notes under positions, fields to sign, both languages.</summary>
public sealed class PaperTests
{
    static PaperTests() => RenderingSetup.Configure();

    [Fact]
    public void The_discount_column_and_the_document_discount_appear_only_when_used()
    {
        var plain = Samples.Text(DocumentPdf.Render(Samples.Invoice(), Samples.Stationery()));
        Assert.DoesNotContain("Rabatt", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("Zwischensumme", plain, StringComparison.Ordinal);
        Assert.Contains("Nettobetrag", plain, StringComparison.Ordinal);

        // a discount at a position: the column, but no discount of the document
        var lineDiscount = Samples.Invoice(
            [Samples.Item(1, "Webdesign", 1, 1200m, discount: 10m), Samples.Item(2, "Beratung", 2, 150m)],
            new PrintTotals { LinesTotal = 1380m, Net = 1380m, Tax = 262.20m, Gross = 1642.20m, TaxLines = [new(null, 19m, 1380m, 262.20m)] });
        var withColumn = Samples.Text(DocumentPdf.Render(lineDiscount, Samples.Stationery()));
        Assert.Contains("Rabatt", withColumn, StringComparison.Ordinal);
        Assert.Contains("10 %", withColumn, StringComparison.Ordinal);
        Assert.DoesNotContain("Zwischensumme", withColumn, StringComparison.Ordinal);

        // a discount of the document: subtotal, discount with its percent, net amount; no column
        var documentDiscount = Samples.Invoice(totals: new PrintTotals
        {
            LinesTotal = 1500m, Discount = 75m, DiscountPercent = 5m, Net = 1425m, Tax = 270.75m, Gross = 1695.75m, TaxLines = [new(null, 19m, 1425m, 270.75m)],
        });
        var withDiscount = Samples.Text(DocumentPdf.Render(documentDiscount, Samples.Stationery()));
        Assert.Contains("Zwischensumme 1.500,00 €", withDiscount, StringComparison.Ordinal);
        Assert.Contains("Rabatt (5 %) -75,00 €", withDiscount, StringComparison.Ordinal);
        Assert.Contains("Nettobetrag 1.425,00 €", withDiscount, StringComparison.Ordinal);
        Assert.Contains("1.695,75 €", withDiscount, StringComparison.Ordinal);
    }

    [Fact]
    public void A_delivery_note_shows_no_prices()
    {
        var note = Samples.Invoice() with { Title = "Lieferschein", ShowPrices = false, Terms = null };
        var text = Samples.Text(DocumentPdf.Render(note, Samples.Stationery()));
        Assert.Contains("Lieferschein", text, StringComparison.Ordinal);
        Assert.Contains("Webdesign", text, StringComparison.Ordinal);
        Assert.Contains("Menge", text, StringComparison.Ordinal);
        Assert.DoesNotContain("€", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Einzelpreis", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Gesamtbetrag", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_notes_of_the_tax_cases_are_printed_once()
    {
        var doc = Samples.Invoice() with
        {
            TaxNotes = ["Steuerschuldnerschaft des Leistungsempfängers", "Steuerschuldnerschaft des Leistungsempfängers", "Steuerfreie Ausfuhrlieferung"],
        };
        var text = Samples.Text(DocumentPdf.Render(doc, Samples.Stationery()));
        Assert.Equal(1, Count(text, "Steuerschuldnerschaft"));
        Assert.Equal(1, Count(text, "Ausfuhrlieferung"));
    }

    [Fact]
    public void Every_label_exists_in_german_and_english()
    {
        var de = PrintLabels.For("de").All();
        var en = PrintLabels.For("en-GB").All();
        Assert.Equal(de.Keys.Order(StringComparer.Ordinal), en.Keys.Order(StringComparer.Ordinal));
        Assert.All(de, l => Assert.False(string.IsNullOrWhiteSpace(l.Value), "de: " + l.Key));
        Assert.All(en, l => Assert.False(string.IsNullOrWhiteSpace(l.Value), "en: " + l.Key));
        foreach (var key in de.Keys)
        {
            Assert.Equal(PrintTexts.PlaceholdersIn(de[key]).Order(StringComparer.Ordinal), PrintTexts.PlaceholdersIn(en[key]).Order(StringComparer.Ordinal));
        }

        Assert.Equal("Menge", PrintLabels.For("de-AT").Quantity);
        Assert.Equal("Total", PrintLabels.For("en").GrandTotal);
    }

    [Fact]
    public void Gross_prices_text_lines_notes_and_fields_to_sign_are_printed_in_the_language_of_the_document()
    {
        var doc = Samples.Invoice(
            [
                Samples.Item(1, "Webdesign", 1, 1200m) with { Notes = ["Serial no. A-17"] },
                new PrintLine { IsText = true, Name = "Second part" },
                Samples.Item(2, "Consulting", 2, 150m, tax: 7m),
            ],
            new PrintTotals
            {
                LinesTotal = 1500m, Net = 1288.85m, Tax = 211.15m, Gross = 1500m,
                TaxLines = [new(null, 19m, 1008.40m, 191.60m), new(null, 7m, 280.37m, 19.63m)],
                CashDiscount = new PrintCashDiscount(2m, new DateOnly(2026, 10, 27), 30m, 1470m),
            }) with
        {
            Language = "en-GB",
            Title = "Invoice",
            PricesGross = true,
            SignatureTitle = "Goods received",
            SignatureFields = ["Date", "Signature"],
        };
        var text = Samples.Text(DocumentPdf.Render(doc, Samples.Stationery()));
        Assert.Contains("Unit price (gross)", text, StringComparison.Ordinal);
        Assert.Contains("1,500.00 €", text, StringComparison.Ordinal);
        Assert.Contains("VAT included 19 % on 1,008.40 € 191.60 €", text, StringComparison.Ordinal);
        Assert.Contains("Serial no. A-17", text, StringComparison.Ordinal);
        Assert.Contains("Second part", text, StringComparison.Ordinal);
        Assert.Contains("27/10/2026", text, StringComparison.Ordinal);
        Assert.Contains("Goods received", text, StringComparison.Ordinal);
        Assert.Contains("Signature", text, StringComparison.Ordinal);
        Assert.Contains("Page 1 of 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_draft_carries_its_stamp_and_pdf_a_is_drawn_too()
    {
        var draft = Samples.Invoice() with { Stamp = PrintLabels.For("de").Draft };
        // the stamp stands rotated across the page: its large letters, in no reading order
        Assert.Equal("EFNRTUW", StampLetters(DocumentPdf.Render(draft, Samples.Stationery())));
        Assert.Equal(string.Empty, StampLetters(DocumentPdf.Render(Samples.Invoice(), Samples.Stationery())));
        Assert.NotEmpty(DocumentPdf.Render(Samples.Invoice(), Samples.Stationery(), pdfA: true));
        var small = DocumentPdf.RenderImages(Samples.Invoice(), Samples.Stationery(), 72).Single();
        var large = DocumentPdf.RenderImages(Samples.Invoice(), Samples.Stationery(), 150).Single();
        Assert.True(large.Length > small.Length);
    }

    /// <summary>The letters drawn larger than 40 pt, sorted.</summary>
    private static string StampLetters(byte[] pdf)
    {
        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        return string.Concat(document.GetPage(1).Letters.Where(l => l.PointSize > 40 && !string.IsNullOrWhiteSpace(l.Value)).Select(l => l.Value).Order(StringComparer.Ordinal));
    }

    private static int Count(string text, string word)
    {
        var count = 0;
        for (var i = text.IndexOf(word, StringComparison.Ordinal); i >= 0; i = text.IndexOf(word, i + word.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
