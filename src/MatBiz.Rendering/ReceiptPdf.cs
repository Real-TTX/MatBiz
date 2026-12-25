using QuestPDF.Elements;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MatBiz.Rendering;

/// <summary>
/// What makes a document a receipt of a till (E-10): it is drawn on a roll 80 mm wide instead of a letter, as long as it is. Every value is ready to print; what is sold and its
/// tax come from the rest of the <see cref="PrintDocument"/>.
/// </summary>
public sealed record PrintReceipt
{
    /// <summary>The lines under the name of the company (address, tax number).</summary>
    public IReadOnlyList<string> Header { get; init; } = [];

    /// <summary>How it was paid, and the change.</summary>
    public IReadOnlyList<PrintFact> Payments { get; init; } = [];

    /// <summary>A line in a frame at the top and at the bottom: the receipt is only practice. Null for none.</summary>
    public string? Notice { get; init; }

    /// <summary>What a technical security device asks for, line by line.</summary>
    public IReadOnlyList<string> Signature { get; init; } = [];

    /// <summary>The last words ("Vielen Dank").</summary>
    public string? Footer { get; init; }
}

/// <summary>Draws a receipt (<see cref="PrintDocument.Receipt"/>) on one page without an end, 80 mm wide with 72 mm printed: what printers of tills take.</summary>
internal static class ReceiptPdf
{
    /// <summary>The width of the roll (mm).</summary>
    public const float Width = 80;

    /// <summary>What a printer leaves white on each side (mm).</summary>
    public const float Side = 4;

    public static void Draw(PageDescriptor page, PrintDocument doc, PrintReceipt receipt, PrintStationery stationery, PrintLabels labels, DocFmt fmt, Predicate<ShowIfContext>? shows, IDynamicComponent everyPass)
    {
        page.ContinuousSize(Width, Unit.Millimetre);
        page.MarginHorizontal(Side, Unit.Millimetre);
        page.MarginVertical(5, Unit.Millimetre);
        page.DefaultTextStyle(t => t.FontSize(8.5f).FontColor(Colors.Black).LineHeight(1.2f));
        (shows is null ? page.Content() : page.Content().ShowIf(shows)).Column(col =>
        {
            if (shows is not null)
            {
                col.Item().Dynamic(everyPass);
            }

            Notice(col, receipt.Notice);
            if (stationery.CompanyName.Length > 0)
            {
                col.Item().AlignCenter().Text(stationery.CompanyName).Bold().FontSize(11);
            }

            foreach (var line in receipt.Header.Where(l => !string.IsNullOrWhiteSpace(l)))
            {
                col.Item().AlignCenter().Text(line.Trim());
            }

            Rule(col);
            col.Item().Text(doc.Title).Bold().FontSize(10);
            foreach (var fact in doc.Facts)
            {
                Row(col, fact.Label, fact.Value);
            }

            Rule(col);
            foreach (var line in doc.Lines)
            {
                Line(col, doc, line, fmt);
            }

            Rule(col);
            Sums(col, doc, labels, fmt);
            if (receipt.Payments.Count > 0)
            {
                Rule(col);
                foreach (var payment in receipt.Payments)
                {
                    Row(col, payment.Label, payment.Value);
                }
            }

            foreach (var note in doc.TaxNotes.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.Ordinal))
            {
                col.Item().PaddingTop(4).Text(note).FontSize(7.5f);
            }

            if (receipt.Signature.Count > 0)
            {
                Rule(col);
                foreach (var line in receipt.Signature)
                {
                    col.Item().Text(line).FontSize(7);
                }
            }

            if (!string.IsNullOrWhiteSpace(receipt.Footer))
            {
                col.Item().PaddingTop(6).AlignCenter().Text(t =>
                {
                    t.AlignCenter();
                    t.Span(receipt.Footer.Trim());
                });
            }

            Notice(col, receipt.Notice, below: true);
        });
    }

    private static void Notice(ColumnDescriptor col, string? notice, bool below = false)
    {
        if (!string.IsNullOrWhiteSpace(notice))
        {
            (below ? col.Item().PaddingTop(6) : col.Item().PaddingBottom(6)).Border(1).Padding(4).AlignCenter().Text(notice.Trim()).Bold().FontSize(9);
        }
    }

    private static void Rule(ColumnDescriptor col) => col.Item().PaddingVertical(4).LineHorizontal(0.6f).LineColor(Colors.Black);

    private static void Row(ColumnDescriptor col, string label, string value, bool strong = false) => col.Item().Row(r =>
    {
        var (left, right) = (r.RelativeItem().Text(label), r.AutoItem().MaxWidth(44, Unit.Millimetre).AlignRight().Text(value));
        if (strong)
        {
            left.Bold().FontSize(11);
            right.Bold().FontSize(11);
        }
    });

    private static void Line(ColumnDescriptor col, PrintDocument doc, PrintLine line, DocFmt fmt)
    {
        if (line.IsText)
        {
            col.Item().Text(line.Name);
            return;
        }

        // the name with the amount beside it; how it came about below, when there is something to say
        col.Item().PaddingTop(1.5f).Row(r =>
        {
            r.RelativeItem().PaddingRight(4).Text(line.Name);
            r.AutoItem().Text(fmt.Money(line.Amount, doc.Currency));
        });
        var unit = string.IsNullOrWhiteSpace(line.Unit) ? string.Empty : " " + line.Unit;
        var how = line.Quantity == 1m && line.DiscountPercent == 0m ? null : $"{fmt.Quantity(line.Quantity)}{unit} \u00d7 {fmt.Price(line.UnitPrice, doc.Currency)}";
        if (line.DiscountPercent != 0m)
        {
            how += $"  \u2212{fmt.Percent(line.DiscountPercent)} %";
        }

        var rate = doc.Totals.TaxLines.Count > 1 ? line.TaxMark ?? fmt.Percent(line.TaxPercent) + " %" : null;
        if (how is not null || rate is not null)
        {
            col.Item().Row(r =>
            {
                r.RelativeItem().Text(how ?? string.Empty).FontSize(7.5f);
                r.AutoItem().Text(rate ?? string.Empty).FontSize(7.5f);
            });
        }

        foreach (var note in line.Notes)
        {
            col.Item().Text(note).FontSize(7.5f);
        }
    }

    private static void Sums(ColumnDescriptor col, PrintDocument doc, PrintLabels labels, DocFmt fmt)
    {
        var totals = doc.Totals;
        string Money(decimal amount) => fmt.Money(amount, doc.Currency);
        if (totals.Rounding != 0m)
        {
            Row(col, labels.GrandTotal, Money(totals.Gross));
            Row(col, labels.Rounding, Money(totals.Rounding));
        }

        Row(col, totals.Rounding != 0m ? labels.Payable : labels.GrandTotal, Money(totals.Gross + totals.Rounding), strong: true);
        col.Item().PaddingTop(3);
        foreach (var tax in totals.TaxLines)
        {
            Row(col, $"{tax.Label ?? doc.TaxName ?? labels.Vat} {fmt.Percent(tax.Percent)} % {labels.TaxOn} {Money(tax.Net)}", Money(tax.Tax));
        }
    }
}
