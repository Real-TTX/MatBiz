using System.IO.Compression;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Tokens;

namespace MatBiz.Rendering.EInvoicing;

/// <summary>
/// The PDF of an invoice (W-04): its XML when it carries one, else the text of its first pages for <see cref="InvoiceGuess"/>. A PDF is a program for its
/// reader and this one comes from a stranger: what its compressed parts may unpack to is counted, its pages and files are limited, pictures are never
/// decoded, and whatever goes wrong inside the library means "cannot be read".
/// </summary>
internal static class InvoicePdf
{
    /// <summary>The most letters of a page that are put into lines.</summary>
    private const int MaxLetters = 60_000;

    /// <summary>The names the XML of an invoice has in a PDF, the newest standard first.</summary>
    private static readonly string[] KnownNames = ["factur-x.xml", "xrechnung.xml", "zugferd-invoice.xml", "cii.xml", "ubl.xml"];

    /// <summary>Whether <paramref name="content"/> is a PDF: the mark stands within its first 1024 bytes.</summary>
    public static bool IsPdf(byte[] content) => content.AsSpan(0, Math.Min(content.Length, 1024)).IndexOf("%PDF-"u8) >= 0;

    /// <summary>What the PDF says; null when it is broken, locked, beyond a limit or has neither an invoice inside nor text.</summary>
    public static ReadInvoice? Read(byte[] content, EInvoiceReadOptions options, CancellationToken ct) => Open(
        content, options, document => Embedded(document, options, ct) ?? Guess(document, options, ct), ct);

    private static ReadInvoice? Guess(PdfDocument document, EInvoiceReadOptions options, CancellationToken ct) =>
        InvoiceGuess.Of(Lines(document, ct).ToList(), options) is { } guess ? guess with { IsPartial = HasMore(document) } : null;

    /// <summary>
    /// The text of the first pages, cut to <paramref name="maxLength"/>; null when there is none, when the PDF cannot be read, and when it carries an e-invoice.
    /// </summary>
    public static InvoiceText? Text(byte[] content, int maxLength, EInvoiceReadOptions options, CancellationToken ct) => Open(content, options, document =>
    {
        if (CarriesInvoice(document, options, ct))
        {
            return null;
        }

        var text = new StringBuilder();
        var cut = false;
        foreach (var line in Lines(document, ct).Where(l => l.Length > 0))
        {
            if (text.Length + line.Length + 1 > maxLength)
            {
                cut = true;
                break;
            }

            text.Append(line).Append('\n');
        }

        return text.Length == 0 ? null : new InvoiceText(text.ToString(), cut || HasMore(document));
    }, ct);

    private static bool HasMore(PdfDocument document) => document.NumberOfPages > EInvoiceReader.GuessPages;

    /// <summary>The lines of the first pages.</summary>
    private static IEnumerable<string> Lines(PdfDocument document, CancellationToken ct)
    {
        for (var page = 1; page <= Math.Min(EInvoiceReader.GuessPages, document.NumberOfPages); page++)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var line in LinesOf(document.GetPage(page)))
            {
                yield return line;
            }
        }
    }

    /// <summary>What <paramref name="read"/> finds in the PDF; null when it is broken, locked or beyond a limit.</summary>
    private static T? Open<T>(byte[] content, EInvoiceReadOptions options, Func<PdfDocument, T?> read, CancellationToken ct)
        where T : class
    {
        var filters = new BoundedFilters(options.MaxUnpackedBytes, ct);
        try
        {
            using var document = PdfDocument.Open(content, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true, MaxStackDepth = 100, FilterProvider = filters });
            return document.NumberOfPages > options.MaxPages ? null : read(document);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is not OutOfMemoryException)
        {
            // the library throws whatever it stumbles over (a password, a broken table, a number that is none): the file cannot be read
            return null;
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
    }

    /// <summary>The first file inside the PDF that is an invoice, those with a known name first.</summary>
    private static ReadInvoice? Embedded(PdfDocument document, EInvoiceReadOptions options, CancellationToken ct)
    {
        IReadOnlyList<EmbeddedFile>? files;
        try
        {
            if (!document.Advanced.TryGetEmbeddedFiles(out files))
            {
                return null;
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // a broken list of files does not make the pages unreadable
            return null;
        }

        var ordered = files.Take(options.MaxAttachments)
            .OrderBy(f => Array.FindIndex(KnownNames, n => string.Equals(n, f.Name, StringComparison.OrdinalIgnoreCase)) is >= 0 and var known ? known : KnownNames.Length);
        foreach (var file in ordered)
        {
            ct.ThrowIfCancellationRequested();
            var bytes = file.Memory.ToArray();
            if (bytes.Length <= options.MaxBytes && InvoiceXml.LooksLikeXml(bytes) && InvoiceXml.Read(bytes, ReadInvoiceOrigin.PdfXml, options, ct) is { } invoice)
            {
                return invoice;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether a file inside the PDF is an e-invoice by its name or by how it begins, however broken it is. A list of files that cannot be read, or is longer than
    /// is looked at, counts as one: nobody knows what is in it.
    /// </summary>
    private static bool CarriesInvoice(PdfDocument document, EInvoiceReadOptions options, CancellationToken ct)
    {
        try
        {
            return document.Advanced.TryGetEmbeddedFiles(out var files)
                && (files.Count > options.MaxAttachments || files.Any(f => KnownNames.Contains(f.Name, StringComparer.OrdinalIgnoreCase) || InvoiceXml.LooksLikeInvoice(f.Memory.Span)));
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return true;
        }
    }

    /// <summary>
    /// The text of a page line by line, from the top: letters on about the same height belong together, a gap wider than a fifth of the height of a letter
    /// is a blank, a wide one several.
    /// </summary>
    internal static IEnumerable<string> LinesOf(Page page)
    {
        var letters = page.Letters.Take(MaxLetters)
            .Where(l => !string.IsNullOrEmpty(l.Value) && double.IsFinite(l.StartBaseLine.X) && double.IsFinite(l.StartBaseLine.Y))
            .OrderByDescending(l => l.StartBaseLine.Y).ThenBy(l => l.StartBaseLine.X)
            .ToList();
        var line = new List<Letter>();
        foreach (var letter in letters)
        {
            if (line.Count > 0 && line[0].StartBaseLine.Y - letter.StartBaseLine.Y > Math.Max(1.5, line[0].PointSize * 0.3))
            {
                yield return Joined(line);
                line.Clear();
            }

            line.Add(letter);
        }

        if (line.Count > 0)
        {
            yield return Joined(line);
        }

        static string Joined(List<Letter> line)
        {
            var text = new StringBuilder(line.Count + 16);
            Letter? before = null;
            foreach (var letter in line.OrderBy(l => l.StartBaseLine.X))
            {
                if (before is not null)
                {
                    var gap = letter.StartBaseLine.X - before.EndBaseLine.X;
                    var size = Math.Max(1.0, Math.Min(before.PointSize, letter.PointSize));
                    if (gap > size * 2.5)
                    {
                        // another column
                        text.Append("   ");
                    }
                    else if (gap > size * 0.2)
                    {
                        text.Append(' ');
                    }
                }

                // a font of a stranger maps a glyph to anything, also to a character no database and no XML takes
                text.Append(IsText(letter.Value) ? letter.Value : " ");
                before = letter;
            }

            return text.ToString().Trim();
        }
    }

    /// <summary>Whether <paramref name="value"/> is text: no control character and no half of a pair.</summary>
    internal static bool IsText(string value)
    {
        foreach (var rune in value.EnumerateRunes())
        {
            // half a pair comes out as the replacement character
            if (Rune.IsControl(rune) || rune == Rune.ReplacementChar)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The decoders of the library behind a counter: every stream is measured before it is unpacked for good, and all together may give at most so many bytes.
    /// The two old ones that cannot be measured (LZW, run length) only take small streams; pictures are not decoded at all.
    /// </summary>
    private sealed class BoundedFilters : BaseFilterProvider
    {
        public BoundedFilters(long maxBytes, CancellationToken ct)
            : base(Filters(new Budget(maxBytes, ct)))
        {
        }

        private static Dictionary<string, IFilter> Filters(Budget budget)
        {
            IFilter flate = new Bounded(new FlateFilter(), budget, MeasureFlate);
            IFilter lzw = new Bounded(new LzwFilter(), budget, (input, _) => input.Length > 32 * 1024 ? long.MaxValue : input.Length * 100L);
            IFilter runLength = new Bounded(new RunLengthFilter(), budget, (input, _) => input.Length * 64L);
            IFilter ascii85 = new Bounded(new Ascii85Filter(), budget, (input, _) => input.Length * 5L);
            IFilter hex = new Bounded(new AsciiHexDecodeFilter(), budget, (input, _) => input.Length);
            IFilter picture = new Refused();
            return new Dictionary<string, IFilter>(StringComparer.Ordinal)
            {
                [NameToken.FlateDecode.Data] = flate, ["Fl"] = flate,
                [NameToken.LzwDecode.Data] = lzw, ["LZW"] = lzw,
                [NameToken.RunLengthDecode.Data] = runLength, ["RL"] = runLength,
                [NameToken.Ascii85Decode.Data] = ascii85, ["A85"] = ascii85,
                [NameToken.AsciiHexDecode.Data] = hex, ["AHx"] = hex,
                [NameToken.CcittfaxDecode.Data] = picture, ["CCF"] = picture,
                [NameToken.DctDecode.Data] = picture, ["DCT"] = picture,
                [NameToken.Jbig2Decode.Data] = picture,
                [NameToken.JpxDecode.Data] = picture,
            };
        }

        /// <summary>What a deflate stream unpacks to, counted without keeping it, at most a byte more than what is left.</summary>
        private static long MeasureFlate(Memory<byte> input, long left)
        {
            if (input.Length <= 2)
            {
                return 0;
            }

            // the two bytes in front are the mark of zlib, which some files get wrong and the library does not read either
            using var stream = new DeflateStream(new MemoryStream(input[2..].ToArray(), writable: false), CompressionMode.Decompress);
            var buffer = new byte[64 * 1024];
            long total = 0;
            try
            {
                int read;
                while (total <= left && (read = stream.Read(buffer)) > 0)
                {
                    total += read;
                }
            }
            catch (InvalidDataException)
            {
                // cut off or broken: what came until here is what the library gets too
            }

            return total;
        }
    }

    private sealed class Budget(long left, CancellationToken ct)
    {
        private long _left = left;

        public long Left => _left;

        public void Take(long bytes)
        {
            ct.ThrowIfCancellationRequested();
            if (bytes > _left)
            {
                throw new InvalidDataException("The PDF unpacks to more than is read.");
            }

            _left -= bytes;
        }
    }

    private sealed class Bounded(IFilter filter, Budget budget, Func<Memory<byte>, long, long> measure) : IFilter
    {
        public bool IsSupported => filter.IsSupported;

        public Memory<byte> Decode(Memory<byte> input, DictionaryToken streamDictionary, IFilterProvider filterProvider, int filterIndex)
        {
            budget.Take(measure(input, budget.Left));
            return filter.Decode(input, streamDictionary, filterProvider, filterIndex);
        }
    }

    private sealed class Refused : IFilter
    {
        public bool IsSupported => false;

        public Memory<byte> Decode(Memory<byte> input, DictionaryToken streamDictionary, IFilterProvider filterProvider, int filterIndex) =>
            throw new NotSupportedException("Pictures of a PDF are not decoded.");
    }
}
