using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MatBiz.Domain.Companies;

/// <summary>What <see cref="LogoImage.Inspect"/> found in the bytes of a logo.</summary>
public enum LogoVerdict
{
    /// <summary>A PNG, a JPEG or a harmless SVG.</summary>
    Image = 0,

    /// <summary>Neither a PNG, a JPEG nor an SVG, or one that does not say its size (an SVG: a picture inside it).</summary>
    NotAnImage = 1,

    /// <summary>An SVG that carries a script, an event attribute, a foreign object, an entity or a <c>javascript:</c> link.</summary>
    UnsafeSvg = 2,

    /// <summary>Larger than <see cref="LogoImage.MaxBytes"/>.</summary>
    TooLarge = 3,

    /// <summary>No bytes at all.</summary>
    Empty = 4,

    /// <summary>More than <see cref="LogoImage.MaxSide"/> pixels wide or high (an SVG: a picture inside it).</summary>
    TooManyPixels = 5,
}

/// <summary>What a logo is: its verdict, its type and, where the bytes tell, its size in pixels.</summary>
/// <param name="Verdict">Whether it may be a logo.</param>
/// <param name="ContentType"><c>image/png</c>, <c>image/jpeg</c> or <c>image/svg+xml</c>; null unless <see cref="LogoVerdict.Image"/>.</param>
/// <param name="Width">The width in pixels (of an SVG: its <c>width</c> or its <c>viewBox</c>); null when unknown.</param>
/// <param name="Height">The height in pixels; null when unknown.</param>
public sealed record LogoInfo(LogoVerdict Verdict, string? ContentType, int? Width, int? Height);

/// <summary>
/// The logo of a company: at most <see cref="MaxBytes"/>, a PNG, a JPEG or an SVG, recognised by its first bytes and never by a file name
/// (port of <c>BrandingService.Sniff</c> of MatBill). An SVG with a script or an <c>on…=</c> attribute is refused, and so is a picture of more than
/// <see cref="MaxSide"/> pixels a side: drawing takes the memory of every pixel, however small the file is.
/// </summary>
public static partial class LogoImage
{
    /// <summary>The largest logo: 1 MB.</summary>
    public const int MaxBytes = 1024 * 1024;

    /// <summary>The most pixels a PNG or a JPEG has in a row and in a column.</summary>
    public const int MaxSide = 4000;

    /// <summary>The type of a PNG.</summary>
    public const string Png = "image/png";

    /// <summary>The type of a JPEG.</summary>
    public const string Jpeg = "image/jpeg";

    /// <summary>The type of an SVG.</summary>
    public const string Svg = "image/svg+xml";

    private const int SvgHead = 64 * 1024;

    [GeneratedRegex(@"\son[a-z]+\s*=", RegexOptions.CultureInvariant)]
    private static partial Regex EventAttribute();

    [GeneratedRegex(@"<svg\b[^>]*>", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex SvgTag();

    [GeneratedRegex(@"\s(?<name>width|height|viewbox)\s*=\s*[""'](?<value>[^""']*)[""']", RegexOptions.CultureInvariant)]
    private static partial Regex SvgAttribute();

    // every "data:image/" matches; one that is not plainly a PNG or a JPEG in base64 matches without its data
    [GeneratedRegex(@"data:image/(?:(?:png|jpe?g);base64,(?<data>[^""'()<>]*))?", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DataImage();

    /// <summary>The type of <paramref name="bytes"/>: <see cref="Png"/>, <see cref="Jpeg"/>, <see cref="Svg"/> (a harmless one), else null.</summary>
    public static string? Sniff(ReadOnlySpan<byte> bytes) => Inspect(bytes).ContentType;

    /// <summary>Looks at <paramref name="bytes"/>: too large, empty, not an image, an unsafe SVG, or an image with its type and size.</summary>
    public static LogoInfo Inspect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0)
        {
            return new LogoInfo(LogoVerdict.Empty, null, null, null);
        }

        if (bytes.Length > MaxBytes)
        {
            return new LogoInfo(LogoVerdict.TooLarge, null, null, null);
        }

        if (Raster(bytes) is { } raster)
        {
            return raster;
        }

        // two bytes a letter (UTF-16): the drawer reads that, everything below would look past it
        if (bytes.Contains((byte)0))
        {
            return new LogoInfo(LogoVerdict.NotAnImage, null, null, null);
        }

        var text = Encoding.UTF8.GetString(bytes[..Math.Min(bytes.Length, SvgHead)]).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        var lower = text.ToLowerInvariant();
        if (!lower.StartsWith('<') || !lower.Contains("<svg", StringComparison.Ordinal))
        {
            return new LogoInfo(LogoVerdict.NotAnImage, null, null, null);
        }

        // the whole file counts for what is unsafe, not only its head
        var all = bytes.Length > SvgHead ? Encoding.UTF8.GetString(bytes).ToLowerInvariant() : lower;
        if (all.Contains("<script", StringComparison.Ordinal) || all.Contains("<foreignobject", StringComparison.Ordinal)
            || all.Contains("<!entity", StringComparison.Ordinal) || all.Contains("javascript:", StringComparison.Ordinal)
            || EventAttribute().IsMatch(all))
        {
            return new LogoInfo(LogoVerdict.UnsafeSvg, null, null, null);
        }

        if (PicturesInside(Encoding.UTF8.GetString(bytes)) is not LogoVerdict.Image and var inside)
        {
            return new LogoInfo(inside, null, null, null);
        }

        var (sw, sh) = SvgSize(lower);
        return new LogoInfo(LogoVerdict.Image, Svg, sw, sh);
    }

    /// <summary>A PNG or a JPEG with its size; null for bytes that are neither.</summary>
    private static LogoInfo? Raster(ReadOnlySpan<byte> bytes)
    {
        string type;
        (int? Width, int? Height) size;
        if (bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            // IHDR: width and height as big-endian integers at bytes 16 to 23
            type = Png;
            size = bytes.Length >= 24 ? (BigEndian(bytes[16..20]), BigEndian(bytes[20..24])) : (null, null);
        }
        else if (bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            type = Jpeg;
            size = JpegSize(bytes);
        }
        else
        {
            return null;
        }

        return size switch
        {
            (null, _) or (_, null) => new LogoInfo(LogoVerdict.NotAnImage, null, null, null),
            ( > MaxSide, _) or (_, > MaxSide) => new LogoInfo(LogoVerdict.TooManyPixels, null, null, null),
            _ => new LogoInfo(LogoVerdict.Image, type, size.Width, size.Height),
        };
    }

    /// <summary>
    /// The pictures an SVG carries (<c>data:image/…</c>): each a PNG or a JPEG within <see cref="MaxSide"/>, together no more pixels than one of that size.
    /// Anything after <c>data:image/</c> that is not plainly one of them is refused: the drawer is not strict about the media type and would draw it unmeasured.
    /// </summary>
    private static LogoVerdict PicturesInside(string svg)
    {
        var pixels = 0L;
        foreach (Match picture in DataImage().Matches(WebUtility.HtmlDecode(svg)))
        {
            var data = picture.Groups["data"];
            var bytes = new byte[data.Length];
            if (!data.Success
                || !Convert.TryFromBase64String(data.Value, bytes, out var length)
                || Raster(bytes.AsSpan(0, length)) is not { } raster)
            {
                return LogoVerdict.NotAnImage;
            }

            pixels += (long)(raster.Width ?? 0) * (raster.Height ?? 0);
            if (raster.Verdict != LogoVerdict.Image || pixels > (long)MaxSide * MaxSide)
            {
                return raster.Verdict == LogoVerdict.NotAnImage ? LogoVerdict.NotAnImage : LogoVerdict.TooManyPixels;
            }
        }

        return LogoVerdict.Image;
    }

    private static int? BigEndian(ReadOnlySpan<byte> four)
    {
        var value = (four[0] << 24) | (four[1] << 16) | (four[2] << 8) | four[3];
        return value > 0 ? value : null;
    }

    private static (int? Width, int? Height) JpegSize(ReadOnlySpan<byte> bytes)
    {
        var i = 2;
        while (i + 9 < bytes.Length)
        {
            if (bytes[i] != 0xFF)
            {
                return (null, null);
            }

            var marker = bytes[i + 1];
            if (marker == 0xFF)
            {
                i++;
                continue;
            }

            var length = (bytes[i + 2] << 8) | bytes[i + 3];

            // a start of frame (SOF0 … SOF15 without DHT, JPG and DAC) holds height and width
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                var height = (bytes[i + 5] << 8) | bytes[i + 6];
                var width = (bytes[i + 7] << 8) | bytes[i + 8];
                return (width > 0 ? width : null, height > 0 ? height : null);
            }

            if (length < 2)
            {
                return (null, null);
            }

            i += 2 + length;
        }

        return (null, null);
    }

    private static (int? Width, int? Height) SvgSize(string lower)
    {
        if (SvgTag().Match(lower) is not { Success: true } tag)
        {
            return (null, null);
        }

        int? width = null, height = null;
        string? viewBox = null;
        foreach (Match attribute in SvgAttribute().Matches(tag.Value))
        {
            var value = attribute.Groups["value"].Value.Trim();
            switch (attribute.Groups["name"].Value)
            {
                case "width":
                    width = Pixels(value);
                    break;
                case "height":
                    height = Pixels(value);
                    break;
                default:
                    viewBox = value;
                    break;
            }
        }

        if ((width is null || height is null) && viewBox is not null)
        {
            var parts = viewBox.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 4)
            {
                width ??= Pixels(parts[2]);
                height ??= Pixels(parts[3]);
            }
        }

        return (width, height);
    }

    private static int? Pixels(string value)
    {
        var number = value.EndsWith("px", StringComparison.Ordinal) ? value[..^2] : value;
        return double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d is > 0 and < int.MaxValue
            ? (int)Math.Round(d, MidpointRounding.AwayFromZero)
            : null;
    }
}
