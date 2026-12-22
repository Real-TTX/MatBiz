using UglyToad.PdfPig;

namespace MatBiz.Rendering.Tests;

/// <summary>The address stands in the window of the envelope (DIN 5008 B: 45 to 90 mm from the top, from 20 mm on the left), whatever the logo (from MatBill).</summary>
public sealed class WindowTests
{
    static WindowTests() => RenderingSetup.Configure();

    public static TheoryData<string, string, bool, string> Cases()
    {
        var data = new TheoryData<string, string, bool, string>();
        foreach (var layout in DocumentLayouts.All)
        {
            foreach (var size in DocumentLogoSizes.All)
            {
                foreach (var design in DocumentDesigns.All)
                {
                    data.Add(layout, size, true, design);
                }
            }

            data.Add(layout, DocumentLogoSizes.Medium, false, DocumentDesigns.Classic);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_sender_line_and_the_recipient_stand_in_the_window_of_the_envelope(string layout, string size, bool withLogo, string design)
    {
        var logo = withLogo ? new LogoImage(Samples.Png(), IsSvg: false) : null;
        using var document = PdfDocument.Open(DocumentPdf.Render(Samples.Invoice(), Samples.Stationery(layout, size, design, logo)));
        var page = document.GetPage(1);
        const double mm = Samples.Mm;
        var words = page.GetWords().ToList();
        double FromTop(double y) => (page.Height - y) / mm;

        // the sender line is the first line with the street (the footer has it too, far below)
        var sender = words.Where(w => w.Text.Contains("Weg", StringComparison.Ordinal)).MinBy(w => FromTop(w.BoundingBox.Top))!;
        var city = words.FirstOrDefault(w => w.Text.Contains("Mannheim", StringComparison.Ordinal));
        Assert.True(city is not null, "No Mannheim in: " + string.Join(" ", words.Select(w => w.Text)));
        Assert.InRange(FromTop(sender.BoundingBox.Top), 45, 62.7);
        Assert.InRange(FromTop(city!.BoundingBox.Bottom), 50, 90);
        Assert.True(words.First(w => w.Text.Contains("Studio", StringComparison.Ordinal)).BoundingBox.Left / mm >= 20 - 0.5);
    }

    [Theory]
    [InlineData(80)]
    [InlineData(200)]
    public void A_long_name_of_the_company_keeps_the_address_in_the_window(int length)
    {
        var name = string.Concat(Enumerable.Repeat("Nordlicht Gestaltung und Fotografie ", 6))[..length].Trim();
        var stationery = Samples.Stationery() with { CompanyLines = [name, name], SenderLine = name + " · Weg 1 · 12345 Stadt" };
        using var document = PdfDocument.Open(DocumentPdf.Render(Samples.Invoice(), stationery));
        var page = document.GetPage(1);
        var words = page.GetWords().ToList();
        double FromTop(double y) => (page.Height - y) / Samples.Mm;

        var recipient = words.FirstOrDefault(w => w.Text == "Studio");
        Assert.True(recipient is not null, "No recipient on page 1: " + string.Join(" ", words.Select(w => w.Text)));
        Assert.InRange(FromTop(recipient!.BoundingBox.Top), 50, 70);
        Assert.InRange(FromTop(words.First(w => w.Text == "Mannheim").BoundingBox.Bottom), 50, 90);
    }
}
