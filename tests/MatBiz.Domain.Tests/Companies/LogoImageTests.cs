using System.Text;
using MatBiz.Domain.Companies;

namespace MatBiz.Domain.Tests.Companies;

public sealed class LogoImageTests
{
    /// <summary>The head of a PNG of 120 × 40 pixels: signature and IHDR.</summary>
    public static byte[] Png(int width = 120, int height = 40) =>
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52,
        (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width,
        (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height,
        8, 6, 0, 0, 0,
    ];

    /// <summary>The head of a JPEG of 300 × 100 pixels: SOI, an APP0 segment, SOF0.</summary>
    public static byte[] Jpeg() =>
    [
        0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0x4A, 0x46,
        0xFF, 0xC0, 0x00, 0x11, 0x08, 0x00, 100, 0x01, 0x2C, 0x03, 0x01, 0x22, 0x00,
    ];

    [Fact]
    public void A_png_is_recognised_with_its_size()
    {
        var info = LogoImage.Inspect(Png());

        Assert.Equal(new LogoInfo(LogoVerdict.Image, LogoImage.Png, 120, 40), info);
    }

    [Fact]
    public void A_jpeg_is_recognised_with_its_size()
    {
        var info = LogoImage.Inspect(Jpeg());

        Assert.Equal(new LogoInfo(LogoVerdict.Image, LogoImage.Jpeg, 300, 100), info);
    }

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"50\"><rect /></svg>", 200, 50)]
    [InlineData("<?xml version=\"1.0\"?>\n<svg viewBox=\"0 0 64 32.4\"><path d=\"M0 0\"/></svg>", 64, 32)]
    [InlineData("\uFEFF  <svg width=\"10px\" viewBox=\"0 0 64 32\"></svg>", 10, 32)]
    [InlineData("<svg><g/></svg>", null, null)]
    public void A_harmless_svg_is_recognised(string svg, int? width, int? height)
    {
        var info = LogoImage.Inspect(Encoding.UTF8.GetBytes(svg));

        Assert.Equal(new LogoInfo(LogoVerdict.Image, LogoImage.Svg, width, height), info);
    }

    [Theory]
    [InlineData("<svg><script>alert(1)</script></svg>")]
    [InlineData("<svg><SCRIPT src=\"x.js\"/></svg>")]
    [InlineData("<svg onload=\"alert(1)\"></svg>")]
    [InlineData("<svg><rect\nonclick = 'x()' /></svg>")]
    [InlineData("<svg><foreignObject><div/></foreignObject></svg>")]
    [InlineData("<!DOCTYPE svg [<!ENTITY x \"y\">]><svg>&x;</svg>")]
    [InlineData("<svg><a href=\"javascript:alert(1)\"><text>x</text></a></svg>")]
    public void An_svg_with_a_script_is_refused(string svg)
    {
        Assert.Equal(LogoVerdict.UnsafeSvg, LogoImage.Inspect(Encoding.UTF8.GetBytes(svg)).Verdict);
        Assert.Null(LogoImage.Sniff(Encoding.UTF8.GetBytes(svg)));
    }

    [Fact]
    public void A_script_after_the_first_64_kilobytes_is_found_too()
    {
        var svg = "<svg>" + new string(' ', 70_000) + "<script>x()</script></svg>";

        Assert.Equal(LogoVerdict.UnsafeSvg, LogoImage.Inspect(Encoding.UTF8.GetBytes(svg)).Verdict);
    }

    [Theory]
    [InlineData("GIF89a....")]
    [InlineData("hello <svg> in a text")]
    [InlineData("%PDF-1.7")]
    public void Anything_else_is_not_an_image(string text) =>
        Assert.Equal(LogoVerdict.NotAnImage, LogoImage.Inspect(Encoding.UTF8.GetBytes(text)).Verdict);

    [Fact]
    public void A_picture_says_its_size_and_has_no_more_than_4000_pixels_a_side()
    {
        Assert.Equal((LogoVerdict.Image, 4000, 4000), Of(LogoImage.Inspect(Png(4000, 4000))));
        Assert.Equal((LogoVerdict.TooManyPixels, null, null), Of(LogoImage.Inspect(Png(4001, 40))));
        Assert.Equal((LogoVerdict.TooManyPixels, null, null), Of(LogoImage.Inspect(Png(40, 16000))));
        Assert.Equal((LogoVerdict.NotAnImage, null, null), Of(LogoImage.Inspect(Png()[..20])));
        Assert.Equal((LogoVerdict.NotAnImage, null, null), Of(LogoImage.Inspect(Png(0, 40))));
        Assert.Equal((LogoVerdict.NotAnImage, null, null), Of(LogoImage.Inspect(Jpeg()[..8])));

        static (LogoVerdict, int?, int?) Of(LogoInfo info) => (info.Verdict, info.Width, info.Height);
    }

    [Fact]
    public void The_pictures_inside_an_svg_keep_the_same_limits()
    {
        Assert.Equal(LogoVerdict.Image, Inside("data:image/png;base64," + Convert.ToBase64String(Png(4000, 4000))));
        Assert.Equal(LogoVerdict.Image, Inside("data:image/jpeg;base64," + Convert.ToBase64String(Jpeg()).Insert(10, "\n  ")));
        Assert.Equal(LogoVerdict.TooManyPixels, Inside("data:image/png;base64," + Convert.ToBase64String(Png(16000, 16000))));
        Assert.Equal(LogoVerdict.TooManyPixels, Inside("&#100;ata:image/png;base64," + Convert.ToBase64String(Png(16000, 16000))));
        Assert.Equal(LogoVerdict.TooManyPixels, Inside([.. Enumerable.Repeat("data:image/png;base64," + Convert.ToBase64String(Png(3000, 3000)), 2)]));
        Assert.Equal(LogoVerdict.NotAnImage, Inside("data:image/webp;base64,UklGRhIAAABXRUJQ"));
        Assert.Equal(LogoVerdict.NotAnImage, Inside("data:image/svg+xml,%3Csvg/%3E"));

        // the drawer takes whatever follows ";base64,": a media type written in any other way is refused, even beside a plain picture
        var plain = "data:image/png;base64," + Convert.ToBase64String(Png());
        foreach (var type in new[] { "png&quot;", "&lt;png", "png&#39;", "png&gt;", "png,", "png,&quot;", string.Empty, "gif" })
        {
            Assert.Equal(LogoVerdict.NotAnImage, Inside(plain, $"data:image/{type};base64," + Convert.ToBase64String(Png(16000, 16000))));
            Assert.Equal(LogoVerdict.NotAnImage, Inside(plain, $"data:image/{type};base64," + Convert.ToBase64String(Png())));
        }

        Assert.Equal(LogoVerdict.Image, Inside(plain, plain.Replace("png", "PNG", StringComparison.Ordinal), "data:image/jpg;base64," + Convert.ToBase64String(Jpeg())));

        static LogoVerdict Inside(params string[] links) => LogoImage.Inspect(Encoding.UTF8.GetBytes(
            "<svg viewBox=\"0 0 30 10\">" + string.Concat(links.Select(l => $"<image width=\"10\" height=\"10\" xlink:href=\"{l}\"/>")) + "</svg>")).Verdict;
    }

    [Fact]
    public void An_svg_of_two_bytes_a_letter_is_refused()
    {
        // read as UTF-8 this is a harmless SVG tag, read as UTF-16 (as the drawer does) a comment and behind it an SVG of its own
        var harmless = Encoding.Unicode.GetString(Encoding.ASCII.GetBytes("<svg viewBox=\"0 0 30 10\" font-family=\"Ari\" >"));
        var svg = $"<!--{harmless}--><svg viewBox=\"0 0 30 10\"><image width=\"30\" height=\"10\" href=\"data:image/png;base64,{Convert.ToBase64String(Png(16000, 16000))}\"/></svg>";

        Assert.Equal(LogoVerdict.NotAnImage, LogoImage.Inspect(Encoding.Unicode.GetBytes(svg)).Verdict);
        Assert.Equal(LogoVerdict.TooManyPixels, LogoImage.Inspect(Encoding.UTF8.GetBytes(svg)).Verdict);
    }

    [Fact]
    public void The_name_of_a_file_plays_no_part_only_the_bytes_and_their_size()
    {
        Assert.Equal(LogoVerdict.Empty, LogoImage.Inspect([]).Verdict);

        var large = new byte[LogoImage.MaxBytes + 1];
        Png().CopyTo(large, 0);
        Assert.Equal(LogoVerdict.TooLarge, LogoImage.Inspect(large).Verdict);

        var exactly = new byte[LogoImage.MaxBytes];
        Png().CopyTo(exactly, 0);
        Assert.Equal(LogoImage.Png, LogoImage.Sniff(exactly));
    }
}
