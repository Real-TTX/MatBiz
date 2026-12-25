using System.Buffers.Binary;

namespace MatBiz.Assistant.Business;

/// <summary>
/// A picture as it leaves the house (C-06): a photo says where and when it was taken and with what, and the model needs none of it. Everything that is no picture
/// is left out; only which way is up stays, for a phone turns the photo with it. The picture itself is never decoded here. Pure.
/// </summary>
internal static class PictureData
{
    private const int Jfif = 0xE0;

    private const int Exif = 0xE1;

    /// <summary>The colours of some programs are wrong without it.</summary>
    private const int Adobe = 0xEE;

    /// <summary>The parts of a PNG the picture is made of.</summary>
    private static readonly string[] Parts = ["IHDR", "PLTE", "IDAT", "IEND", "tRNS", "gAMA", "cHRM", "sRGB", "bKGD"];

    /// <summary>The picture without what is said about it; null when it is none that can be read.</summary>
    public static byte[]? Bare(ReadOnlySpan<byte> content, string contentType) => contentType switch
    {
        "image/jpeg" => Jpeg(content),
        "image/png" => Png(content),
        _ => null,
    };

    private static byte[]? Jpeg(ReadOnlySpan<byte> content)
    {
        if (content.Length < 4 || content[0] != 0xFF || content[1] != 0xD8)
        {
            return null;
        }

        using var picture = new MemoryStream(content.Length);
        picture.Write([0xFF, 0xD8]);
        var at = 2;
        while (at + 4 <= content.Length)
        {
            if (content[at] != 0xFF)
            {
                return null;
            }

            var marker = content[at + 1];
            if (marker == 0xFF)
            {
                // a byte that only fills
                at++;
                continue;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(content[(at + 2)..]);
            if (length < 2 || at + 2 + length > content.Length)
            {
                return null;
            }

            var segment = content.Slice(at, 2 + length);
            if (marker == 0xDA)
            {
                // from here on it is the picture; what a phone hangs behind its end stays here
                var end = content.LastIndexOf([(byte)0xFF, (byte)0xD9]);
                picture.Write(end > at ? content[at..(end + 2)] : content[at..]);
                return picture.ToArray();
            }

            if (marker == Exif && Orientation(segment[4..]) is { } turned)
            {
                // the same marker with this one thing in it
                picture.Write([0xFF, Exif, 0, 34, .. "Exif\0\0MM\0*"u8, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, turned, 0, 0, 0, 0, 0, 0]);
            }
            else if (marker is < 0xE0 or > 0xEF and not 0xFE or Jfif or Adobe)
            {
                picture.Write(segment);
            }

            at += segment.Length;
        }

        return null;
    }

    /// <summary>Which way is up (1 to 8) in the Exif data; null when it does not say or it is the usual way.</summary>
    private static byte? Orientation(ReadOnlySpan<byte> exif)
    {
        if (exif.Length < 14 || !exif.StartsWith("Exif\0\0"u8))
        {
            return null;
        }

        var tiff = exif[6..];
        var little = tiff[0] == 'I';
        var first = little ? BinaryPrimitives.ReadUInt32LittleEndian(tiff[4..]) : BinaryPrimitives.ReadUInt32BigEndian(tiff[4..]);
        if (first > (uint)tiff.Length - 2)
        {
            return null;
        }

        var entries = tiff[(int)first..];
        var count = Short(entries, little);
        for (var i = 0; i < count && 2 + ((i + 1) * 12) <= entries.Length; i++)
        {
            var entry = entries.Slice(2 + (i * 12), 12);
            if (Short(entry, little) == 0x0112)
            {
                return Short(entry[8..], little) is > 1 and <= 8 and var turned ? (byte)turned : null;
            }
        }

        return null;

        static int Short(ReadOnlySpan<byte> bytes, bool little) => little ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);
    }

    private static byte[]? Png(ReadOnlySpan<byte> content)
    {
        ReadOnlySpan<byte> mark = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (!content.StartsWith(mark))
        {
            return null;
        }

        using var picture = new MemoryStream(content.Length);
        picture.Write(mark);
        var at = mark.Length;
        while (at + 12 <= content.Length)
        {
            // length, name, bytes, checksum
            var length = BinaryPrimitives.ReadUInt32BigEndian(content[at..]);
            if (length > (uint)(content.Length - at - 12))
            {
                return null;
            }

            var part = content.Slice(at, 12 + (int)length);
            var name = System.Text.Encoding.ASCII.GetString(part.Slice(4, 4));
            if (Parts.Contains(name))
            {
                picture.Write(part);
            }

            if (name == "IEND")
            {
                return picture.ToArray();
            }

            at += part.Length;
        }

        return null;
    }
}
