using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MatBiz.Rendering;

/// <summary>
/// The frame of every letter of a company (a document, later a reminder; V-10): the page (A4, margins, font, stamp behind the content), the
/// head with the logo in a fixed height, the address in the window of the envelope after DIN 5008 B (sender line 50 mm from the top, the
/// recipient under it, 45 to 90 mm, from 20 mm on the left) with a column beside it, and the footer with the columns of the company and the page
/// number on every page.
/// </summary>
public static class LetterFrame
{
    /// <summary>The ink of the text.</summary>
    public const string Ink = "#1f2937";

    /// <summary>The grey of labels and small print.</summary>
    public const string Muted = "#6b7280";

    /// <summary>The colour of fine lines.</summary>
    public const string Line = "#e5e7eb";

    /// <summary>The grey of areas (the heading of the positions, the box of the terms).</summary>
    public const string Soft = "#f5f6f8";

    /// <summary>The height of the head (mm): the largest logo has room in it, and with the top margin of 15 mm the address begins at the window.</summary>
    public const float HeadHeight = 30;

    /// <summary>Between the head and the sender line (mm): the sender line stands 50 mm from the top, 5 mm into the window (45 to 90 mm).</summary>
    public const float AddressGap = 5;

    /// <summary>The room for the sender line and the recipient (mm): from 50 mm down to the end of the window at 90 mm; more lines than seven are drawn smaller.</summary>
    public const float AddressHeight = 39.5f;

    /// <summary>The left and right margin (mm): the address begins at 20 mm, where the window does.</summary>
    public const float SideMargin = 20;

    /// <summary>The top margin (mm).</summary>
    public const float TopMargin = 15;

    /// <summary>The accent of <paramref name="stationery"/>, or the default when it is no colour.</summary>
    public static string Accent(PrintStationery stationery)
    {
        ArgumentNullException.ThrowIfNull(stationery);
        return DocumentDesigns.IsColour(stationery.AccentColor) ? stationery.AccentColor : DocumentDesigns.DefaultAccent;
    }

    /// <summary>
    /// Sets up <paramref name="page"/>: A4, the margins, the default text, <paramref name="stamp"/> across the page behind the content (light, so the
    /// text stays readable) and the footer. The caller fills <c>page.Content()</c> and starts it with <see cref="Head"/>.
    /// </summary>
    public static void Page(PageDescriptor page, PrintStationery stationery, PrintLabels labels, string? stamp)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(stationery);
        ArgumentNullException.ThrowIfNull(labels);
        page.Size(PageSizes.A4);
        page.MarginHorizontal(SideMargin, Unit.Millimetre);
        page.MarginTop(TopMargin, Unit.Millimetre);
        page.MarginBottom(12, Unit.Millimetre);
        page.PageColor(Colors.White);
        page.DefaultTextStyle(x => x.FontSize(9.5f).FontColor(Ink).LineHeight(1.35f));
        if (!string.IsNullOrWhiteSpace(stamp))
        {
            page.Background().AlignCenter().AlignMiddle().Rotate(-30).Text(stamp).FontSize(64).Bold().FontColor("#f1f2f5");
        }

        page.Footer().Element(c => Footer(c, stationery, labels));
    }

    /// <summary>
    /// The head (the logo, or the name, where the layout says, in a fixed height) and under it the address in the window: the sender line, the
    /// lines of <paramref name="recipient"/>, and <paramref name="beside"/> to the right of it (title and facts of a document).
    /// </summary>
    public static void Head(ColumnDescriptor column, PrintStationery stationery, IReadOnlyList<string> recipient, Action<ColumnDescriptor>? beside = null)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(stationery);
        ArgumentNullException.ThrowIfNull(recipient);

        // a fixed height: the address stands in the window whatever the size of the logo
        column.Item().Height(HeadHeight, Unit.Millimetre).Element(c => Logo(c, stationery));
        column.Item().PaddingTop(AddressGap, Unit.Millimetre).Row(row =>
        {
            row.RelativeItem(1.1f).MaxHeight(AddressHeight, Unit.Millimetre).ScaleToFit().Column(col =>
            {
                col.Item().Text(stationery.SenderLine.Length == 0 ? " " : stationery.SenderLine).FontSize(7).FontColor(Muted).Underline();
                col.Item().PaddingTop(3);
                foreach (var line in recipient)
                {
                    col.Item().Text(line);
                }
            });

            row.ConstantItem(10, Unit.Millimetre);
            row.RelativeItem().Column(col => beside?.Invoke(col));
        });
    }

    /// <summary>The footer: a short line in the accent, the columns of the company side by side, the page number under the last one.</summary>
    public static void Footer(IContainer container, PrintStationery stationery, PrintLabels labels)
    {
        ArgumentNullException.ThrowIfNull(container);
        ArgumentNullException.ThrowIfNull(stationery);
        ArgumentNullException.ThrowIfNull(labels);
        container.Column(col =>
        {
            col.Item().Width(12, Unit.Millimetre).Height(0.8f, Unit.Millimetre).Background(Accent(stationery));
            var columns = stationery.FooterColumns.Take(DocumentFooter.MaxColumns).ToList();
            col.Item().PaddingTop(2, Unit.Millimetre).DefaultTextStyle(x => x.FontSize(7f).FontColor(Muted).LineHeight(1.3f)).Row(row =>
            {
                row.Spacing(3, Unit.Millimetre);
                if (columns.Count == 0)
                {
                    row.RelativeItem().Element(c => PageNumber(c, labels));
                    return;
                }

                for (var i = 0; i < columns.Count; i++)
                {
                    var lines = columns[i];
                    var last = i == columns.Count - 1;
                    row.RelativeItem(DocumentFooter.Weight(lines)).Column(c =>
                    {
                        foreach (var line in lines)
                        {
                            c.Item().Text(line);
                        }

                        if (last)
                        {
                            c.Item().Element(e => PageNumber(e, labels));
                        }
                    });
                }
            });
        });
    }

    /// <summary>
    /// The SVG of a logo as the PDF draws it. Text in an SVG is set in the fonts of the system only, and a server has none of a browser's: a
    /// list of families that ends in a generic sans-serif family becomes Lato, the font of the paper (the container installs it as a font of the
    /// system); an SVG that names no font gets Lato as its default. A serif or a monospace list stays.
    /// </summary>
    public static string SvgForPdf(string svg)
    {
        ArgumentNullException.ThrowIfNull(svg);

        // nothing may stand before an XML declaration, not even an empty line
        var fixedLists = SvgFonts.FontFamily().Replace(svg.TrimStart('\uFEFF', ' ', '\t', '\r', '\n'), m =>
        {
            var value = m.Groups["dq"].Success ? m.Groups["dq"] : m.Groups["sq"].Success ? m.Groups["sq"] : m.Groups["css"];
            return SvgFonts.SansSerif().IsMatch(value.Value) ? m.Value[..(value.Index - m.Index)] + "Lato" + m.Value[(value.Index - m.Index + value.Length)..] : m.Value;
        });
        return fixedLists.Contains("font-family", StringComparison.OrdinalIgnoreCase) ? fixedLists : SvgFonts.SvgTag().Replace(fixedLists, "<svg font-family=\"Lato\"", 1);
    }

    /// <summary>
    /// Whether <paramref name="logo"/> can be drawn: the drawer reads it, and an SVG says its size (without one the drawer loses everything after it on
    /// the page). A logo that cannot is refused where it is uploaded; on paper the name of the company stands in its place.
    /// </summary>
    public static bool CanDraw(LogoImage logo)
    {
        ArgumentNullException.ThrowIfNull(logo);
        RenderingSetup.Configure();
        try
        {
            if (logo.IsSvg)
            {
                var svg = SvgForPdf(Encoding.UTF8.GetString(logo.Bytes));
                using var image = SvgImage.FromText(svg);
                return SvgSize.IsSet(svg);
            }

            using var picture = Image.FromBinaryData(logo.Bytes);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // the drawer has no exception of its own for a file it cannot read
            return false;
        }
    }

    private static void PageNumber(IContainer container, PrintLabels labels) =>
        container.Text(t =>
        {
            t.Span(labels.Page + " ");
            t.CurrentPageNumber();
            t.Span(" " + labels.PageOf + " ");
            t.TotalPages();
        });

    /// <summary>The logo (or the name) left, in the middle or right; aligned first, then limited, so a centred logo is in the middle of the page.</summary>
    private static void Logo(IContainer container, PrintStationery stationery)
    {
        var layout = DocumentLayouts.Of(stationery.Layout);
        var center = layout == DocumentLayouts.Centered;
        var right = layout == DocumentLayouts.Right;
        if (stationery.LogoImage is not { } logo || !CanDraw(logo))
        {
            // a long name is drawn smaller: the head keeps its height, and the address stays in the window
            container.ScaleToFit().Column(col =>
            {
                for (var i = 0; i < stationery.CompanyLines.Count; i++)
                {
                    var text = col.Item().Text(stationery.CompanyLines[i]);
                    if (i == 0)
                    {
                        text.FontSize(22).Bold();
                    }
                    else
                    {
                        text.FontSize(10).FontColor(Muted);
                    }

                    if (center)
                    {
                        text.AlignCenter();
                    }
                    else if (right)
                    {
                        text.AlignRight();
                    }
                }
            });
            return;
        }

        var (height, maxWidth) = DocumentLogoSizes.Millimetres(stationery.LogoSize);
        var aligned = (center ? container.AlignCenter() : right ? container.AlignRight() : container.AlignLeft()).AlignTop();
        var box = aligned.Height(height, Unit.Millimetre).MaxWidth(maxWidth, Unit.Millimetre);
        if (logo.IsSvg)
        {
            box.Svg(SvgForPdf(Encoding.UTF8.GetString(logo.Bytes))).FitArea();
        }
        else
        {
            box.Image(logo.Bytes).FitArea();
        }
    }
}

/// <summary>Whether an SVG says how large it is.</summary>
internal static partial class SvgSize
{
    /// <summary>
    /// Whether the root element of <paramref name="svg"/> has a size above zero: a <c>viewBox</c>, or a <c>width</c> and a <c>height</c> that are no
    /// share of something else (<c>100%</c>).
    /// </summary>
    public static bool IsSet(string svg)
    {
        var lengths = new Dictionary<string, (double Value, bool IsShare)>(StringComparer.Ordinal);
        var box = Array.Empty<double>();
        foreach (Match attribute in Attribute().Matches(Root().Match(svg).Value))
        {
            var value = attribute.Groups["value"].Value;
            if (attribute.Groups["name"].Value == "viewBox")
            {
                box = [.. Number().Matches(value).Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture))];
            }
            else if (Number().Match(value) is { Success: true } number)
            {
                lengths[attribute.Groups["name"].Value] = (double.Parse(number.Value, CultureInfo.InvariantCulture), value.Contains('%', StringComparison.Ordinal));
            }
        }

        if (lengths.Values.Any(l => l.Value <= 0) || (box.Length == 4 && (box[2] <= 0 || box[3] <= 0)))
        {
            return false;
        }

        return box.Length == 4 || (lengths.Count == 2 && lengths.Values.All(l => !l.IsShare));
    }

    [GeneratedRegex(@"<svg\b[^>]*>")]
    private static partial Regex Root();

    [GeneratedRegex(@"\s(?<name>width|height|viewBox)\s*=\s*(?<quote>[""'])(?<value>.*?)\k<quote>", RegexOptions.Singleline)]
    private static partial Regex Attribute();

    [GeneratedRegex(@"[-+]?(\d+\.?\d*|\.\d+)([eE][-+]?\d+)?")]
    private static partial Regex Number();
}

/// <summary>The patterns of <see cref="LetterFrame.SvgForPdf"/>.</summary>
internal static partial class SvgFonts
{
    // font-family="…" and font-family='…' as an attribute (the value may hold the other quote), font-family: …; in a style
    [GeneratedRegex("""font-family\s*(?:=\s*"(?<dq>[^"]*)"|=\s*'(?<sq>[^']*)'|:\s*(?<css>[^;}"<]*))""", RegexOptions.IgnoreCase)]
    public static partial Regex FontFamily();

    [GeneratedRegex(@"(^|,)\s*['""]?(sans-serif|system-ui|ui-sans-serif|-apple-system|BlinkMacSystemFont)['""]?\s*$", RegexOptions.IgnoreCase)]
    public static partial Regex SansSerif();

    [GeneratedRegex(@"<svg(?=[\s>])", RegexOptions.IgnoreCase)]
    public static partial Regex SvgTag();
}
