using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace MatBiz.Tests.Documents;

/// <summary>
/// PDFs as somebody else's program, or somebody who means harm, writes them (W-04). The harmful ones end the process that opens them: only a process of its own
/// may read them (<c>InvoiceReaderProcess</c>), a test never does.
/// </summary>
internal static class StrangerPdf
{
    /// <summary>The name of the one that wants more memory than there is.</summary>
    public const string ManyLetters = "a hundred million letters";

    /// <summary>Those that must not harm anybody, by what they do.</summary>
    public static IReadOnlyList<(string Name, Func<byte[]> Make)> Harmful { get; } =
    [
        ("a name tree whose child is itself", () => File(catalog: "/Names <</EmbeddedFiles 5 0 R>>", more: "<</Kids [5 0 R]>>")),
        ("a tree of targets whose child is itself", () => File(catalog: "/Names <</Dests 5 0 R>>", more: "<</Kids [5 0 R]>>")),
        ("two forms that draw each other", () => File(content: "/A Do"u8.ToArray(), resources: "/XObject <</A 5 0 R /B 6 0 R>>",
            more: [Form("/B Do", "/XObject <</A 5 0 R /B 6 0 R>>"), Form("/A Do", "/XObject <</A 5 0 R /B 6 0 R>>")])),
        (ManyLetters, Letters),
        ("a form drawn a billion times", Endless),
    ];

    /// <summary>A form that draws ten, each of which draws ten …: a file of a few kilobytes that is never through.</summary>
    public static byte[] Endless()
    {
        var forms = Enumerable.Range(0, 9).Select(i => i == 8
            ? Form("BT /F1 1 Tf (AAAAAAAAAA) Tj ET", Font)
            : Form(string.Concat(Enumerable.Repeat("/F Do ", 10)), $"/XObject <</F {i + 6} 0 R>>"));
        return File(content: "/F Do"u8.ToArray(), resources: "/XObject <</F 5 0 R>>", more: [.. forms]);
    }

    private static byte[] Letters()
    {
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zip.Write("BT /F1 1 Tf ("u8);
            var part = Encoding.ASCII.GetBytes(new string('A', 1024 * 1024));
            for (var i = 0; i < 110; i++)
            {
                zip.Write(part);
            }

            zip.Write(") Tj ET"u8);
        }

        return File(content: packed.ToArray(), filter: "/Filter /FlateDecode", resources: "/Font <</F1 <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>>>");
    }

    /// <summary>An ordinary one: a page of text with <paramref name="xml"/> inside (ZUGFeRD), or without.</summary>
    public static byte[] Invoice(byte[]? xml, params string[] lines)
    {
        var content = Encoding.ASCII.GetBytes(Page(lines));
        return xml is null
            ? File(content: content, resources: Font)
            : File(content: content, resources: Font, catalog: "/Names <</EmbeddedFiles <</Names [(factur-x.xml) 5 0 R]>>>>",
                more: ["<</Type /Filespec /F (factur-x.xml) /UF (factur-x.xml) /EF <</F 6 0 R>>>>", $"<</Type /EmbeddedFile /Length {xml.Length}>>\nstream\n{Encoding.Latin1.GetString(xml)}\nendstream"]);
    }

    /// <summary>One of several pages of text.</summary>
    public static byte[] Pages(params string[][] pages)
    {
        var more = pages.Skip(1).SelectMany((lines, i) => new[]
        {
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources <<{Font}>> /Contents {(i * 2) + 6} 0 R>>",
            $"<</Length {Page(lines).Length}>>\nstream\n{Page(lines)}\nendstream",
        });
        return File(content: Encoding.ASCII.GetBytes(Page(pages[0])), resources: Font, kids: ["3 0 R", .. pages.Skip(1).Select((_, i) => $"{(i * 2) + 5} 0 R")], more: [.. more]);
    }

    private const string Font = "/Font <</F1 <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>>>";

    private static string Page(string[] lines)
    {
        var text = new StringBuilder("BT /F1 11 Tf 14 TL 50 800 Td\n");
        foreach (var line in lines)
        {
            text.Append(CultureInfo.InvariantCulture, $"({line.Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal)}) Tj T*\n");
        }

        return text.Append("ET").ToString();
    }

    private static string Form(string content, string resources) =>
        $"<</Type /XObject /Subtype /Form /BBox [0 0 595 842] /Resources <<{resources}>> /Length {content.Length}>>\nstream\n{content}\nendstream";

    /// <summary>A file whose first page is <paramref name="content"/>; <paramref name="kids"/> are its pages when it has more, <paramref name="more"/> the objects from 5 on.</summary>
    private static byte[] File(byte[]? content = null, string filter = "", string resources = "", string catalog = "", string[]? kids = null, params string[] more)
    {
        content ??= [];
        using var file = new MemoryStream();
        var offsets = new List<long>();
        void Write(string text) => file.Write(Encoding.Latin1.GetBytes(text));
        void Object(string text)
        {
            offsets.Add(file.Position);
            Write($"{offsets.Count} 0 obj\n{text}\nendobj\n");
        }

        Write("%PDF-1.7\n");
        Object($"<</Type /Catalog /Pages 2 0 R {catalog}>>");
        kids ??= ["3 0 R"];
        Object($"<</Type /Pages /Kids [{string.Join(' ', kids)}] /Count {kids.Length}>>");
        Object($"<</Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources <<{resources}>> /Contents 4 0 R>>");
        Object($"<</Length {content.Length} {filter}>>\nstream\n{Encoding.Latin1.GetString(content)}\nendstream");
        foreach (var text in more)
        {
            Object(text);
        }

        var xref = file.Position;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        offsets.ForEach(o => Write(o.ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n"));
        Write($"trailer\n<</Size {offsets.Count + 1} /Root 1 0 R>>\nstartxref\n{xref}\n%%EOF");
        return file.ToArray();
    }
}
