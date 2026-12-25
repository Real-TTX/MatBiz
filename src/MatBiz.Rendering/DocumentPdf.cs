using QuestPDF.Elements;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MatBiz.Rendering;

/// <summary>One page of a document as an image (<see cref="DocumentPdf.RenderPage"/>).</summary>
/// <param name="Png">The page; null when the document has no such page.</param>
/// <param name="Pages">How many pages the document has.</param>
public sealed record PageImage(byte[]? Png, int Pages);

/// <summary>The first pages of a document as images (<see cref="DocumentPdf.RenderPages"/>).</summary>
/// <param name="Png">The pages, the first one first.</param>
/// <param name="Pages">How many pages the document has.</param>
public sealed record PageImages(IReadOnlyList<byte[]> Png, int Pages);

/// <summary>
/// Draws a document as an A4 PDF (taken over from MatBill's <c>InvoicePdf</c>): the frame of <see cref="LetterFrame"/> (logo, address in the
/// window, footer), title and facts beside the address, subject and introduction, the positions, the totals, the notes of the tax cases, the
/// terms, the closing text with the signature and the fields to sign. Nothing is computed here: every sum comes in <see cref="PrintTotals"/>.
/// </summary>
public static class DocumentPdf
{
    /// <summary>The height of the head (mm); see <see cref="LetterFrame.HeadHeight"/>.</summary>
    public const float HeadHeight = LetterFrame.HeadHeight;

    /// <summary>Between the head and the sender line (mm); see <see cref="LetterFrame.AddressGap"/>.</summary>
    public const float AddressGap = LetterFrame.AddressGap;

    // PDFs drawn at the same moment sometimes lose the text behind the letters of a font (QuestPDF 2025.12.4): the page looks right, but nobody can
    // search or copy it, and an issued document stays like that. One at a time never does; pictures of pages are not affected.
    private static readonly Lock OneAtATime = new();

    /// <summary>The PDF; with <paramref name="pdfA"/> it is PDF/A-3b, the archive format a ZUGFeRD e-invoice is made of (V-08 adds the XML).</summary>
    public static byte[] Render(PrintDocument document, PrintStationery stationery, bool pdfA = false)
    {
        RenderingSetup.Configure();
        return Write(Build(document, stationery, pdfA));
    }

    /// <summary>The bytes of <paramref name="pdf"/>, one PDF at a time in the whole app (a document or a letter).</summary>
    internal static byte[] Write(IDocument pdf)
    {
        lock (OneAtATime)
        {
            return pdf.GeneratePdf();
        }
    }

    /// <summary>The pages as PNG images (<paramref name="dpi"/> 96: an A4 page is 794 pixels wide).</summary>
    public static IReadOnlyList<byte[]> RenderImages(PrintDocument document, PrintStationery stationery, int dpi = 96)
    {
        RenderingSetup.Configure();
        return [.. Build(document, stationery, false).GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = dpi })];
    }

    /// <summary>
    /// Page <paramref name="page"/> (from 1) as a PNG image and how many pages the document has. Unlike <see cref="RenderImages"/> no page after
    /// it is made into an image, and none at all when the document has no such page (<see cref="PageImage.Png"/> is null then).
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled; it is looked at on every page.</exception>
    public static PageImage RenderPage(PrintDocument document, PrintStationery stationery, int page, int dpi = 96, CancellationToken ct = default)
    {
        var (images, pages) = Draw(document, stationery, total => page <= total ? page : 0, dpi, ct);
        return new PageImage(page >= 1 && page <= pages ? images[page - 1] : null, pages);
    }

    /// <summary>
    /// The first pages as PNG images, at most <paramref name="most"/> of them, and how many pages the document has. No page after them is made into an image.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled; it is looked at on every page.</exception>
    public static PageImages RenderPages(PrintDocument document, PrintStationery stationery, int most, int dpi = 96, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(most, 1);
        var (images, pages) = Draw(document, stationery, _ => most, dpi, ct);
        return new PageImages([.. images.Take(Math.Min(most, pages))], pages);
    }

    /// <summary>The images up to the page <paramref name="last"/> says when it knows how many there are, and how many there are.</summary>
    private static (List<byte[]> Images, int Pages) Draw(PrintDocument document, PrintStationery stationery, Func<int, int> last, int dpi, CancellationToken ct)
    {
        RenderingSetup.Configure();
        var pages = 0;
        var images = Build(document, stationery, false, Shows)
            .GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = dpi })
            .ToList();
        return (images, pages);

        // the pages are laid out twice: first to count them (no total yet, nothing is made into an image), then to draw them
        bool Shows(ShowIfContext context)
        {
            ct.ThrowIfCancellationRequested();
            if (context.TotalPages is not { } total)
            {
                return true;
            }

            pages = total;
            return context.PageNumber <= last(total);
        }
    }

    /// <summary>The SVG of a logo as the PDF draws it (<see cref="LetterFrame.SvgForPdf"/>).</summary>
    public static string SvgForPdf(string svg) => LetterFrame.SvgForPdf(svg);

    /// <summary>Draws nothing. QuestPDF keeps the layout of the first pass for the second one unless a part is dynamic: with it <c>shows</c> is asked in both.</summary>
    private sealed class EveryPass : IDynamicComponent
    {
        public DynamicComponentComposeResult Compose(DynamicContext context) =>
            new() { Content = context.CreateElement(_ => { }), HasMoreContent = false };
    }

    /// <param name="doc">What to draw.</param>
    /// <param name="stationery">On what.</param>
    /// <param name="pdfA">Whether as PDF/A-3b.</param>
    /// <param name="shows">Whether a page is drawn; the document ends at the first one that is not. Null draws all.</param>
    private static IDocument Build(PrintDocument doc, PrintStationery stationery, bool pdfA, Predicate<ShowIfContext>? shows = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(stationery);
        var labels = PrintLabels.For(doc.Language);
        var fmt = DocFmt.For(doc.Language);
        var accent = LetterFrame.Accent(stationery);
        var design = DocumentDesigns.Of(stationery.Design);
        return Document.Create(container =>
        {
            if (doc.Receipt is { } receipt)
            {
                container.Page(page => ReceiptPdf.Draw(page, doc, receipt, stationery, labels, fmt, shows, new EveryPass()));
                return;
            }

            container.Page(page => Letter(page, doc, stationery, labels, fmt, design, accent, shows));

            // the Swiss payment part (X-04): a page of its own, the part at its bottom
            if (doc.SwissQrBill is { } bill)
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(0);
                    (shows is null ? page.Content() : page.Content().ShowIf(shows)).AlignBottom().Element(c => SwissQrBills.Draw(c, bill, labels, fmt));
                });
            }
        })
        .WithMetadata(new DocumentMetadata
        {
            Title = $"{doc.Title} {doc.Number}".Trim(),
            Author = stationery.CompanyName,
            Subject = doc.Title,
            Creator = "MatBiz",
            Language = fmt.Culture.Name,
        })
        .WithSettings(pdfA ? new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_3B } : new DocumentSettings());
    }

    /// <summary>The most a value of a fact takes of the column beside the address (76 mm); a longer one wraps, and the label keeps its room.</summary>
    private const float FactWidth = 55;

    /// <summary>The most a signature takes of the line beside the closing text (170 mm); a longer one wraps.</summary>
    private const float SignatureWidth = 80;

    private static void Letter(
        PageDescriptor page, PrintDocument doc, PrintStationery stationery, PrintLabels labels, DocFmt fmt, string design, string accent, Predicate<ShowIfContext>? shows)
    {
        LetterFrame.Page(page, stationery, labels, doc.Stamp);
        (shows is null ? page.Content() : page.Content().ShowIf(shows)).Column(col =>
        {
            if (shows is not null)
            {
                col.Item().Dynamic(new EveryPass());
            }

            LetterFrame.Head(col, stationery, doc.RecipientLines, side => TitleAndFacts(side, doc.Title, doc.Facts));

            if (!string.IsNullOrWhiteSpace(doc.Subject))
            {
                col.Item().PaddingTop(10, Unit.Millimetre).Text(doc.Subject.Trim()).SemiBold().FontSize(11);
            }

            if (!string.IsNullOrWhiteSpace(doc.IntroText))
            {
                col.Item().PaddingTop(string.IsNullOrWhiteSpace(doc.Subject) ? 10 : 3, Unit.Millimetre).Text(doc.IntroText.Trim());
            }

            if (doc.Lines.Count > 0)
            {
                col.Item().PaddingTop(6, Unit.Millimetre).Element(c => Positions(c, doc, labels, fmt, design, accent));
            }

            if (doc.ShowPrices)
            {
                col.Item().PaddingTop(4, Unit.Millimetre).AlignRight().Width(85, Unit.Millimetre).Element(c => Totals(c, doc, labels, fmt, design, accent));
            }

            foreach (var note in doc.TaxNotes.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.Ordinal))
            {
                col.Item().PaddingTop(3, Unit.Millimetre).Text(note).FontSize(8.5f).FontColor(LetterFrame.Muted);
            }

            Terms(col, doc, labels, fmt, design, accent);
            Closing(col, doc.ClosingText, stationery, accent);
            SignatureFields(col, doc);
        });
    }

    /// <summary>The title and the facts beside the address.</summary>
    internal static void TitleAndFacts(ColumnDescriptor col, string title, IReadOnlyList<PrintFact> facts)
    {
        col.Item().Text(title.Length == 0 ? " " : title).FontSize(20).Bold();
        col.Item().PaddingTop(3, Unit.Millimetre);
        foreach (var fact in facts)
        {
            col.Item().PaddingVertical(1.5f).Row(r =>
            {
                r.RelativeItem().Text(fact.Label).FontColor(LetterFrame.Muted);
                r.AutoItem().MaxWidth(FactWidth, Unit.Millimetre).AlignRight().Text(fact.Value).SemiBold();
            });
        }
    }

    /// <summary>A column of the positions: its share of the width, heading, whether it is right-aligned and its value of a position.</summary>
    private sealed record Column(float Weight, string Heading, bool Right, Func<PrintLine, string> Value);

    private static List<Column> Columns(PrintDocument doc, PrintLabels labels, DocFmt fmt)
    {
        var items = doc.Lines.Where(l => !l.IsText).ToList();
        var columns = new List<Column>
        {
            new(0.8f, labels.Position, false, l => fmt.Integer(l.Position)),
            new(5, doc.LinesTitle is { Length: > 0 } title ? title : labels.Description, false, _ => string.Empty),
            new(1.6f, labels.Quantity, true, l => string.Join(" ", new[] { fmt.Quantity(l.Quantity), l.Unit }.Where(p => !string.IsNullOrWhiteSpace(p)))),
        };
        if (!doc.ShowPrices)
        {
            return columns;
        }

        columns.Add(new(1.9f, doc.PricesGross ? labels.UnitPriceGross : labels.UnitPriceNet, true, l => fmt.Price(l.UnitPrice, doc.Currency)));
        if (items.Any(l => l.DiscountPercent != 0m))
        {
            columns.Add(new(1.1f, labels.Discount, true, l => l.DiscountPercent == 0m ? string.Empty : fmt.Percent(l.DiscountPercent) + " %"));
        }

        if (HasTaxColumn(items))
        {
            columns.Add(new(1f, doc.TaxName ?? labels.TaxRate, true, l => l.TaxMark ?? fmt.Percent(l.TaxPercent) + " %"));
        }

        columns.Add(new(1.9f, doc.PricesGross ? labels.AmountGross : labels.AmountNet, true, l => fmt.Money(l.Amount, doc.Currency)));
        return columns;
    }

    /// <summary>Whether the rates have a column: they differ, or some positions have a rate and others a mark in its place. With marks only there is no tax to name.</summary>
    private static bool HasTaxColumn(IReadOnlyList<PrintLine> items) =>
        items.Any(l => l.TaxMark is null) && (items.Any(l => l.TaxMark is not null) || items.Select(l => l.TaxPercent).Distinct().Count() > 1);

    private static void Positions(IContainer container, PrintDocument doc, PrintLabels labels, DocFmt fmt, string design, string accent)
    {
        var columns = Columns(doc, labels, fmt);
        var marked = doc.ShowPrices && !HasTaxColumn([.. doc.Lines.Where(l => !l.IsText)]);
        (design == DocumentDesigns.Accent ? container.Border(0.5f).BorderColor(LetterFrame.Line) : container).Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                foreach (var column in columns)
                {
                    c.RelativeColumn(column.Weight);
                }
            });

            // the heading is one cell over all columns with a row of the same widths: one area (or one line) without seams between the columns
            table.Header(h => h.Cell().ColumnSpan((uint)columns.Count).Element(c => HeadCell(c, design, accent)).Row(r =>
            {
                foreach (var column in columns)
                {
                    var cell = r.RelativeItem(column.Weight).PaddingHorizontal(1.5f, Unit.Millimetre);
                    (column.Right ? cell.AlignRight() : cell).Text(column.Heading);
                }
            }));

            foreach (var line in doc.Lines)
            {
                if (line.IsText)
                {
                    table.Cell().ColumnSpan((uint)columns.Count).Element(BodyCell).Element(c => LineText(c, line, bold: false, null, null));
                    continue;
                }

                for (var i = 0; i < columns.Count; i++)
                {
                    var column = columns[i];
                    var cell = table.Cell().Element(BodyCell);
                    if (i == 1)
                    {
                        cell.Element(c => LineText(c, line, bold: true, doc.ShowItemNumbers ? line.ItemNumber : null, marked ? line.TaxMark : null));
                    }
                    else
                    {
                        (column.Right ? cell.AlignRight() : cell).Text(column.Value(line));
                    }
                }
            }
        });
    }

    /// <summary>The text of a position: its name, with the number of the item when it is asked for, the description, the notes of the extensions and the tax mark under it.</summary>
    private static void LineText(IContainer container, PrintLine line, bool bold, string? itemNumber, string? taxMark) =>
        container.Column(c =>
        {
            c.Item().Text(t =>
            {
                var name = t.Span(line.Name);
                if (bold)
                {
                    name.SemiBold();
                }

                if (!string.IsNullOrWhiteSpace(itemNumber))
                {
                    t.Span("   " + itemNumber.Trim()).FontSize(8.5f).FontColor(LetterFrame.Muted);
                }
            });

            if (!string.IsNullOrWhiteSpace(line.Description))
            {
                c.Item().Text(line.Description.Trim()).FontSize(8.5f).FontColor(LetterFrame.Muted);
            }

            foreach (var note in line.Notes.Append(taxMark).OfType<string>().Where(n => !string.IsNullOrWhiteSpace(n)))
            {
                c.Item().Text(note.Trim()).FontSize(8f).FontColor(LetterFrame.Muted);
            }
        });

    /// <summary>The heading of the positions: grey (classic), a line under it (lines), the accent with white letters (accent).</summary>
    internal static IContainer HeadCell(IContainer c, string design, string accent)
        => (design switch
        {
            DocumentDesigns.Lines => c.BorderBottom(1).BorderColor(LetterFrame.Ink),
            DocumentDesigns.Accent => c.Background(accent),
            _ => c.Background(LetterFrame.Soft),
        })
        .PaddingVertical(2.5f, Unit.Millimetre)
        .DefaultTextStyle(x => x.SemiBold().FontSize(8.5f).FontColor(design == DocumentDesigns.Accent ? Colors.White : LetterFrame.Ink));

    /// <summary>A cell of the positions.</summary>
    internal static IContainer BodyCell(IContainer c)
        => c.BorderBottom(0.5f).BorderColor(LetterFrame.Line).PaddingVertical(2.5f, Unit.Millimetre).PaddingHorizontal(1.5f, Unit.Millimetre);

    /// <summary>
    /// The totals. Net prices: the net amount (after a discount of the document: subtotal, discount, net amount), one line per tax case and rate,
    /// the total. Gross prices: subtotal and discount when there is one, the total, then the tax included in it, one line per case and rate. With positions on
    /// which no tax may be stated (<see cref="PrintTotals.HasUnstatedTax"/>) no net amount stands there, and every tax line says what it is on.
    /// </summary>
    private static void Totals(IContainer container, PrintDocument doc, PrintLabels labels, DocFmt fmt, string design, string accent)
    {
        var totals = doc.Totals;
        var money = (decimal amount) => fmt.Money(amount, doc.Currency);
        var several = totals.TaxLines.Count > 1 || totals.HasUnstatedTax;
        string TaxLabel(PrintTaxLine t, string word) =>
            $"{t.Label ?? word} {fmt.Percent(t.Percent)} %" + (several || doc.PricesGross ? $" {labels.TaxOn} {money(t.Net)}" : string.Empty);

        container.Column(col =>
        {
            if (totals.Discount != 0m)
            {
                Row(col, labels.Subtotal, money(totals.LinesTotal));
                var discount = totals.DiscountLabel is { Length: > 0 } own ? own : labels.Discount;
                if (totals.DiscountPercent is { } percent && percent != 0m)
                {
                    discount += $" ({fmt.Percent(percent)} %)";
                }

                Row(col, discount, money(-totals.Discount));
            }

            if (!doc.PricesGross)
            {
                if (!totals.HasUnstatedTax)
                {
                    Row(col, labels.NetTotal, money(totals.Net));
                }
                else if (totals.TaxLines.Count > 0 && totals.Discount == 0m)
                {
                    Row(col, labels.Subtotal, money(totals.LinesTotal));
                }

                foreach (var tax in totals.TaxLines)
                {
                    Row(col, TaxLabel(tax, doc.TaxName ?? labels.Vat), money(tax.Tax));
                }
            }

            // the rounding of the amount to pay (CHF to 0.05, X-04): the total and the rounding first, the amount to pay is the big line
            var rounded = totals.Rounding != 0m;
            if (rounded)
            {
                Row(col, labels.GrandTotal, money(totals.Gross));
                Row(col, labels.Rounding, money(totals.Rounding));
            }

            Grand(col, rounded ? labels.Payable : labels.GrandTotal, money(totals.Gross + totals.Rounding), design, accent);

            if (doc.PricesGross && (!totals.HasUnstatedTax || totals.TaxLines.Count > 0))
            {
                col.Item().PaddingTop(1.5f, Unit.Millimetre);
                if (!totals.HasUnstatedTax)
                {
                    Row(col, labels.NetTotal, money(totals.Net), small: true);
                }

                foreach (var tax in totals.TaxLines)
                {
                    Row(col, TaxLabel(tax, doc.TaxName is { } name ? labels.VatIncludedOf.Replace("{Tax}", name, StringComparison.Ordinal) : labels.VatIncluded), money(tax.Tax), small: true);
                }
            }
        });
    }

    /// <summary>The total: under a grey line (classic), between two lines of ink (lines), white on the accent (accent).</summary>
    internal static void Grand(ColumnDescriptor col, string label, string value, string design, string accent)
    {
        var grand = col.Item().PaddingTop(2, Unit.Millimetre);
        grand = design switch
        {
            DocumentDesigns.Lines => grand.BorderTop(1).BorderBottom(1).BorderColor(LetterFrame.Ink).PaddingVertical(2, Unit.Millimetre),
            DocumentDesigns.Accent => grand.Background(accent).PaddingVertical(2, Unit.Millimetre).PaddingHorizontal(2, Unit.Millimetre),
            _ => grand.BorderTop(1).BorderColor("#cbd5e1").PaddingTop(2, Unit.Millimetre),
        };
        var onAccent = design == DocumentDesigns.Accent;
        grand.Row(r =>
        {
            r.RelativeItem().AlignBottom().Text(label).Bold().FontSize(11).FontColor(onAccent ? Colors.White : LetterFrame.Ink);
            r.AutoItem().Text(value).Bold().FontSize(15).FontColor(onAccent ? Colors.White : accent);
        });
    }

    /// <summary>A line of the sums.</summary>
    internal static void Row(ColumnDescriptor col, string label, string value, bool small = false)
        => col.Item().PaddingVertical(1.2f).Row(r =>
        {
            var left = r.RelativeItem().Text(label).FontColor(small ? LetterFrame.Muted : "#374151");
            var right = r.AutoItem().Text(value);
            if (small)
            {
                left.FontSize(8.5f);
                right.FontSize(8.5f).FontColor(LetterFrame.Muted);
            }
        });

    /// <summary>The box of the terms (with the line of the cash discount): grey (classic), between lines (lines), with a bar in the accent (accent).</summary>
    private static void Terms(ColumnDescriptor col, PrintDocument doc, PrintLabels labels, DocFmt fmt, string design, string accent)
    {
        var cash = doc.ShowPrices && doc.Totals.CashDiscount is { } c ? PrintTexts.CashDiscount(c, doc.Currency, labels, fmt) : null;
        if (string.IsNullOrWhiteSpace(doc.Terms) && cash is null)
        {
            return;
        }

        var box = col.Item().PaddingTop(8, Unit.Millimetre);
        box = design switch
        {
            DocumentDesigns.Lines => box.BorderTop(0.5f).BorderBottom(0.5f).BorderColor(LetterFrame.Line).PaddingVertical(3, Unit.Millimetre),
            DocumentDesigns.Accent => box.BorderLeft(1.2f, Unit.Millimetre).BorderColor(accent).Background(LetterFrame.Soft).Padding(4, Unit.Millimetre),
            _ => box.Background(LetterFrame.Soft).Padding(4, Unit.Millimetre),
        };
        box.Column(inner =>
        {
            inner.Item().Text(doc.TermsTitle ?? labels.TermsTitle).SemiBold();
            if (!string.IsNullOrWhiteSpace(doc.Terms))
            {
                inner.Item().PaddingTop(2).Text(doc.Terms.Trim()).FontColor("#374151");
            }

            if (cash is not null)
            {
                inner.Item().PaddingTop(2).Text(cash).FontColor("#374151");
            }
        });
    }

    /// <summary>The closing text with the signature beside it.</summary>
    internal static void Closing(ColumnDescriptor col, string? text, PrintStationery stationery, string accent)
    {
        if (string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(stationery.Signature))
        {
            return;
        }

        col.Item().PaddingTop(8, Unit.Millimetre).Row(row =>
        {
            row.RelativeItem().Text((text ?? string.Empty).Trim());
            if (!string.IsNullOrWhiteSpace(stationery.Signature))
            {
                row.AutoItem().MaxWidth(SignatureWidth, Unit.Millimetre).AlignBottom().Text(stationery.Signature).Italic().FontSize(16).FontColor(accent);
            }
        });
    }

    /// <summary>The fields to sign: a line each with its label under it, side by side ("Datum", "Unterschrift").</summary>
    private static void SignatureFields(ColumnDescriptor col, PrintDocument doc)
    {
        var fields = doc.SignatureFields.Where(f => !string.IsNullOrWhiteSpace(f)).ToList();
        if (fields.Count == 0)
        {
            return;
        }

        col.Item().PaddingTop(10, Unit.Millimetre).ShowEntire().Column(block =>
        {
            if (!string.IsNullOrWhiteSpace(doc.SignatureTitle))
            {
                block.Item().Text(doc.SignatureTitle.Trim()).SemiBold();
            }

            block.Item().PaddingTop(12, Unit.Millimetre).Row(row =>
            {
                row.Spacing(10, Unit.Millimetre);
                foreach (var field in fields)
                {
                    row.RelativeItem().BorderTop(0.6f).BorderColor(LetterFrame.Ink).PaddingTop(1.5f).Text(field.Trim()).FontSize(8.5f).FontColor(LetterFrame.Muted);
                }
            });
        });
    }
}
