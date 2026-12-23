using Codecrete.SwissQRBill.Generator;
using StbImageSharp;
using UglyToad.PdfPig;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace MatBiz.Rendering.Tests;

/// <summary>
/// X-04: the Swiss payment part. The QR code is read back from the printed page (PNG at 200 dpi, ZXing) and checked twice: by the decoder of
/// SwissQRBill, which validates the text against the Swiss Implementation Guidelines QR-bill, and by the rules of those guidelines written out
/// here (header, address type S, amount, reference with its check digit, trailer).
/// </summary>
public sealed class SwissQrBillTests
{
    // The QR-IBAN and the address of the examples of the guidelines (SIX); the debtor is invented.
    private const string QrIban = "CH4431999123000889012";
    private const string Iban = "CH9300762011623852957";

    private static PrintSwissQrBill Bill(string account = QrIban, decimal? amount = 1949.75m) => new()
    {
        Account = account,
        Creditor = new QrBillAddress("Robert Schneider AG", "Rue du Lac", "1268", "2501", "Biel", "CH"),
        Amount = amount,
        Currency = "CHF",
        Debtor = new QrBillAddress("Pia-Maria Rutschmann-Schnyder", "Grosse Marktgasse 28", null, "9400", "Rorschach", "CH"),
        Reference = SwissQrBills.IsQrIban(account) ? SwissQrBills.QrReference("RE-2026-0042") : SwissQrBills.CreditorReference("RE-2026-0042"),
        Message = "RE-2026-0042",
    };

    private static PrintDocument Invoice(PrintSwissQrBill bill) => Samples.Invoice() with
    {
        Currency = "CHF",
        RecipientLines = ["Pia-Maria Rutschmann-Schnyder", "Grosse Marktgasse 28", "9400 Rorschach"],
        Totals = new PrintTotals
        {
            LinesTotal = 1803.66m,
            Net = 1803.66m,
            Tax = 146.10m,
            Gross = 1949.76m,
            Rounding = -0.01m,
            TaxLines = [new(null, 8.1m, 1803.66m, 146.10m)],
        },
        TaxName = "MWST",
        Terms = PrintLabels.For("de").TermsQrBill.Replace("{DueDate}", "03.11.2026", StringComparison.Ordinal),
        SwissQrBill = bill,
    };

    [Fact]
    public void The_printed_qr_code_passes_the_check_of_the_guidelines()
    {
        var images = DocumentPdf.RenderImages(Invoice(Bill()), Samples.Stationery(), dpi: 200);
        Samples.KeepPicture("x04-swiss-invoice-page1", images[0]);
        Samples.KeepPicture("x04-swiss-invoice-page2-qrbill", images[1]);

        Assert.Equal(2, images.Count);
        var text = Read(images[1]);

        // the validator of SwissQRBill: throws QRBillValidationException when the text breaks a rule of the guidelines
        var decoded = QRBill.DecodeQrCodeText(text);
        Assert.Equal((QrIban, 1949.75m, "CHF"), (decoded.Account, decoded.Amount, decoded.Currency));
        Assert.Equal(("Robert Schneider AG", "2501", "Biel"), (decoded.Creditor.Name, decoded.Creditor.PostalCode, decoded.Creditor.Town));
        Assert.Equal(Address.AddressType.Structured, decoded.Creditor.Type);
        Assert.Equal(Address.AddressType.Structured, decoded.Debtor.Type);
        Assert.Equal("RE-2026-0042", decoded.UnstructuredMessage);

        // the rules written out: SPC, version 0200, coding 1, the account, address type S, amount, currency, QRR with its check digit, EPD
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        Assert.Equal(["SPC", "0200", "1", QrIban, "S", "Robert Schneider AG", "Rue du Lac", "1268", "2501", "Biel", "CH"], lines[..11]);
        Assert.All(lines[11..18], l => Assert.Equal(string.Empty, l));
        Assert.Equal(["1949.75", "CHF", "S", "Pia-Maria Rutschmann-Schnyder", "Grosse Marktgasse 28", string.Empty, "9400", "Rorschach", "CH", "QRR"], lines[18..28]);
        var reference = lines[28];
        Assert.Matches("^[0-9]{27}$", reference);
        Assert.Equal(Mod10(reference[..26]), reference[26] - '0');
        Assert.EndsWith("20260042", reference[..26], StringComparison.Ordinal);
        Assert.Equal(["RE-2026-0042", "EPD"], lines[29..31]);
    }

    [Fact]
    public void The_payment_part_alone_is_the_last_page_of_the_whole_document()
    {
        // the preview draws one page (R-01): before the last one the payment part is not drawn, and it counts as a page
        var doc = Invoice(Bill()) with { Lines = [.. Enumerable.Range(1, 60).Select(i => Samples.Item(i, $"Position {i}", 1m, 10m))] };
        var all = DocumentPdf.RenderImages(doc, Samples.Stationery(), 72);
        Assert.True(all.Count >= 3, $"{all.Count} pages");
        for (var page = 1; page <= all.Count; page++)
        {
            var image = DocumentPdf.RenderPage(doc, Samples.Stationery(), page, 72);
            Assert.Equal(all.Count, image.Pages);
            Samples.SamePicture(all[page - 1], image.Png);
        }

        Assert.Equal(new PageImage(null, all.Count), DocumentPdf.RenderPage(doc, Samples.Stationery(), all.Count + 1, 72));
    }

    [Fact]
    public void An_iban_takes_a_creditor_reference()
    {
        var bill = Bill(Iban);
        Assert.Empty(SwissQrBills.Check(bill));
        Assert.False(SwissQrBills.IsQrIban(Iban));
        Assert.True(SwissQrBills.IsQrIban("CH44 3199 9123 0008 8901 2"));

        var text = Read(DocumentPdf.RenderImages(Invoice(bill), Samples.Stationery(), dpi: 200)[1]);

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        Assert.Equal("SCOR", lines[27]);
        Assert.Equal("RF", lines[28][..2]);
        Assert.Equal(SwissQrBills.CreditorReference("RE-2026-0042"), lines[28]);
        Assert.Equal(1, Mod97(lines[28][4..] + lines[28][..4]));
        _ = QRBill.DecodeQrCodeText(text);
    }

    [Fact]
    public void The_payment_part_carries_the_headings_and_the_rounded_amount()
    {
        using var pdf = PdfDocument.Open(DocumentPdf.Render(Invoice(Bill()), Samples.Stationery()));

        var first = string.Join(" ", pdf.GetPage(1).GetWords().Select(w => w.Text));
        Assert.Contains("Rundung -0,01 CHF", first, StringComparison.Ordinal);
        Assert.Contains("Gesamtbetrag 1.949,76 CHF", first, StringComparison.Ordinal);
        Assert.Contains("Zahlbetrag", first, StringComparison.Ordinal);
        Assert.Contains("1.949,75 CHF", first, StringComparison.Ordinal);
        Assert.Contains("MWST 8,1 %", first, StringComparison.Ordinal);

        var part = string.Join(" ", pdf.GetPage(2).GetWords().Select(w => w.Text));
        foreach (var heading in new[] { "Empfangsschein", "Zahlteil", "Konto / Zahlbar an", "Referenz", "Zusätzliche Informationen", "Zahlbar durch", "Währung", "Betrag", "Annahmestelle", "Vor der Einzahlung abzutrennen" })
        {
            Assert.Contains(heading, part, StringComparison.Ordinal);
        }

        Assert.Contains("CH44 3199 9123 0008 8901 2", part, StringComparison.Ordinal);
        Assert.Contains("1 949.75", part, StringComparison.Ordinal);

        // the payment part is 105 mm high at the bottom of the page: its title stands in the lowest 105 mm
        var title = pdf.GetPage(2).GetWords().First(w => w.Text == "Zahlteil");
        Assert.InRange(title.BoundingBox.Top, 90 * Samples.Mm, 105 * Samples.Mm);
    }

    [Fact]
    public void Receipt_and_payment_part_are_set_in_liberation_sans_and_nothing_else_is()
    {
        using var swiss = PdfDocument.Open(DocumentPdf.Render(Invoice(Bill()), Samples.Stationery()));
        var part = swiss.GetPage(2).Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value)).ToList();
        Assert.NotEmpty(part);
        Assert.All(part, l => Assert.Contains("LiberationSans", l.FontName ?? string.Empty, StringComparison.Ordinal));

        // titles and headings bold, values regular
        bool Bold(UglyToad.PdfPig.Content.Letter l) => (l.FontName ?? string.Empty).Contains("LiberationSans-Bold", StringComparison.Ordinal);
        Assert.All(Word(swiss, 2, "Zahlteil"), l => Assert.True(Bold(l), l.FontName));
        Assert.All(Word(swiss, 2, "Empfangsschein"), l => Assert.True(Bold(l), l.FontName));
        Assert.All(Word(swiss, 2, "Rorschach"), l => Assert.False(Bold(l), l.FontName));

        // the letter keeps Lato, and a German invoice has no Liberation Sans at all
        Assert.DoesNotContain(swiss.GetPage(1).Letters, l => (l.FontName ?? string.Empty).Contains("Liberation", StringComparison.Ordinal));
        var german = DocumentPdf.Render(Samples.Invoice(), Samples.Stationery());
        using var read = PdfDocument.Open(german);
        Assert.DoesNotContain(read.GetPages().SelectMany(p => p.Letters), l => (l.FontName ?? string.Empty).Contains("Liberation", StringComparison.Ordinal));
        Assert.DoesNotContain("Liberation", System.Text.Encoding.Latin1.GetString(german), StringComparison.Ordinal);
    }

    [Fact]
    public void A_zugferd_with_a_payment_part_stays_pdf_a_3_with_every_font_embedded()
    {
        var pdfA = DocumentPdf.Render(Invoice(Bill()), Samples.Stationery(), pdfA: true);

        // every font has its file in the PDF: Lato of the letter, Liberation Sans Regular and Bold of the payment part
        var raw = System.Text.Encoding.Latin1.GetString(pdfA);
        var descriptors = System.Text.RegularExpressions.Regex.Matches(raw, @"/Type\s*/FontDescriptor").Count;
        var files = System.Text.RegularExpressions.Regex.Matches(raw, @"/FontFile[23]?\s+\d+\s+\d+\s+R").Count;
        Assert.True(descriptors >= 3, $"{descriptors} font descriptors");
        Assert.Equal(descriptors, files);
        Assert.Contains("LiberationSans-Bold", raw, StringComparison.Ordinal);

        // the ZUGFeRD made of it goes to veraPDF in the CI (EInvoiceSamples.KeepPdf), the check of PDF/A-3b that counts
        var zugferd = MatBiz.Rendering.EInvoicing.EInvoiceWriter.Embed(pdfA, MatBiz.Rendering.EInvoicing.EInvoiceWriter.Xml(EInvoiceSamples.Standard(), MatBiz.Rendering.EInvoicing.EInvoiceProfile.ZugferdEn16931));
        EInvoiceSamples.KeepPdf("x04-zugferd-qrbill", zugferd);
        using var read = PdfDocument.Open(zugferd);
        Assert.Equal(2, read.NumberOfPages);
    }

    [Fact]
    public void The_longest_names_and_addresses_the_check_lets_through_still_fit()
    {
        // W is the widest letter; 70 for names and streets, 16 for house number and postal code, 35 for the town, 140 for the message
        var widest = new QrBillAddress(new string('W', 70), new string('W', 70), new string('9', 16), new string('9', 16), new string('W', 35), "CH");
        var bill = Bill() with { Creditor = widest, Debtor = widest, Message = new string('W', 140) };
        Assert.Empty(SwissQrBills.Check(bill));

        var images = DocumentPdf.RenderImages(Invoice(bill), Samples.Stationery(), dpi: 300);

        Assert.Equal(2, images.Count);
        Assert.Equal(new string('W', 70), QRBill.DecodeQrCodeText(Read(images[1])).Creditor.Name);
    }

    [Fact]
    public void The_long_addresses_of_real_customers_keep_the_receipt_on_its_page()
    {
        var bill = Bill() with
        {
            Creditor = new QrBillAddress("Genossenschaft Musikinstrumentenbau Z\u00fcrich-Oerlikon", "Industriestrasse West 12, Geb\u00e4ude 7, Postfach", null, "8050", "Z\u00fcrich", "CH"),
            Debtor = new QrBillAddress("Evangelisch-reformierte Kirchgemeinde Z\u00fcrich, Kirchenkreis sieben acht", "Universit\u00e4tsstrasse 104, Geb\u00e4ude B, 3. Stock", null, "8006", "Z\u00fcrich", "CH"),
        };
        Assert.Empty(SwissQrBills.Check(bill));

        var pdf = DocumentPdf.Render(Invoice(bill), Samples.Stationery());
        Samples.KeepPicture("x04-swiss-invoice-longest-page2-qrbill", DocumentPdf.RenderImages(Invoice(bill), Samples.Stationery(), dpi: 200)[1]);
        using var read = PdfDocument.Open(pdf);

        Assert.Equal(2, read.NumberOfPages);
        var words = read.GetPage(2).GetWords().Select(w => w.Text).ToList();
        Assert.Contains("Annahmestelle", words);
        Assert.Equal(2, words.Count(w => w == "Betrag"));
        Assert.All(read.GetPage(2).Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value)), l => Assert.True(l.PointSize >= 5.9, $"{l.Value} {l.PointSize}"));

        // the receipt dropped the streets, the payment part kept them
        Assert.Contains("Industriestrasse", words);
        var receipt = read.GetPage(2).GetWords().Where(w => w.BoundingBox.Left < 62 * Samples.Mm).Select(w => w.Text).ToList();
        Assert.DoesNotContain("Industriestrasse", receipt);
        Assert.Contains("Kirchgemeinde", receipt);
    }

    [Fact]
    public void Measured_lines_follow_the_widths_of_the_font()
    {
        // 52 mm at 8 pt hold about 33 letters "n" (556/1000 em), but only 19 letters "W" (944/1000 em)
        Assert.Equal(1, SwissQrBills.LineCount(new string('n', 33), 8, 52 * (float)Samples.Mm));
        Assert.Equal(2, SwissQrBills.LineCount(new string('n', 34), 8, 52 * (float)Samples.Mm));
        Assert.Equal(2, SwissQrBills.LineCount(new string('W', 20), 8, 52 * (float)Samples.Mm));
        Assert.Equal(2, SwissQrBills.LineCount("Evangelisch-reformierte Kirchgemeinde Z\u00fcrich, Kirchenkreis", 8, 52 * (float)Samples.Mm));
    }

    [Fact]
    public void A_bill_without_debtor_has_the_blank_fields_and_the_code_has_its_white_border()
    {
        using var pdf = PdfDocument.Open(DocumentPdf.Render(Invoice(Bill() with { Debtor = null }), Samples.Stationery()));
        var page = pdf.GetPage(2);

        // the heading of the blank field on the receipt and on the payment part
        var text = string.Join(" ", page.GetWords().Select(w => w.Text));
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(text, @"Zahlbar durch \(Name/Adresse\)").Count);

        // 5 mm of white below the code: its lower edge lies 105 - 5 - 5 - 46 mm above the bottom less the line of the title (11 pt x 1.1)
        var code = ((105 - 5 - 5 - 46) * Samples.Mm) - 12.1;
        var currency = page.GetWords().Where(w => w.Text == "W\u00e4hrung").OrderByDescending(w => w.BoundingBox.Left).First();
        Assert.True(currency.BoundingBox.Top <= code - (5 * Samples.Mm) + 0.5, $"{currency.BoundingBox.Top} vs {code - (5 * Samples.Mm)}");
    }

    [Fact]
    public void Swiss_paper_says_mwst_everywhere_and_included_for_gross_prices()
    {
        var gross = Invoice(Bill()) with
        {
            TaxName = "MWST",
            PricesGross = true,
            Lines = [Samples.Item(1, "Webdesign", 1, 1081m, tax: 8.1m), Samples.Item(2, "Brot", 2, 10.26m, tax: 2.6m)],
            Totals = new PrintTotals
            {
                LinesTotal = 1101.52m,
                Net = 1020.00m,
                Tax = 81.52m,
                Gross = 1101.52m,
                Rounding = -0.02m,
                TaxLines = [new(null, 8.1m, 1000.00m, 81.00m), new(null, 2.6m, 20.00m, 0.52m)],
            },
        };
        using var pdf = PdfDocument.Open(DocumentPdf.Render(gross, Samples.Stationery()));
        var text = string.Join(" ", pdf.GetPage(1).GetWords().Select(w => w.Text));

        Assert.Contains("enthaltene MWST 8,1 %", text, StringComparison.Ordinal);
        Assert.DoesNotContain("USt.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Umsatzsteuer", text, StringComparison.Ordinal);
    }

    /// <summary>The letters of the first word <paramref name="text"/> on page <paramref name="page"/>.</summary>
    private static IReadOnlyList<UglyToad.PdfPig.Content.Letter> Word(PdfDocument pdf, int page, string text) =>
        [.. pdf.GetPage(page).GetWords().First(w => w.Text == text).Letters];

    [Fact]
    public void A_bill_that_breaks_the_guidelines_is_refused()
    {
        Assert.NotEmpty(SwissQrBills.Check(Bill("DE89370400440532013000")));

        // a QR-IBAN and its QR reference are for CHF only (guidelines 2.4); an IBAN with a creditor reference may be in EUR
        Assert.Contains("reference: qr_ref_only_chf", SwissQrBills.Check(Bill() with { Currency = "EUR" }));
        Assert.Empty(SwissQrBills.Check(Bill(Iban) with { Currency = "EUR" }));
        Assert.NotEmpty(SwissQrBills.Check(Bill() with { Reference = SwissQrBills.CreditorReference("RE-2026-0042") }));
        Assert.NotEmpty(SwissQrBills.Check(Bill() with { Creditor = new QrBillAddress("Robert Schneider AG", "Rue du Lac", null, "2501", string.Empty, "CH") }));
        Assert.Contains("not valid", Assert.ThrowsAny<Exception>(() => DocumentPdf.Render(Invoice(Bill("DE89370400440532013000")), Samples.Stationery())).ToString(), StringComparison.Ordinal);
        Assert.Equal(27, SwissQrBills.QrReference("RE-2026-0042").Length);
        Assert.Equal(SwissQrBills.QrReference("RE-2026-0042"), SwissQrBills.QrReference("2026 0042"));
    }

    /// <summary>The text of the one QR code on a page image.</summary>
    /// <remarks>
    /// The page image is transparent where nothing is drawn, so it is laid on white first (as on paper). The reader gets the area of the payment
    /// part where the code stands (from 62 to 120 mm across, the lowest 105 mm of the A4 page) with a white margin around it.
    /// </remarks>
    private static string Read(byte[] png)
    {
        var rgba = ImageResult.FromMemory(png, ColorComponents.RedGreenBlueAlpha);
        var grey = new byte[rgba.Width * rgba.Height];
        for (var i = 0; i < grey.Length; i++)
        {
            var luminance = ((rgba.Data[i * 4] * 299) + (rgba.Data[(i * 4) + 1] * 587) + (rgba.Data[(i * 4) + 2] * 114)) / 1000;
            var alpha = rgba.Data[(i * 4) + 3];
            grey[i] = (byte)(((luminance * alpha) + (255 * (255 - alpha))) / 255);
        }

        var image = (Width: rgba.Width, Height: rgba.Height, Data: grey);
        int x0 = image.Width * 62 / 210, x1 = image.Width * 120 / 210, y0 = image.Height * (297 - 105) / 297, y1 = image.Height;
        const int margin = 40;
        int width = x1 - x0 + (2 * margin), height = y1 - y0 + (2 * margin);
        var pixels = new byte[width * height];
        Array.Fill(pixels, (byte)255);
        for (var y = y0; y < y1; y++)
        {
            Array.Copy(image.Data, (y * image.Width) + x0, pixels, ((y - y0 + margin) * width) + margin, x1 - x0);
        }

        var hints = new Dictionary<DecodeHintType, object> { [DecodeHintType.TRY_HARDER] = true, [DecodeHintType.CHARACTER_SET] = "UTF-8" };
        var source = new RGBLuminanceSource(pixels, width, height, RGBLuminanceSource.BitmapFormat.Gray8);
        var result = new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(source)), hints)
            ?? new QRCodeReader().decode(new BinaryBitmap(new GlobalHistogramBinarizer(source)), hints);
        Assert.NotNull(result);
        return result.Text;
    }

    /// <summary>The check digit of a QR reference: modulo 10, recursive (guidelines, annex B).</summary>
    private static int Mod10(string digits)
    {
        int[] table = [0, 9, 4, 6, 8, 2, 7, 1, 3, 5];
        var carry = 0;
        foreach (var c in digits)
        {
            carry = table[(carry + (c - '0')) % 10];
        }

        return (10 - carry) % 10;
    }

    /// <summary>ISO 7064 modulo 97 over letters (A = 10 …) and digits.</summary>
    private static int Mod97(string text)
    {
        var remainder = 0;
        foreach (var c in text)
        {
            var value = char.IsAsciiDigit(c) ? c - '0' : c - 'A' + 10;
            remainder = value > 9 ? ((remainder * 100) + value) % 97 : ((remainder * 10) + value) % 97;
        }

        return remainder;
    }
}
