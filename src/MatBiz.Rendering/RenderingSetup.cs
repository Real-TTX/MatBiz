using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MatBiz.Rendering;

/// <summary>What the drawer needs before its first page: the licence of QuestPDF and its fonts, loaded once.</summary>
public static class RenderingSetup
{
    private static readonly Lock Gate = new();
    private static volatile bool _ready;

    /// <summary>
    /// Sets the licence of QuestPDF once and draws a small page in every style of the paper before anything else is drawn (later calls return at
    /// once). The community licence is free for a company below one million US dollars of annual revenue; whether it covers MatBiz as a product
    /// that runs at customers is the owner's decision (V-07, "Hinweise"). The application (<c>AddMatBizKernel</c>) and the tests call this at their
    /// start; <see cref="DocumentPdf"/> calls it before it draws.
    /// </summary>
    /// <remarks>
    /// The warm-up is not decoration: several documents drawn at the same moment as the very first ones sometimes lost the letters of a font
    /// (the regular text came out as blanks; seen in the parallel tests with QuestPDF 2025.12.4). Loading the fonts once, alone, avoids that.
    /// For the PDFs after it see <see cref="DocumentPdf.Render"/>, which draws one at a time.
    /// </remarks>
    public static void Configure()
    {
        if (_ready)
        {
            return;
        }

        lock (Gate)
        {
            if (_ready)
            {
                return;
            }

            QuestPDF.Settings.License = LicenseType.Community;
            RegisterFonts();
            WarmUp();
            _ready = true;
        }
    }

    /// <summary>
    /// The fonts of the package itself (X-04: Liberation Sans for the Swiss payment part), from its resources and under a name of their own, so
    /// they are the same on Windows, macOS and in the container, whatever fonts the system has.
    /// </summary>
    private static void RegisterFonts()
    {
        foreach (var file in SwissQrBills.FontFiles)
        {
            var name = "MatBiz.Rendering.Resources.Fonts." + file;
            using var resource = typeof(RenderingSetup).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"The embedded font {name} is missing.");
            var bytes = new MemoryStream();
            resource.CopyTo(bytes);
            bytes.Position = 0;
            QuestPDF.Drawing.FontManager.RegisterFontWithCustomName(SwissQrBills.FontFamily, bytes);
        }
    }

    private static void WarmUp()
    {
        var document = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A6);
            page.DefaultTextStyle(x => x.FontSize(9.5f));
            page.Content().Column(col =>
            {
                col.Item().Text("Aa\u00c4\u00e4\u00d6\u00f6\u00dc\u00fc\u00df 0123456789 \u20ac");
                col.Item().Text("Aa \u20ac").SemiBold();
                col.Item().Text("Aa \u20ac").Bold();
                col.Item().Text("Aa \u20ac").Italic();
                col.Item().Text("Aa\u00c4\u00e4 0123456789").FontFamily(SwissQrBills.FontFamily);
                col.Item().Text("Aa\u00c4\u00e4 0123456789").FontFamily(SwissQrBills.FontFamily).Bold();
                col.Item().Text(t =>
                {
                    t.CurrentPageNumber();
                    t.Span(" / ");
                    t.TotalPages();
                });
            });
        }));
        _ = document.GeneratePdf();
        _ = document.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 36 }).ToList();
    }
}
