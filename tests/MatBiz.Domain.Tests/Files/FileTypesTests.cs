using System.Text;
using MatBiz.Domain.Files;

namespace MatBiz.Domain.Tests.Files;

public sealed class FileTypesTests
{
    public static byte[] Pdf => "%PDF-1.7\n%\u00e2\u00e3\n1 0 obj\n"u8.ToArray();

    public static byte[] Png => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52];

    public static byte[] Jpeg => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46];

    public static byte[] Zip => [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x06, 0x00, 0x08, 0x00];

    public static byte[] Ole => [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0, 0, 0];

    public static byte[] Program => [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00];

    [Theory]
    [MemberData(nameof(Families))]
    public void Every_family_is_made_out_from_its_first_bytes(byte[] head, string fileName, FileFamily family, string contentType)
    {
        var found = FileTypes.Detect(head, fileName);

        Assert.True(found.IsAllowed, found.Code);
        Assert.Equal(family, found.Kind!.Family);
        Assert.Equal(contentType, found.Kind.ContentType);
    }

    public static TheoryData<byte[], string, FileFamily, string> Families() => new()
    {
        { Pdf, "Rechnung 2026-001.pdf", FileFamily.Pdf, "application/pdf" },
        { Png, "logo.PNG", FileFamily.Png, "image/png" },
        { Jpeg, "foto.jpeg", FileFamily.Jpeg, "image/jpeg" },
        { Jpeg, "foto.jpg", FileFamily.Jpeg, "image/jpeg" },
        { "GIF89a\u0001\u0000"u8.ToArray(), "anim.gif", FileFamily.Gif, "image/gif" },
        { [.. "RIFF"u8, 0x24, 0, 0, 0, .. "WEBPVP8 "u8], "bild.webp", FileFamily.WebP, "image/webp" },
        { [0x49, 0x49, 0x2A, 0x00, 8, 0, 0, 0], "scan.tif", FileFamily.Tiff, "image/tiff" },
        { [0x4D, 0x4D, 0x00, 0x2A, 0, 0, 0, 8], "scan.tiff", FileFamily.Tiff, "image/tiff" },
        { Zip, "angebot.docx", FileFamily.Zip, "application/vnd.openxmlformats-officedocument.wordprocessingml.document" },
        { Zip, "liste.xlsx", FileFamily.Zip, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" },
        { Zip, "folien.pptx", FileFamily.Zip, "application/vnd.openxmlformats-officedocument.presentationml.presentation" },
        { Zip, "brief.odt", FileFamily.Zip, "application/vnd.oasis.opendocument.text" },
        { Zip, "tabelle.ods", FileFamily.Zip, "application/vnd.oasis.opendocument.spreadsheet" },
        { Zip, "paket.zip", FileFamily.Zip, "application/zip" },
        { Ole, "mail.msg", FileFamily.Ole, "application/vnd.ms-outlook" },
        { Ole, "alt.doc", FileFamily.Ole, "application/msword" },
        { Ole, "alt.xls", FileFamily.Ole, "application/vnd.ms-excel" },
        { "<?xml version=\"1.0\"?><Invoice/>"u8.ToArray(), "xrechnung.xml", FileFamily.Xml, "application/xml" },
        { [0xEF, 0xBB, 0xBF, .. "<rsm:CrossIndustryInvoice/>"u8], "zugferd.xml", FileFamily.Xml, "application/xml" },
        { "Hallo, sch\u00f6ne Gr\u00fc\u00dfe\r\n"u8.ToArray(), "notiz.txt", FileFamily.Text, "text/plain" },
        { "Nr;Name;Preis\n1;Verst\u00e4rker;499,00\n"u8.ToArray(), "preise.csv", FileFamily.Text, "text/csv" },
        { "From: a@example.com\r\nSubject: Test\r\n\r\nHallo"u8.ToArray(), "mail.eml", FileFamily.Text, "message/rfc822" },
    };

    [Fact]
    public void A_program_renamed_to_pdf_is_refused()
    {
        Assert.Equal(FileRefusal.NotAllowed, FileTypes.Detect(Program, "rechnung.pdf").Refusal);
        Assert.Equal("type_not_allowed", FileTypes.Detect(Program, "rechnung.pdf").Code);
        Assert.Equal(FileRefusal.NotAllowed, FileTypes.Detect([0x7F, 0x45, 0x4C, 0x46, 2, 1], "a.txt").Refusal);
        Assert.Equal(FileRefusal.NotAllowed, FileTypes.Detect("#!/bin/sh\nrm -rf /\n"u8, "a.txt").Refusal);
    }

    [Theory]
    [InlineData("<html><body>hi</body></html>", "seite.txt")]
    [InlineData("<!DOCTYPE html><p>hi</p>", "seite.xml")]
    [InlineData("  <svg xmlns=\"http://www.w3.org/2000/svg\"/>", "bild.xml")]
    [InlineData("<?xml version=\"1.0\"?><svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>", "bild.xml")]
    [InlineData("<script>alert(1)</script>", "notiz.txt")]
    [InlineData("Hallo\n<script>alert(1)</script>", "notiz.txt")]
    [InlineData("<html></html>", "seite.html")]
    [InlineData("%PDF-1.4", "dokument.svg")]
    public void Html_or_svg_is_refused_under_any_name(string content, string fileName) =>
        Assert.Equal(FileRefusal.NotAllowed, FileTypes.Detect(Encoding.UTF8.GetBytes(content), fileName).Refusal);

    [Fact]
    public void The_content_type_comes_from_the_bytes_not_from_the_browser()
    {
        // a PNG called .pdf is not a PDF: the ending does not fit
        Assert.Equal(FileRefusal.Mismatch, FileTypes.Detect(Png, "rechnung.pdf").Refusal);
        Assert.Equal("type_mismatch", FileTypes.Detect(Png, "rechnung.pdf").Code);

        // a zip called .docx is a docx: the ending tells the members of a family apart, the bytes the family
        Assert.Equal("application/vnd.openxmlformats-officedocument.wordprocessingml.document", FileTypes.Detect(Zip, "a.docx").Kind!.ContentType);
        Assert.Equal(FileRefusal.Mismatch, FileTypes.Detect(Zip, "a.pdf").Refusal);
        Assert.Equal(FileRefusal.Mismatch, FileTypes.Detect(Pdf, "a.txt").Refusal);
        Assert.Equal(FileRefusal.Mismatch, FileTypes.Detect(Pdf, "ohne-endung").Refusal);
    }

    [Fact]
    public void Bytes_that_are_nothing_known_and_no_bytes_are_refused()
    {
        Assert.Equal(FileRefusal.Empty, FileTypes.Detect([], "a.pdf").Refusal);
        Assert.Equal("empty", FileTypes.Detect([], "a.pdf").Code);

        // not UTF-8 (Latin-1), a control character, UTF-16
        Assert.Equal(FileRefusal.NotAllowed, FileTypes.Detect([0x47, 0x72, 0xFC, 0xDF, 0x65], "a.txt").Refusal);
        Assert.Equal(FileRefusal.NotAllowed, FileTypes.Detect([0x41, 0x00, 0x42], "a.txt").Refusal);
        Assert.Equal(FileRefusal.NotAllowed, FileTypes.Detect([0xFF, 0xFE, 0x41, 0x00], "a.txt").Refusal);
    }

    /// <summary>What the e-invoice of an old program looks like (W-04): the reader takes these encodings, so the door does too.</summary>
    [Theory]
    [InlineData("iso-8859-1")]
    [InlineData("ISO-8859-15")]
    [InlineData("Windows-1252")]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    public void Xml_that_names_its_encoding_is_xml(string name)
    {
        var encoding = name.StartsWith("utf", StringComparison.Ordinal) ? Encoding.GetEncoding(name) : Encoding.Latin1;
        byte[] Bytes(string body, string? declared = null) => [.. encoding.GetPreamble(), .. encoding.GetBytes($"<?xml version=\"1.0\" encoding=\"{declared ?? name}\"?>{body}")];

        var found = FileTypes.Detect(Bytes("<Invoice><Name>Verst\u00e4rker Gr\u00f6\u00dfe 3</Name></Invoice>"), "rechnung.xml");
        Assert.Equal((true, FileFamily.Xml, "application/xml"), (found.IsAllowed, found.Kind?.Family ?? FileFamily.Text, found.Kind?.ContentType));

        // the same rules as for UTF-8: nothing a browser runs, no control character, and it is no text
        Assert.Equal(FileRefusal.NotAllowed, FileTypes.Detect(Bytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>1</script>\u00e4</svg>"), "bild.xml").Refusal);
        Assert.Equal(FileRefusal.NotAllowed, FileTypes.Detect(Bytes("<a>\u00e4\u0001</a>"), "a.xml").Refusal);
        Assert.Equal(FileRefusal.Mismatch, FileTypes.Detect(Bytes("<a>\u00e4</a>"), "a.txt").Refusal);
    }

    [Fact]
    public void Bytes_beside_utf_8_need_a_declaration_that_fits()
    {
        Assert.Equal(FileRefusal.NotAllowed, FileTypes.Detect(Encoding.Latin1.GetBytes("<a>\u00e4</a>"), "a.xml").Refusal);
        Assert.Equal(FileRefusal.NotAllowed, FileTypes.Detect(Encoding.Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"utf-7\"?><a>\u00e4</a>"), "a.xml").Refusal);

        // 0x80 is the euro sign in Windows-1252 and a control character in ISO-8859-1; 0x81 is nothing in either
        byte[] Euro(string name, byte sign) => [.. Encoding.ASCII.GetBytes($"<?xml version='1.0' encoding='{name}'?><a>"), sign, .. "</a>"u8];
        Assert.True(FileTypes.Detect(Euro("windows-1252", 0x80), "a.xml").IsAllowed);
        Assert.False(FileTypes.Detect(Euro("windows-1252", 0x81), "a.xml").IsAllowed);
        Assert.False(FileTypes.Detect(Euro("iso-8859-1", 0x80), "a.xml").IsAllowed);
    }

    [Fact]
    public void Only_the_head_is_looked_at_and_a_cut_character_at_its_end_is_fine()
    {
        var text = Encoding.UTF8.GetBytes(new string('a', FileTypes.HeadLength - 1) + "\u00fc");
        Assert.True(FileTypes.Detect(text.AsSpan(0, FileTypes.HeadLength), "lang.txt").IsAllowed);

        // markup far into a plain text (an e-mail with an HTML part) is no page
        var mail = Encoding.UTF8.GetBytes("From: a@example.com\r\n" + new string('X', 400) + "\r\n<html><body>Hallo</body></html>");
        Assert.True(FileTypes.Detect(mail, "mail.eml").IsAllowed);
    }

    [Fact]
    public void A_name_of_only_dots_falls_back() => Assert.Equal(FileNames.Fallback, FileNames.Clean(".."));

    [Fact]
    public void A_long_name_keeps_its_end()
    {
        var name = new string('n', 300) + ".pdf";
        var clean = FileNames.Clean(name);
        Assert.Equal(FileNames.MaxLength, clean.Length);
        Assert.EndsWith(".pdf", clean, StringComparison.Ordinal);
    }
}
