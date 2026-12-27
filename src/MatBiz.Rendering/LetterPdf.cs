using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MatBiz.Rendering;

/// <summary>A column of the table of a letter.</summary>
/// <param name="Heading">The heading.</param>
/// <param name="Weight">Its share of the width.</param>
/// <param name="Right">Whether its values are right-aligned (amounts).</param>
public sealed record PrintLetterColumn(string Heading, float Weight = 1f, bool Right = false);

/// <summary>A line of the sums of a letter, ready to print; the strong one is the amount the letter asks for.</summary>
/// <param name="Label">The label.</param>
/// <param name="Value">The amount.</param>
/// <param name="Strong">Whether it is the total.</param>
public sealed record PrintLetterSum(string Label, string Value, bool Strong = false);

/// <summary>A table of a <see cref="PrintSection"/>.</summary>
/// <param name="Columns">The columns.</param>
/// <param name="Rows">The rows, a value per column.</param>
public sealed record PrintSectionTable(IReadOnlyList<PrintLetterColumn> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>A section of a longer letter (S-03: the procedure documentation): a heading, a text and tables under it.</summary>
/// <param name="Heading">The heading.</param>
/// <param name="Text">The text; its line breaks are kept. Null for none.</param>
/// <param name="Tables">The tables.</param>
/// <param name="Closing">The text below the tables; null for none.</param>
public sealed record PrintSection(string Heading, string? Text, IReadOnlyList<PrintSectionTable> Tables, string? Closing = null);

/// <summary>
/// A letter of the company that is no document of the document core (V-10: a dunning letter): title and facts beside the address, a text, a table, sums and a closing
/// text. Every value arrives ready to print, in the language of the letter; the paper computes and formats nothing.
/// </summary>
public sealed record PrintLetter
{
    /// <summary>The title beside the address ("Zahlungserinnerung").</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>The number of the letter, for the properties of the PDF.</summary>
    public string? Number { get; init; }

    /// <summary>The culture of the letter (<c>de-DE</c>, <c>en-GB</c>).</summary>
    public string Language { get; init; } = "de-DE";

    /// <summary>The facts under the title (number, date, customer number).</summary>
    public IReadOnlyList<PrintFact> Facts { get; init; } = [];

    /// <summary>The address in the window, line by line.</summary>
    public IReadOnlyList<string> RecipientLines { get; init; } = [];

    /// <summary>The subject above the text; null for none.</summary>
    public string? Subject { get; init; }

    /// <summary>The text before the table; its line breaks are kept.</summary>
    public string? Text { get; init; }

    /// <summary>The columns of the table; none for a letter without one.</summary>
    public IReadOnlyList<PrintLetterColumn> Columns { get; init; } = [];

    /// <summary>The rows, a value per column.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; init; } = [];

    /// <summary>The sums under the table.</summary>
    public IReadOnlyList<PrintLetterSum> Sums { get; init; } = [];

    /// <summary>The sections after the sums; none for a letter without them.</summary>
    public IReadOnlyList<PrintSection> Sections { get; init; } = [];

    /// <summary>The text after the sums; its line breaks are kept.</summary>
    public string? ClosingText { get; init; }
}

/// <summary>Draws a <see cref="PrintLetter"/> as an A4 PDF in the frame of every letter of the company (<see cref="LetterFrame"/>), in the design of its documents.</summary>
public static class LetterPdf
{
    /// <summary>The PDF.</summary>
    public static byte[] Render(PrintLetter letter, PrintStationery stationery)
    {
        RenderingSetup.Configure();
        return DocumentPdf.Write(Build(letter, stationery));
    }

    /// <summary>The pages as PNG images (<paramref name="dpi"/> 96: an A4 page is 794 pixels wide).</summary>
    public static IReadOnlyList<byte[]> RenderImages(PrintLetter letter, PrintStationery stationery, int dpi = 96)
    {
        RenderingSetup.Configure();
        return [.. Build(letter, stationery).GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = dpi })];
    }

    private static IDocument Build(PrintLetter letter, PrintStationery stationery)
    {
        ArgumentNullException.ThrowIfNull(letter);
        ArgumentNullException.ThrowIfNull(stationery);
        if (letter.Rows.Any(r => r.Count != letter.Columns.Count) || letter.Sections.SelectMany(s => s.Tables).Any(t => t.Rows.Any(r => r.Count != t.Columns.Count)))
        {
            throw new ArgumentException("Every row has a value for every column.", nameof(letter));
        }

        // the line in handwriting ("Danke!") thanks for an order; under a dunning letter it would mock
        stationery = stationery with { Signature = null };
        var labels = PrintLabels.For(letter.Language);
        var accent = LetterFrame.Accent(stationery);
        var design = DocumentDesigns.Of(stationery.Design);
        return Document.Create(container => container.Page(page =>
        {
            LetterFrame.Page(page, stationery, labels, null);
            page.Content().Column(col =>
            {
                LetterFrame.Head(col, stationery, letter.RecipientLines, side => DocumentPdf.TitleAndFacts(side, letter.Title, letter.Facts));
                if (!string.IsNullOrWhiteSpace(letter.Subject))
                {
                    col.Item().PaddingTop(10, Unit.Millimetre).Text(letter.Subject.Trim()).SemiBold().FontSize(11);
                }

                if (!string.IsNullOrWhiteSpace(letter.Text))
                {
                    col.Item().PaddingTop(string.IsNullOrWhiteSpace(letter.Subject) ? 10 : 3, Unit.Millimetre).Text(letter.Text.Trim());
                }

                if (letter.Columns.Count > 0)
                {
                    col.Item().PaddingTop(6, Unit.Millimetre).Element(c => Table(c, letter.Columns, letter.Rows, design, accent));
                }

                if (letter.Sums.Count > 0)
                {
                    col.Item().PaddingTop(4, Unit.Millimetre).ShowEntire().AlignRight().Width(85, Unit.Millimetre).Column(sums =>
                    {
                        foreach (var sum in letter.Sums)
                        {
                            if (sum.Strong)
                            {
                                DocumentPdf.Grand(sums, sum.Label, sum.Value, design, accent);
                            }
                            else
                            {
                                DocumentPdf.Row(sums, sum.Label, sum.Value);
                            }
                        }
                    });
                }

                foreach (var section in letter.Sections)
                {
                    Section(col, section, design, accent);
                }

                DocumentPdf.Closing(col, letter.ClosingText, stationery, accent);
            });
        }))
        .WithMetadata(new DocumentMetadata
        {
            Title = $"{letter.Title} {letter.Number}".Trim(),
            Author = stationery.CompanyName,
            Subject = letter.Title,
            Creator = "MatBiz",
            Language = DocFmt.For(letter.Language).Culture.Name,
        });
    }

    private static void Section(ColumnDescriptor col, PrintSection section, string design, string accent)
    {
        // a heading never stands alone at the foot of a page
        col.Item().PaddingTop(8, Unit.Millimetre).EnsureSpace(70).Text(section.Heading).SemiBold().FontSize(12);
        if (!string.IsNullOrWhiteSpace(section.Text))
        {
            col.Item().PaddingTop(2, Unit.Millimetre).Text(section.Text.Trim());
        }

        foreach (var table in section.Tables)
        {
            col.Item().PaddingTop(3, Unit.Millimetre).Element(c => Table(c, table.Columns, table.Rows, design, accent));
        }

        if (!string.IsNullOrWhiteSpace(section.Closing))
        {
            col.Item().PaddingTop(3, Unit.Millimetre).Text(section.Closing.Trim());
        }
    }

    private static void Table(IContainer container, IReadOnlyList<PrintLetterColumn> columns, IReadOnlyList<IReadOnlyList<string>> rows, string design, string accent) =>
        (design == DocumentDesigns.Accent ? container.Border(0.5f).BorderColor(LetterFrame.Line) : container).Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                foreach (var column in columns)
                {
                    c.RelativeColumn(column.Weight);
                }
            });

            // one cell over all columns, as in the positions of a document: one area without seams
            table.Header(h => h.Cell().ColumnSpan((uint)columns.Count).Element(c => DocumentPdf.HeadCell(c, design, accent)).Row(r =>
            {
                foreach (var column in columns)
                {
                    var cell = r.RelativeItem(column.Weight).PaddingHorizontal(1.5f, Unit.Millimetre);
                    (column.Right ? cell.AlignRight() : cell).Text(column.Heading);
                }
            }));

            foreach (var row in rows)
            {
                for (var i = 0; i < row.Count; i++)
                {
                    var cell = table.Cell().Element(DocumentPdf.BodyCell);
                    (columns[i].Right ? cell.AlignRight() : cell).Text(row[i]);
                }
            }
        });
}
