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
    public void A_paper_names_its_positions_and_the_numbers_of_the_items_as_it_is_told()
    {
        var doc = Samples.Invoice();
        doc = doc with { Lines = [.. doc.Lines.Select(l => l with { ItemNumber = "WEB-1" })] };
        var text = Samples.Text(DocumentPdf.Render(doc, Samples.Stationery()));
        Assert.Contains("Leistung", text, StringComparison.Ordinal);
        Assert.DoesNotContain("WEB-1", text, StringComparison.Ordinal);
        text = Samples.Text(DocumentPdf.Render(doc with { LinesTitle = "Artikel", ShowItemNumbers = true }, Samples.Stationery()));
        Assert.Contains("Artikel", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Leistung", text, StringComparison.Ordinal);
        Assert.Contains("WEB-1", text, StringComparison.Ordinal);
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
    public void One_page_alone_is_the_page_of_the_whole_document()
    {
        var lines = Enumerable.Range(1, 90).Select(i => Samples.Item(i, $"Position {i}", 1m, 10m)).ToList();
        var doc = Samples.Invoice(lines);
        var all = DocumentPdf.RenderImages(doc, Samples.Stationery(), 72);
        Assert.True(all.Count >= 3, $"{all.Count} pages");

        for (var page = 1; page <= all.Count; page++)
        {
            var image = DocumentPdf.RenderPage(doc, Samples.Stationery(), page, 72);
            Assert.Equal(all.Count, image.Pages);
            Samples.SamePicture(all[page - 1], image.Png);
        }

        // the comparison sees another page (90 positions that differ in their number only)
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => Samples.SamePicture(all[0], all[1]));

        // no such page: no image, but how many there are
        Assert.Equal(new PageImage(null, all.Count), DocumentPdf.RenderPage(doc, Samples.Stationery(), all.Count + 1, 72));
        Assert.Equal(new PageImage(null, all.Count), DocumentPdf.RenderPage(doc, Samples.Stationery(), 0, 72));
    }

    [Fact]
    public void The_first_pages_come_in_one_drawing_with_how_many_there_are()
    {
        var doc = Samples.Invoice([.. Enumerable.Range(1, 90).Select(i => Samples.Item(i, $"Position {i}", 1m, 10m))]);
        var all = DocumentPdf.RenderImages(doc, Samples.Stationery(), 72);
        Assert.True(all.Count >= 3, $"{all.Count} pages");
        foreach (var most in new[] { 1, 2, all.Count, all.Count + 5 })
        {
            var first = DocumentPdf.RenderPages(doc, Samples.Stationery(), most, 72);
            Assert.Equal((Math.Min(most, all.Count), all.Count), (first.Png.Count, first.Pages));
            Assert.All(first.Png.Zip(all), p => Samples.SamePicture(p.Second, p.First));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentPdf.RenderPages(doc, Samples.Stationery(), 0, 72));
    }

    [Fact]
    public void Drawing_a_page_ends_with_the_request()
    {
        using var gone = new CancellationTokenSource();
        gone.Cancel();
        Assert.Throws<OperationCanceledException>(() => DocumentPdf.RenderPage(Samples.Invoice(), Samples.Stationery(), 1, 72, gone.Token));
        Assert.Throws<OperationCanceledException>(() => DocumentPdf.RenderPages(Samples.Invoice(), Samples.Stationery(), 1, 72, gone.Token));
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

    [Fact]
    public void A_long_fact_and_a_long_signature_wrap()
    {
        var word = new string('W', 60);
        var doc = Samples.Invoice() with
        {
            Facts =
            [
                new PrintFact("Rechnungsnummer", "wird beim Ausstellen vergeben"),
                new PrintFact("Ihre Referenz", "Bestellung 4711 vom 12.11.2026, Abteilung Einkauf Nord, Herr Müller"),
                new PrintFact("Lange Bezeichnung eines eigenen Felds", string.Join(' ', Enumerable.Repeat("Projekt Neubau", 14))),
                new PrintFact("Leitweg-ID", new string('W', 200)),
                new PrintFact("Notiz", string.Join(' ', Enumerable.Repeat("ein langer Text", 400))),
            ],
            Totals = new PrintTotals { LinesTotal = -9_999_999_999_999_999.99m, Net = -9_999_999_999_999_999.99m, Gross = -9_999_999_999_999_999.99m },
            Currency = "CHF",
        };
        foreach (var design in DocumentDesigns.All)
        {
            var text = Samples.Text(DocumentPdf.Render(doc, Samples.Stationery(design: design) with { Signature = word }));
            Assert.Contains("Bestellung", text, StringComparison.Ordinal);
            Assert.Contains("Müller", text, StringComparison.Ordinal);
            Assert.Contains("Mit freundlichen", text, StringComparison.Ordinal);
            Assert.Contains("Seite 2", text, StringComparison.Ordinal);
        }

        // what a draft shows for its number stays on one line
        Assert.Contains("wird beim Ausstellen vergeben", Samples.Text(DocumentPdf.Render(doc with { Facts = [doc.Facts[0]] }, Samples.Stationery())), StringComparison.Ordinal);
    }

    [Fact]
    public void Papers_drawn_at_the_same_moment_keep_their_text()
    {
        var doc = Samples.Invoice();
        var paper = Samples.Stationery() with { Signature = "Danke!" };
        var alone = Samples.Text(DocumentPdf.Render(doc, paper));
        var pdfs = new byte[240][];
        Parallel.For(0, pdfs.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
        {
            pdfs[i] = DocumentPdf.Render(doc, paper);
            if (i % 8 == 0)
            {
                // the preview of somebody else in between
                Assert.NotEmpty(DocumentPdf.RenderImages(doc, paper, 48));
            }
        });

        Assert.All(pdfs, pdf => Assert.Equal(alone, Samples.Text(pdf)));
    }

    [Fact]
    public void A_unit_price_keeps_its_four_places()
    {
        var doc = Samples.Invoice([Samples.Item(1, "Schraube", 1000, 0.0045m), Samples.Item(2, "Druck", 1000, 0.035m), Samples.Item(3, "Webdesign", 1, 1200m)]);
        var text = Samples.Text(DocumentPdf.Render(doc, Samples.Stationery()));
        Assert.Contains("0,0045 €", text, StringComparison.Ordinal);
        Assert.Contains("4,50 €", text, StringComparison.Ordinal);
        Assert.Contains("0,035 €", text, StringComparison.Ordinal);
        Assert.Contains("35,00 €", text, StringComparison.Ordinal);
        Assert.Contains("1.200,00 €", text, StringComparison.Ordinal);
        Assert.DoesNotContain(" 0,00 €", text, StringComparison.Ordinal);
        Assert.Contains("0.0045 €", Samples.Text(DocumentPdf.Render(doc with { Language = "en-GB" }, Samples.Stationery())), StringComparison.Ordinal);
    }

    /// <summary>Files a check by the first bytes takes for a logo: a PNG without a picture, an SVG that is not well-formed, a web page, SVGs without a size.</summary>
    public static TheoryData<string, bool> BrokenLogos() => new()
    {
        { "\u0089PNG\r\n\u001a\n and then nothing a picture is made of", false },
        { "<svg xmlns=\"http://www.w3.org/2000/svg\"><rect></svg>", true },
        { "<!doctype html><html><body><svg viewBox=\"0 0 3 1\"><rect width=\"1\" height=\"1\"/></svg></body></html>", true },
        { "<svg xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"10\" height=\"10\"/></svg>", true },
        { "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"0\" height=\"0\" viewBox=\"0 0 0 0\"><rect width=\"10\" height=\"10\"/></svg>", true },
    };

    [Theory]
    [MemberData(nameof(BrokenLogos))]
    public void A_logo_that_cannot_be_drawn_leaves_the_name_as_the_head(string content, bool isSvg)
    {
        var logo = new LogoImage(isSvg ? System.Text.Encoding.UTF8.GetBytes(content) : System.Text.Encoding.Latin1.GetBytes(content), isSvg);
        var pdf = DocumentPdf.Render(Samples.Invoice(), Samples.Stationery(logo: logo));
        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        var head = string.Concat(document.GetPage(1).Letters.Where(l => l.PointSize is > 21 and < 23).Select(l => l.Value));
        Assert.Equal("Nordlicht Design", head);

        // and everything under it is there
        Assert.Contains("Gesamtbetrag", Samples.Text(pdf), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 300 100\"><rect width=\"100\" height=\"50\"/></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"60mm\" height=\"20mm\"><rect width=\"100\" height=\"50\"/></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100%\" viewBox=\"0,0,300,100\"><rect width=\"100\" height=\"50\"/></svg>")]
    [InlineData("\uFEFF\n<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd\">\n<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 300 100\"><rect width=\"100\" height=\"50\"/></svg>")]
    public void A_logo_that_can_be_drawn_is_the_head(string svg)
    {
        var text = Samples.Text(DocumentPdf.Render(Samples.Invoice(), Samples.Stationery(logo: new LogoImage(System.Text.Encoding.UTF8.GetBytes(svg), true)) with { FooterColumns = [] }));
        Assert.DoesNotContain("Nordlicht Design Erika", text, StringComparison.Ordinal);
        Assert.Contains("Gesamtbetrag", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_largest_footer_the_stationery_takes_can_be_drawn()
    {
        var column = Enumerable.Range(0, 12).Select(_ => new string('m', 82)).ToList();
        var text = Samples.Text(DocumentPdf.Render(Samples.Invoice(), Samples.Stationery() with { FooterColumns = [column, column, column, column] }));
        Assert.Contains("Gesamtbetrag", text, StringComparison.Ordinal);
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
