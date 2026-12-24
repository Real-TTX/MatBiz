using System.Text;

namespace MatBiz.Domain.Files;

/// <summary>What the first bytes of a file say it is: the family of its format.</summary>
public enum FileFamily
{
    /// <summary>A PDF (<c>%PDF-</c>).</summary>
    Pdf = 1,

    /// <summary>A PNG.</summary>
    Png = 2,

    /// <summary>A JPEG.</summary>
    Jpeg = 3,

    /// <summary>A GIF.</summary>
    Gif = 4,

    /// <summary>A WebP (<c>RIFF…WEBP</c>).</summary>
    WebP = 5,

    /// <summary>A TIFF.</summary>
    Tiff = 6,

    /// <summary>A ZIP container (<c>PK\x03\x04</c>): docx, xlsx, pptx, odt, ods, odp, zip, told apart by the ending.</summary>
    Zip = 7,

    /// <summary>An OLE container (<c>D0 CF 11 E0</c>): msg, doc, xls, told apart by the ending.</summary>
    Ole = 8,

    /// <summary>XML (<c>&lt;?xml</c>, or <c>&lt;</c> at the start of the text).</summary>
    Xml = 9,

    /// <summary>Text: valid UTF-8 without control characters (txt, csv, eml, rtf).</summary>
    Text = 10,
}

/// <summary>Why a file is not taken.</summary>
public enum FileRefusal
{
    /// <summary>It has no bytes (<c>empty</c>).</summary>
    Empty = 1,

    /// <summary>Its kind is never allowed or not known (a program, HTML, SVG, a script, an ending of <see cref="FileTypes.Forbidden"/>): <c>type_not_allowed</c>.</summary>
    NotAllowed = 2,

    /// <summary>Its ending does not fit what its bytes are (<c>type_mismatch</c>).</summary>
    Mismatch = 3,
}

/// <summary>A kind of file the bytes made out: the family, the content type MatBiz stores and serves, and the usual ending.</summary>
/// <param name="Family">The family of the format.</param>
/// <param name="ContentType">The content type (from the bytes and the ending, never from a browser).</param>
/// <param name="Extension">The usual ending, lower case without the dot.</param>
public sealed record FileKind(FileFamily Family, string ContentType, string Extension);

/// <summary>What <see cref="FileTypes.Detect"/> found: a <see cref="Kind"/>, or a <see cref="Refusal"/>.</summary>
/// <param name="Kind">The kind of the file; null when it is refused.</param>
/// <param name="Refusal">Why it is refused; null when it is taken.</param>
public sealed record FileDetection(FileKind? Kind, FileRefusal? Refusal)
{
    /// <summary>Whether the file is taken.</summary>
    public bool IsAllowed => Kind is not null;

    /// <summary>The code of the refusal for errors and the API (<c>empty</c>, <c>type_not_allowed</c>, <c>type_mismatch</c>); null when taken.</summary>
    public string? Code => Refusal is { } refusal ? FileTypes.Code(refusal) : null;
}

/// <summary>
/// The kind of a file by its first bytes, never by its name or by what a browser says (after <c>BrandingService.Sniff</c> of MatBill): the
/// ending only has to fit the family the bytes show. HTML, SVG, scripts and programs are never taken, under no name. Pure: it reads the
/// head it is given (the first <see cref="HeadLength"/> bytes are enough) and nothing else.
/// </summary>
public static partial class FileTypes
{
    /// <summary>How many bytes of the start of a file <see cref="Detect"/> looks at.</summary>
    public const int HeadLength = 4096;

    /// <summary>How many characters at the start of a text are searched for markup that a browser would run.</summary>
    public const int MarkupWindow = 256;

    /// <summary>The endings a company allows when it says nothing else (generation 2's list).</summary>
    public const string DefaultExtensions = "pdf, docx, xlsx, pptx, odt, ods, odp, txt, csv, rtf, png, jpg, jpeg, gif, webp, tif, tiff, zip, xml, eml, msg";

    /// <summary>Endings of kinds a browser could run or that carry code: never allowed, whatever the settings say.</summary>
    public static readonly IReadOnlyList<string> Forbidden =
        ["html", "htm", "xhtml", "svg", "svgz", "js", "mjs", "exe", "dll", "bat", "cmd", "com", "ps1", "sh", "msi", "jar", "vbs", "scr", "php", "aspx", "hta"];

    // the endings of every family with their content types; the first is the usual one
    private static readonly IReadOnlyDictionary<FileFamily, (string Extension, string ContentType)[]> Endings = new Dictionary<FileFamily, (string, string)[]>
    {
        [FileFamily.Pdf] = [("pdf", "application/pdf")],
        [FileFamily.Png] = [("png", "image/png")],
        [FileFamily.Jpeg] = [("jpg", "image/jpeg"), ("jpeg", "image/jpeg")],
        [FileFamily.Gif] = [("gif", "image/gif")],
        [FileFamily.WebP] = [("webp", "image/webp")],
        [FileFamily.Tiff] = [("tif", "image/tiff"), ("tiff", "image/tiff")],
        [FileFamily.Zip] =
        [
            ("zip", "application/zip"),
            ("docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
            ("xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
            ("pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation"),
            ("odt", "application/vnd.oasis.opendocument.text"),
            ("ods", "application/vnd.oasis.opendocument.spreadsheet"),
            ("odp", "application/vnd.oasis.opendocument.presentation"),
        ],
        [FileFamily.Ole] = [("msg", "application/vnd.ms-outlook"), ("doc", "application/msword"), ("xls", "application/vnd.ms-excel")],
        [FileFamily.Xml] = [("xml", "application/xml")],
        [FileFamily.Text] = [("txt", "text/plain"), ("csv", "text/csv"), ("eml", "message/rfc822"), ("rtf", "application/rtf")],
    };

    // markup a browser would run when it got the file as a page: never taken, also inside XML
    private static readonly string[] Markup = ["<html", "<!doctype html", "<svg", "<script", "<body", "<iframe", "<?php", "http://www.w3.org/1999/xhtml", "http://www.w3.org/2000/svg"];

    /// <summary>The code of a refusal: <c>empty</c>, <c>type_not_allowed</c>, <c>type_mismatch</c>.</summary>
    public static string Code(FileRefusal refusal) => refusal switch
    {
        FileRefusal.Empty => "empty",
        FileRefusal.Mismatch => "type_mismatch",
        _ => "type_not_allowed",
    };

    /// <summary>The ending of <paramref name="fileName"/>, lower case without the dot; empty when it has none.</summary>
    public static string ExtensionOf(string? fileName)
    {
        var name = FileNames.Clean(fileName);
        var dot = name.LastIndexOf('.');
        return dot <= 0 || dot == name.Length - 1 ? string.Empty : name[(dot + 1)..].ToLowerInvariant();
    }

    /// <summary>Whether <paramref name="extension"/> (without the dot) is one of <see cref="Forbidden"/>.</summary>
    public static bool IsForbidden(string extension) => Forbidden.Contains(extension.TrimStart('.').ToLowerInvariant());

    /// <summary>Whether MatBiz knows the ending at all (some family has it).</summary>
    public static bool IsKnown(string extension) => Endings.Values.Any(e => e.Any(x => x.Extension == extension.TrimStart('.').ToLowerInvariant()));

    /// <summary>
    /// The kind of a file from its first bytes (<paramref name="head"/>, up to <see cref="HeadLength"/> are looked at) and its name: refused
    /// when there are no bytes, when the bytes are a program, HTML, SVG or a script or nothing MatBiz knows, when the ending is one of
    /// <see cref="Forbidden"/>, and when the ending does not belong to the family of the bytes.
    /// </summary>
    public static FileDetection Detect(ReadOnlySpan<byte> head, string? fileName)
    {
        if (head.IsEmpty)
        {
            return Refuse(FileRefusal.Empty);
        }

        var extension = ExtensionOf(fileName);
        if (IsForbidden(extension))
        {
            return Refuse(FileRefusal.NotAllowed);
        }

        var family = FamilyOf(head.Length > HeadLength ? head[..HeadLength] : head);
        if (family is null)
        {
            return Refuse(FileRefusal.NotAllowed);
        }

        var endings = Endings[family.Value];
        foreach (var (ending, contentType) in endings)
        {
            if (ending == extension)
            {
                return new FileDetection(new FileKind(family.Value, contentType, ending), null);
            }
        }

        return Refuse(FileRefusal.Mismatch);
    }

    /// <summary>The family of the bytes; null for a program, markup a browser runs, or bytes MatBiz does not know.</summary>
    private static FileFamily? FamilyOf(ReadOnlySpan<byte> head)
    {
        // programs first: a Windows program (MZ), an ELF, a Mach-O, a script with a #! line
        if (StartsWith(head, "MZ"u8) || StartsWith(head, [0x7F, 0x45, 0x4C, 0x46]) || StartsWith(head, "#!"u8)
            || StartsWith(head, [0xFE, 0xED, 0xFA, 0xCE]) || StartsWith(head, [0xFE, 0xED, 0xFA, 0xCF])
            || StartsWith(head, [0xCE, 0xFA, 0xED, 0xFE]) || StartsWith(head, [0xCF, 0xFA, 0xED, 0xFE]))
        {
            return null;
        }

        if (StartsWith(head, "%PDF-"u8))
        {
            return FileFamily.Pdf;
        }

        if (StartsWith(head, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return FileFamily.Png;
        }

        if (StartsWith(head, [0xFF, 0xD8, 0xFF]))
        {
            return FileFamily.Jpeg;
        }

        if (StartsWith(head, "GIF87a"u8) || StartsWith(head, "GIF89a"u8))
        {
            return FileFamily.Gif;
        }

        if (head.Length >= 12 && StartsWith(head, "RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8))
        {
            return FileFamily.WebP;
        }

        if (StartsWith(head, [0x49, 0x49, 0x2A, 0x00]) || StartsWith(head, [0x4D, 0x4D, 0x00, 0x2A]))
        {
            return FileFamily.Tiff;
        }

        if (StartsWith(head, [0x50, 0x4B, 0x03, 0x04]))
        {
            return FileFamily.Zip;
        }

        if (StartsWith(head, [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]))
        {
            return FileFamily.Ole;
        }

        return TextFamily(head);
    }

    /// <summary>XML or text when the bytes are valid UTF-8 without control characters and carry no markup a browser runs; else null.</summary>
    private static FileFamily? TextFamily(ReadOnlySpan<byte> head)
    {
        var body = StartsWith(head, [0xEF, 0xBB, 0xBF]) ? head[3..] : head;
        if (!IsCleanUtf8(body))
        {
            return OtherXml(head);
        }

        var text = Encoding.UTF8.GetString(body).TrimStart();
        var isXml = text.StartsWith('<');
        return HasMarkup(isXml ? text : text[..Math.Min(text.Length, MarkupWindow)]) ? null : isXml ? FileFamily.Xml : FileFamily.Text;
    }

    private static bool HasMarkup(string text) => Markup.Any(m => text.Contains(m, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// XML in another encoding that says so itself: UTF-16 with its byte order mark, or one byte a character with a declaration that names a western code page.
    /// The same rules as for UTF-8, on the text a reader sees; anything else is null, also a text without a declaration.
    /// </summary>
    private static FileFamily? OtherXml(ReadOnlySpan<byte> head)
    {
        string text;
        if (StartsWith(head, [0xFF, 0xFE]) || StartsWith(head, [0xFE, 0xFF]))
        {
            var units = head[2..];
            text = (head[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode).GetString(units[..(units.Length & ~1)]);
        }
        else
        {
            // the declaration itself is ASCII in all of them
            var declaration = XmlDeclaration().Match(Encoding.Latin1.GetString(head[..Math.Min(head.Length, 200)]));
            if (!declaration.Success)
            {
                return null;
            }

            // 0x80 to 0x9F are letters and signs in Windows-1252 only; five of them are nothing there either
            var windows = declaration.Groups[1].Value.StartsWith('w') || declaration.Groups[1].Value.StartsWith('W');
            foreach (var b in head)
            {
                if (b is >= 0x80 and <= 0x9F && (!windows || b is 0x81 or 0x8D or 0x8F or 0x90 or 0x9D))
                {
                    return null;
                }
            }

            text = Encoding.Latin1.GetString(head);
        }

        foreach (var c in text)
        {
            if ((c < 0x20 && c is not ('\t' or '\n' or '\r' or '\f')) || c == 0x7F)
            {
                return null;
            }
        }

        text = text.TrimStart();
        return text.StartsWith('<') && !HasMarkup(text) ? FileFamily.Xml : null;
    }

    [System.Text.RegularExpressions.GeneratedRegex(
        """^\s*<\?xml\s[^<>]*?encoding\s*=\s*["'](iso-8859-1|iso-8859-15|windows-1252)["']""",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex XmlDeclaration();

    /// <summary>
    /// Valid UTF-8 (a sequence cut off by the end of the head counts as whole) without control characters but tab, line feed, carriage
    /// return and form feed.
    /// </summary>
    private static bool IsCleanUtf8(ReadOnlySpan<byte> bytes)
    {
        var i = 0;
        while (i < bytes.Length)
        {
            var b = bytes[i];
            if (b < 0x80)
            {
                if ((b < 0x20 && b is not (0x09 or 0x0A or 0x0D or 0x0C)) || b == 0x7F)
                {
                    return false;
                }

                i++;
                continue;
            }

            int length;
            if (b is >= 0xC2 and <= 0xDF)
            {
                length = 2;
            }
            else if (b is >= 0xE0 and <= 0xEF)
            {
                length = 3;
            }
            else if (b is >= 0xF0 and <= 0xF4)
            {
                length = 4;
            }
            else
            {
                return false;
            }

            var end = Math.Min(i + length, bytes.Length);
            if (end - i < length)
            {
                // cut off by the end of the head: the rest of the file is not looked at
                for (var j = i + 1; j < end; j++)
                {
                    if ((bytes[j] & 0xC0) != 0x80)
                    {
                        return false;
                    }
                }

                return true;
            }

            var rune = bytes.Slice(i, length);
            if (System.Text.Rune.DecodeFromUtf8(rune, out var value, out var consumed) != System.Buffers.OperationStatus.Done || consumed != length)
            {
                return false;
            }

            // C1 control characters
            if (value.Value is >= 0x80 and <= 0x9F)
            {
                return false;
            }

            i += length;
        }

        return true;
    }

    private static bool StartsWith(ReadOnlySpan<byte> head, ReadOnlySpan<byte> prefix) => head.StartsWith(prefix);

    private static FileDetection Refuse(FileRefusal refusal) => new(null, refusal);
}

/// <summary>Names of files as people send them.</summary>
public static class FileNames
{
    /// <summary>The longest name MatBiz keeps.</summary>
    public const int MaxLength = 255;

    /// <summary>The name of a file that has none left after cleaning.</summary>
    public const string Fallback = "datei";

    private static readonly char[] Bad = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>
    /// The name without folders (of Windows and of Unix) and without characters that do not belong into a file name (control characters,
    /// <c>\ / : * ? " &lt; &gt; |</c>), trimmed, at most <see cref="MaxLength"/> characters (the end kept, with the ending); <see cref="Fallback"/> when nothing is left.
    /// </summary>
    public static string Clean(string? fileName)
    {
        var name = (fileName ?? string.Empty).Replace('\\', '/');
        var slash = name.LastIndexOf('/');
        if (slash >= 0)
        {
            name = name[(slash + 1)..];
        }

        var clean = new string([.. name.Where(c => !char.IsControl(c) && !Bad.Contains(c))]).Trim().TrimEnd('.').Trim();
        if (clean.Length == 0 || clean == "..")
        {
            return Fallback;
        }

        return clean.Length > MaxLength ? clean[^MaxLength..] : clean;
    }
}
