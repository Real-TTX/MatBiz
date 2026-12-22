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
            TaxLines = [new("MWST", 8.1m, 1803.66m, 146.10m)],
        },
        SwissQrBill = bill,
    };

    [Fact]
    public void The_printed_qr_code_passes_the_check_of_the_guidelines()
    {
        var images = DocumentPdf.RenderImages(Invoice(Bill()), Samples.Stationery(), dpi: 200);
        if (Environment.GetEnvironmentVariable("X04_PICTURES") is { Length: > 0 } dir)
        {
            for (var i = 0; i < images.Count; i++)
            {
                File.WriteAllBytes(Path.Combine(dir, $"x04-qrbill-page{i + 1}.png"), images[i]);
            }

            File.WriteAllBytes(Path.Combine(dir, "x04-qrbill-en-page2.png"), DocumentPdf.RenderImages(Invoice(Bill(Iban)) with { Language = "en-GB" }, Samples.Stationery(), dpi: 150)[1]);
        }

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
        Assert.Contains("Zahlbetrag 1.949,75 CHF", first, StringComparison.Ordinal);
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
    public void A_bill_that_breaks_the_guidelines_is_refused()
    {
        Assert.NotEmpty(SwissQrBills.Check(Bill("DE89370400440532013000")));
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
