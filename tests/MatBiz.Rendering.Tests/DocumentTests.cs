using UglyToad.PdfPig;

namespace MatBiz.Rendering.Tests;

/// <summary>
/// The texts and the head of a document, taken over from MatBill (<c>DocumentTests</c>, seven tests) onto the print model: payment terms that
/// read well for 0 and 1 days, the ready-made texts, the footer, every layout of the head and the logo in the PDF.
/// </summary>
public sealed class DocumentTests
{
    static DocumentTests() => RenderingSetup.Configure();

    private const string Terms = "Bitte überweisen Sie den Rechnungsbetrag innerhalb von {Days} Tagen auf das unten angegebene Konto.";

    [Fact]
    public void Payment_terms_say_at_once_for_zero_days_and_one_day_for_one()
    {
        Assert.Equal("Bitte überweisen Sie den Rechnungsbetrag sofort auf das unten angegebene Konto.", PrintTexts.Expand(Terms, 0, new DateOnly(2026, 10, 20)));
        Assert.Equal("Bitte überweisen Sie den Rechnungsbetrag innerhalb von 1 Tag auf das unten angegebene Konto.", PrintTexts.Expand(Terms, 1, new DateOnly(2026, 10, 21)));
        Assert.Equal("Bitte überweisen Sie den Rechnungsbetrag innerhalb von 14 Tagen auf das unten angegebene Konto.", PrintTexts.Expand(Terms, 14, new DateOnly(2026, 11, 3)));
        Assert.Equal("Please pay immediately.", PrintTexts.Expand("Please pay within {Days} days.", 0, null, DocFmt.For("en")));
        Assert.Equal("Zahlbar bis 20.10.2026.", PrintTexts.Expand("Zahlbar bis {DueDate}.", 0, new DateOnly(2026, 10, 20)));
        Assert.Equal("Due 20/10/2026.", PrintTexts.Expand("Due {DueDate}.", 5, new DateOnly(2026, 10, 20), DocFmt.For("en-GB")));
    }

    [Fact]
    public void The_ready_made_texts_use_only_known_placeholders_and_due_at_once_is_a_text_of_its_own()
    {
        foreach (var language in PrintLabels.Languages)
        {
            var labels = PrintLabels.For(language);
            foreach (var text in new[] { labels.TermsDue, labels.TermsImmediately, labels.CashDiscount })
            {
                Assert.False(string.IsNullOrWhiteSpace(text));
                Assert.All(PrintTexts.PlaceholdersIn(text), p => Assert.Contains(p, PrintTexts.Placeholders));
            }

            foreach (var column in labels.DefaultFooter)
            {
                Assert.All(PrintTexts.PlaceholdersIn(column), p => Assert.Contains(p, DocumentFooter.Placeholders));
            }

            // "due at once" says so in words; it never reads "within 0 days"
            Assert.DoesNotContain("{Days}", labels.TermsImmediately, StringComparison.Ordinal);
            Assert.Contains("{Days}", labels.TermsDue, StringComparison.Ordinal);
        }

        Assert.Contains("sofort", PrintTexts.Expand(PrintLabels.For("de").TermsImmediately, 0, new DateOnly(2026, 10, 20)), StringComparison.Ordinal);
        Assert.Contains("immediately", PrintTexts.Expand(PrintLabels.For("en").TermsImmediately, 0, null), StringComparison.Ordinal);
        var cash = PrintTexts.CashDiscount(new PrintCashDiscount(2m, new DateOnly(2026, 10, 27), 35.70m, 1749.30m), "EUR", PrintLabels.For("de"), DocFmt.For("de"));
        Assert.Equal("Bei Zahlung bis zum 27.10.2026 gewähren wir 2 % Skonto (35,70 €); zu zahlen sind dann 1.749,30 €.", cash);
    }

    [Fact]
    public void The_footer_carries_the_address_and_a_second_bank_and_can_be_written_with_placeholders()
    {
        var company = new Dictionary<string, string?>
        {
            ["Name"] = "Nordlicht Design", ["NameLine2"] = "Erika Mustermann", ["Street"] = "Weg 1", ["PostalCode"] = "12345", ["City"] = "Stadt",
            ["Phone"] = "0123 456", ["BankName"] = "Bank A", ["Iban"] = "DE11", ["Bank2Name"] = "Bank B", ["Bank2Iban"] = "DE22", ["TaxNumber"] = "12/345",
        };

        // made from the data: the full address in lines, both accounts in the bank column
        var automatic = DocumentFooter.Fill(company);
        Assert.Equal(["Nordlicht Design", "Erika Mustermann", "Weg 1", "12345 Stadt"], automatic[0]);
        Assert.Equal(["Bank A", "IBAN DE11", "Bank B", "IBAN DE22"], automatic[2]);

        // written by hand: placeholders filled in, a line whose placeholders are all empty left out, an empty column left out
        var written = DocumentFooter.Fill(company, ["{Name} · {City}\nBIC {Bic}\nInhaber: {NameLine2}", "", "IBAN {Iban}\nIBAN {Bank2Iban}\n{Bank2Bic}"]);
        Assert.Equal(2, written.Count);
        Assert.Equal(["Nordlicht Design · Stadt", "Inhaber: Erika Mustermann"], written[0]);
        Assert.Equal(["IBAN DE11", "IBAN DE22"], written[1]);
    }

    [Theory]
    [InlineData(DocumentLayouts.Classic)]
    [InlineData(DocumentLayouts.Centered)]
    [InlineData(DocumentLayouts.Right)]
    public void Every_layout_of_the_head_draws_the_sender(string layout)
    {
        var stationery = Samples.Stationery(layout);
        var pdf = DocumentPdf.Render(Samples.Invoice(), stationery);
        var text = Samples.Text(pdf);
        Assert.Contains("Erika", text, StringComparison.Ordinal);
        Assert.Contains("Mustermann", text, StringComparison.Ordinal);
        Assert.Single(DocumentPdf.RenderImages(Samples.Invoice(), stationery));
    }

    [Theory]
    [InlineData(DocumentLayouts.Classic, "left", DocumentLogoSizes.Medium, 16)]
    [InlineData(DocumentLayouts.Centered, "middle", DocumentLogoSizes.Medium, 16)]
    [InlineData(DocumentLayouts.Right, "right", DocumentLogoSizes.Medium, 16)]
    [InlineData(DocumentLayouts.Classic, "left", DocumentLogoSizes.Small, 12)]
    [InlineData(DocumentLayouts.Centered, "middle", DocumentLogoSizes.Large, 22)]
    [InlineData(DocumentLayouts.Right, "right", DocumentLogoSizes.Large, 22)]
    public void The_logo_stands_where_the_layout_says_and_is_as_large_as_its_size_says(string layout, string where, string size, double height)
    {
        var stationery = Samples.Stationery(layout, size, logo: new LogoImage(Samples.Png(), IsSvg: false));
        using var document = PdfDocument.Open(DocumentPdf.Render(Samples.Invoice(), stationery));
        var page = document.GetPage(1);
        var image = Assert.Single(page.GetImages());
        var box = image.BoundingBox;
        var middle = (box.Left + box.Right) / 2;
        const double mm = Samples.Mm;
        Assert.InRange(box.Height, height * mm - 1, height * mm + 1);
        switch (where)
        {
            case "middle":
                Assert.InRange(middle, page.Width / 2 - 1, page.Width / 2 + 1);
                break;
            case "left":
                Assert.InRange(box.Left, 20 * mm - 1, 20 * mm + 1);
                break;
            default:
                Assert.InRange(box.Right, page.Width - 20 * mm - 1, page.Width - 20 * mm + 1);
                break;
        }
    }

    [Theory]
    // the word mark of a demo: a list with a quoted name in a double-quoted attribute
    [InlineData("<svg><text font-family=\"Inter, 'Segoe UI', system-ui, -apple-system, sans-serif\">A</text></svg>", "<svg><text font-family=\"Lato\">A</text></svg>")]
    [InlineData("<svg><text font-family='Helvetica, Arial, sans-serif'>A</text></svg>", "<svg><text font-family='Lato'>A</text></svg>")]
    [InlineData("<svg><text style=\"font-family: 'Segoe UI', sans-serif; font-weight: 700\">A</text></svg>", "<svg><text style=\"font-family: Lato; font-weight: 700\">A</text></svg>")]
    [InlineData("<svg><style>text { font-family: Inter, system-ui }</style><text>A</text></svg>", "<svg><style>text { font-family: Lato}</style><text>A</text></svg>")]
    // a serif or a monospace list stays, an SVG without any font gets Lato as its default
    [InlineData("<svg><text font-family=\"Georgia, serif\">A</text></svg>", "<svg><text font-family=\"Georgia, serif\">A</text></svg>")]
    [InlineData("<svg viewBox=\"0 0 1 1\"><text>A</text></svg>", "<svg font-family=\"Lato\" viewBox=\"0 0 1 1\"><text>A</text></svg>")]
    public void A_logo_in_svg_that_asks_for_a_sans_serif_font_gets_lato_in_the_pdf(string svg, string expected)
        => Assert.Equal(expected, DocumentPdf.SvgForPdf(svg));

    [Fact]
    public void The_standard_footer_is_its_template_filled_in_and_an_unchanged_template_is_the_standard()
    {
        var company = new Dictionary<string, string?>
        {
            ["Name"] = "Nordlicht Design", ["Street"] = "Weg 1", ["PostalCode"] = "12345", ["City"] = "Stadt", ["Phone"] = "0123 456",
            ["BankName"] = "Bank A", ["Iban"] = "DE11", ["AccountHolder"] = "Erika Mustermann", ["TaxNumber"] = "12/345",
        };
        Assert.Equal(
            [["Nordlicht Design", "Weg 1", "12345 Stadt"], ["Tel. 0123 456"], ["Bank A", "IBAN DE11", "Kontoinhaber: Erika Mustermann"], ["Steuernummer 12/345"]],
            DocumentFooter.Fill(company));
        Assert.Equal(["Phone 0123 456"], DocumentFooter.Fill(company, language: "en")[1]);

        // a form posts the template with the line ends of the browser
        Assert.True(DocumentFooter.IsDefault([.. DocumentFooter.Default().Select(c => c.Replace("\n", "\r\n", StringComparison.Ordinal) + " ")]));
        Assert.False(DocumentFooter.IsDefault([.. DocumentFooter.Default().Take(3), "Steuernummer {TaxNumber}"]));
    }
}
