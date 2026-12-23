using StbImageSharp;

namespace MatBiz.Rendering.Tests;

/// <summary>The sample letter of the tests (as MatBill's <c>SampleDocument</c>): an invoice to Studio Nord in Mannheim, two positions at 19 %.</summary>
internal static class Samples
{
    static Samples() => RenderingSetup.Configure();

    public const double Mm = 72 / 25.4;

    public static PrintStationery Stationery(string layout = DocumentLayouts.Classic, string size = DocumentLogoSizes.Medium, string design = DocumentDesigns.Classic, LogoImage? logo = null) => new()
    {
        CompanyLines = ["Nordlicht Design", "Erika Mustermann"],
        SenderLine = "Nordlicht Design · Weg 1 · 12345 Stadt",
        FooterColumns = DocumentFooter.Fill(new Dictionary<string, string?>
        {
            ["Name"] = "Nordlicht Design",
            ["NameLine2"] = "Erika Mustermann",
            ["Street"] = "Weg 1",
            ["PostalCode"] = "12345",
            ["City"] = "Stadt",
            ["BankName"] = "Bank A",
            ["Iban"] = "DE11",
        }),
        Layout = layout,
        LogoSize = size,
        Design = design,
        LogoImage = logo,
        Signature = "Danke!",
    };

    public static PrintLine Item(int position, string name, decimal quantity, decimal price, decimal tax = 19m, decimal discount = 0m) => new()
    {
        Position = position,
        Name = name,
        Quantity = quantity,
        Unit = "Stunde",
        UnitPrice = price,
        TaxPercent = tax,
        DiscountPercent = discount,
        Amount = Math.Round(quantity * price * (1 - discount / 100m), 2),
    };

    public static PrintDocument Invoice(IReadOnlyList<PrintLine>? lines = null, PrintTotals? totals = null) => new()
    {
        Title = "Rechnung",
        Number = "RE-2026-0042",
        Facts = [new("Rechnungsnummer", "RE-2026-0042"), new("Rechnungsdatum", "20.10.2026"), new("Kundennummer", "K-0001")],
        RecipientLines = ["Studio Nord GmbH", "z. Hd. Frau Keller", "Hafenstraße 12", "68159 Mannheim"],
        IntroText = "Vielen Dank für Ihren Auftrag. Wir berechnen Ihnen:",
        Lines = lines ?? [Item(1, "Webdesign", 1, 1200m), Item(2, "Beratung", 2, 150m)],
        Totals = totals ?? new PrintTotals
        {
            LinesTotal = 1500m,
            Net = 1500m,
            Tax = 285m,
            Gross = 1785m,
            TaxLines = [new(null, 19m, 1500m, 285m)],
        },
        Terms = PrintTexts.Expand(PrintLabels.For("de").TermsDue, 14, new DateOnly(2026, 11, 3)),
        ClosingText = "Mit freundlichen Grüßen",
    };

    /// <summary>
    /// Keeps a page image for a person to look at: into the folder of <c>MATBIZ_PAPER_OUT</c> when it is set (as <c>MATBIZ_EINVOICE_OUT</c> keeps
    /// the e-invoices); nothing otherwise.
    /// </summary>
    public static void KeepPicture(string name, byte[] png)
    {
        if (Environment.GetEnvironmentVariable("MATBIZ_PAPER_OUT") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, name + ".png"), png);
        }
    }

    /// <summary>
    /// That two PNG images show the same. Not byte by byte: a page drawn alone is laid out again, and a hair of a point there gives the edge of
    /// a line another grey (62 of 2 million values, by 54 of 255 at the most). A digit more or less is black on white.
    /// </summary>
    public static void SamePicture(byte[] expected, byte[]? actual)
    {
        Assert.NotNull(actual);
        var a = ImageResult.FromMemory(expected, ColorComponents.RedGreenBlueAlpha);
        var b = ImageResult.FromMemory(actual, ColorComponents.RedGreenBlueAlpha);
        Assert.Equal((a.Width, a.Height), (b.Width, b.Height));
        var differences = a.Data.Zip(b.Data, (x, y) => Math.Abs(x - y)).Where(d => d > 0).ToList();
        Assert.True(
            differences.Count <= a.Data.Length / 1000 && differences.All(d => d <= 80),
            $"{differences.Count} of {a.Data.Length} values differ, by {differences.DefaultIfEmpty().Max()} at the most");
    }

    public static byte[] Png() => File.ReadAllBytes(Path.Combine(RepoRoot(), "src", "MatBiz", "wwwroot", "img", "icon-512.png"));

    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MatBiz.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("MatBiz.slnx not found above " + AppContext.BaseDirectory);
    }

    /// <summary>All text of a PDF.</summary>
    public static string Text(byte[] pdf)
    {
        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        return string.Join(" ", document.GetPages().Select(p => string.Join(" ", p.GetWords().Select(w => w.Text))));
    }
}
