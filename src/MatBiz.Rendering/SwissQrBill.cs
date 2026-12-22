using Codecrete.SwissQRBill.Generator;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MatBiz.Rendering;

/// <summary>
/// An address of the Swiss QR-bill: always structured (address type S, the only one allowed since 2025-11-21): name, street (with or
/// without the house number), postal code, town, country.
/// </summary>
/// <param name="Name">The name (at most 70 characters).</param>
/// <param name="Street">The street, may hold the house number (at most 70).</param>
/// <param name="HouseNumber">The house number when it is kept apart (at most 16); null otherwise.</param>
/// <param name="PostalCode">The postal code without the country prefix (at most 16).</param>
/// <param name="Town">The town (at most 35).</param>
/// <param name="Country">The ISO code of the country.</param>
public sealed record QrBillAddress(string Name, string? Street, string? HouseNumber, string PostalCode, string Town, string Country);

/// <summary>
/// The payment part of a Swiss invoice (X-04): the values of the Swiss QR code and of the receipt, all ready. <see cref="DocumentPdf"/> prints it
/// on a page of its own after the document, the payment part at the bottom (A6 landscape, 210 × 105 mm).
/// </summary>
public sealed record PrintSwissQrBill
{
    /// <summary>The IBAN or QR-IBAN of the creditor (CH or LI).</summary>
    public required string Account { get; init; }

    public required QrBillAddress Creditor { get; init; }

    /// <summary>The amount to pay (already rounded to 0.05 for CHF); null leaves the box to fill in by hand.</summary>
    public decimal? Amount { get; init; }

    /// <summary>CHF or EUR.</summary>
    public string Currency { get; init; } = "CHF";

    /// <summary>Who pays; null leaves the box to fill in by hand.</summary>
    public QrBillAddress? Debtor { get; init; }

    /// <summary>The reference: a QR reference (27 digits) with a QR-IBAN, a creditor reference (RF…) or none with an IBAN.</summary>
    public string? Reference { get; init; }

    /// <summary>A message to the creditor (the number of the invoice).</summary>
    public string? Message { get; init; }

    /// <summary>The bill as the generator takes it; validated by <see cref="SwissQrBills.Check"/>.</summary>
    internal Bill ToBill(string language) => new()
    {
        Account = Account,
        Creditor = Address(Creditor),
        Amount = Amount,
        Currency = Currency,
        Debtor = Debtor is null ? null : Address(Debtor),
        Reference = Reference,
        UnstructuredMessage = Message,
        Format = new BillFormat
        {
            Language = PrintLabels.LanguageOf(language) == "en" ? Language.EN : Language.DE,
            OutputSize = OutputSize.QrCodeOnly,
            GraphicsFormat = GraphicsFormat.SVG,
        },
    };

    private static Address Address(QrBillAddress a) => new()
    {
        Name = a.Name,
        Street = a.Street,
        HouseNo = a.HouseNumber,
        PostalCode = a.PostalCode,
        Town = a.Town,
        CountryCode = a.Country,
    };
}

/// <summary>
/// The Swiss QR-bill (X-04) after the Swiss Implementation Guidelines QR-bill: the text of the QR code, the references and the check come from
/// the library SwissQRBill (Codecrete, MIT), the payment part with the receipt is drawn here with QuestPDF in the measures of the guidelines.
/// </summary>
public static class SwissQrBills
{
    /// <summary>A QR reference (27 digits with the check digit) of <paramref name="digits"/> (up to 26 digits, other characters are left out).</summary>
    public static string QrReference(string digits)
    {
        var only = new string((digits ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        return Payments.CreateQRReference(only.Length == 0 ? "0" : only[^Math.Min(26, only.Length)..]);
    }

    /// <summary>A creditor reference after ISO 11649 (RF and two check digits) of <paramref name="text"/> (letters and digits, up to 21).</summary>
    public static string CreditorReference(string text)
    {
        var only = new string((text ?? string.Empty).Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
        return Payments.CreateIso11649Reference(only.Length == 0 ? "0" : only[^Math.Min(21, only.Length)..]);
    }

    /// <summary>Whether <paramref name="iban"/> is a QR-IBAN (its institution identification between 30000 and 31999): it takes a QR reference only.</summary>
    public static bool IsQrIban(string? iban) => !string.IsNullOrWhiteSpace(iban) && Payments.IsQrIban(iban.Replace(" ", string.Empty, StringComparison.Ordinal));

    /// <summary>The messages of the check of the guidelines (field and message key of the generator); empty when the bill is valid.</summary>
    public static IReadOnlyList<string> Check(PrintSwissQrBill bill, string language = "de")
    {
        ArgumentNullException.ThrowIfNull(bill);
        var result = QRBill.Validate(bill.ToBill(language));
        List<string> errors = result.IsValid ? [] : [.. result.ValidationMessages.Where(m => m.Type == ValidationMessage.MessageType.Error).Select(m => $"{m.Field}: {m.MessageKey}")];

        // guidelines 2.4 (2.10, 2.12.1, 4.3.2): QR-IBAN and QR reference are for CHF only
        if (IsQrIban(bill.Account) && !string.Equals(bill.Currency, "CHF", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("reference: qr_ref_only_chf");
        }

        return errors;
    }

    /// <summary>The text of the Swiss QR code (SPC, version 0200, coding 1).</summary>
    public static string QrText(PrintSwissQrBill bill) => QRBill.EncodeQrCodeText(bill.ToBill("de"));

    private const float Mm = 2.8346457f;

    /// <summary>
    /// The font of receipt and payment part: Liberation Sans, one of the four the guidelines allow (Arial, Frutiger, Helvetica, Liberation Sans),
    /// registered once from the resources of this assembly under a name of its own (<see cref="RenderingSetup.Configure"/>), so a font of the
    /// system never takes its place. The rest of the paper keeps Lato.
    /// </summary>
    public const string FontFamily = "MatBiz QR Liberation Sans";

    /// <summary>The files of <see cref="FontFamily"/> among the embedded resources (<c>Resources/Fonts</c>, SIL OFL 1.1, THIRD-PARTY-NOTICES.md).</summary>
    internal static readonly string[] FontFiles = ["LiberationSans-Regular.ttf", "LiberationSans-Bold.ttf"];

    /// <summary>The bottom of a page: the receipt (62 mm) and the payment part (148 mm), 105 mm high, under a line to cut along.</summary>
    /// <exception cref="InvalidOperationException">The bill does not pass the check of the guidelines.</exception>
    internal static void Draw(IContainer container, PrintSwissQrBill bill, PrintLabels labels, DocFmt fmt)
    {
        var data = bill.ToBill(fmt.Culture.Name);
        var validation = QRBill.Validate(data);
        if (Check(bill, fmt.Culture.Name) is { Count: > 0 } errors)
        {
            throw new InvalidOperationException("The QR-bill is not valid: " + string.Join(", ", errors));
        }

        var clean = validation.CleanedBill;
        clean.Format = data.Format;
        var svg = System.Text.Encoding.UTF8.GetString(QRBill.Generate(clean));

        // the amount as the guidelines write it in every language: a space between the thousands, a point before the cents (1 949.75)
        var amount = clean.Amount is { } a ? a.ToString("#,##0.00", System.Globalization.CultureInfo.InvariantCulture).Replace(",", " ", StringComparison.Ordinal) : null;
        var reference = string.IsNullOrEmpty(clean.Reference) ? null
            : clean.Reference.StartsWith("RF", StringComparison.Ordinal) ? string.Join(' ', clean.Reference.Chunk(4).Select(c => new string(c)))
            : Payments.FormatQrReferenceNumber(clean.Reference);
        var account = Payments.FormatIban(clean.Account);

        // the sizes of the guidelines: titles 11 pt bold, headings 6 pt (receipt) and 8 pt (payment part) bold, values 8 pt and 10 pt, a line
        // of space between the blocks; a block that would not fit (the longest names and addresses the check lets through) is scaled into its room
        container.DefaultTextStyle(x => x.FontFamily(FontFamily).FontColor(Colors.Black).LineHeight(1.1f)).Column(col =>
        {
            col.Item().PaddingBottom(2 * Mm).AlignCenter().Text(labels.QrSeparate).FontSize(7);
            col.Item().Height(105 * Mm).BorderTop(0.6f).BorderColor(Colors.Black).Row(row =>
            {
                // the receipt
                row.ConstantItem(62 * Mm).BorderRight(0.6f).BorderColor(Colors.Black).Padding(5 * Mm).Column(r =>
                {
                    r.Item().Text(labels.QrReceipt).Bold().FontSize(11);
                    var (creditor, debtor) = ReceiptAddresses(account, reference, clean);
                    r.Item().PaddingTop(3 * Mm).Height(ReceiptInfoHeight).ScaleToFit().Column(info =>
                    {
                        Block(info, labels.QrAccount, [account, .. creditor], 6, 8);
                        if (reference is not null)
                        {
                            Block(info, labels.QrReference, [reference], 6, 8);
                        }

                        if (clean.Debtor is null)
                        {
                            info.Item().Text(labels.QrPayableByBlank).Bold().FontSize(6);
                            info.Item().PaddingTop(1 * Mm).Width(52 * Mm).Height(20 * Mm).Svg(CornerMarks(52, 20)).FitArea();
                        }
                        else
                        {
                            Block(info, labels.QrPayableBy, debtor, 6, 8);
                        }
                    });
                    r.Item().Height(14 * Mm).Element(c => Amount(c, labels, clean.Currency, amount, 6, 8, 30, 10));
                    r.Item().AlignRight().Text(labels.QrAcceptance).Bold().FontSize(6);
                });

                // the payment part: the rest of the page (QuestPDF draws A4 595 points wide, 0.3 less than 210 mm)
                row.RelativeItem().Padding(5 * Mm).Row(p =>
                {
                    p.ConstantItem(51 * Mm).Column(left =>
                    {
                        left.Item().Text(labels.QrPaymentPart).Bold().FontSize(11);
                        left.Item().PaddingTop(5 * Mm).Width(46 * Mm).Height(46 * Mm).Svg(svg).FitArea();
                        left.Item().PaddingTop(5 * Mm).Element(c => Amount(c, labels, clean.Currency, amount, 8, 10, 40, 15));
                    });
                    p.RelativeItem().ScaleToFit().Column(right =>
                    {
                        Block(right, labels.QrAccount, [account, .. Lines(clean.Creditor)], 8, 10);
                        if (reference is not null)
                        {
                            Block(right, labels.QrReference, [reference], 8, 10);
                        }

                        if (!string.IsNullOrWhiteSpace(clean.UnstructuredMessage))
                        {
                            Block(right, labels.QrInformation, [clean.UnstructuredMessage], 8, 10);
                        }

                        if (clean.Debtor is null)
                        {
                            right.Item().Text(labels.QrPayableByBlank).Bold().FontSize(8);
                            right.Item().PaddingTop(1 * Mm).Width(65 * Mm).Height(25 * Mm).Svg(CornerMarks(65, 25)).FitArea();
                        }
                        else
                        {
                            Block(right, labels.QrPayableBy, Lines(clean.Debtor), 8, 10);
                        }
                    });
                });
            });
        });
    }

    private static string[] Lines(Address? address, bool withStreet = true)
    {
        if (address is null)
        {
            return [];
        }

        var street = withStreet ? string.Join(' ', new[] { address.Street, address.HouseNo }.Where(s => !string.IsNullOrWhiteSpace(s))) : string.Empty;
        var town = $"{(address.CountryCode is "CH" or "LI" ? string.Empty : address.CountryCode + "-")}{address.PostalCode} {address.Town}".Trim();
        return [.. new[] { address.Name, street, town }.Where(s => !string.IsNullOrWhiteSpace(s))];
    }

    private static void Block(ColumnDescriptor col, string heading, IReadOnlyList<string> lines, float headingSize, float valueSize)
    {
        col.Item().Text(heading).Bold().FontSize(headingSize);
        foreach (var line in lines)
        {
            col.Item().Text(line).FontSize(valueSize);
        }

        col.Item().Height(valueSize * 1.1f);
    }

    /// <summary>The height of the information of the receipt: from below its title to the amount (56 mm from the top of the part, less title and gap).</summary>
    private const float ReceiptInfoHeight = 56 * Mm - 11 - 3 * Mm;

    /// <summary>The width of the text of the receipt: 62 mm less 5 mm on each side.</summary>
    private const float ReceiptWidth = 52 * Mm;

    /// <summary>
    /// The lines of creditor and debtor on the receipt. When the information would not fit its room in 6/8 pt, the street and house number fall
    /// away, first of the creditor, then of the debtor (guidelines 3.6.2 allow it on the receipt); the payment part keeps them. The width of a
    /// line is measured with the advance widths of Liberation Sans, which are those of Arial and Helvetica.
    /// </summary>
    private static (string[] Creditor, string[] Debtor) ReceiptAddresses(string account, string? reference, Bill bill)
    {
        string[] creditor = Lines(bill.Creditor);
        string[] debtor = Lines(bill.Debtor);
        float Height() =>
            Size([account, .. creditor]) + (reference is null ? 0 : Size([reference])) + (bill.Debtor is null ? (6 * 1.1f) + (21 * Mm) : Size(debtor));
        static float Size(string[] lines) => (6 * 1.1f) + lines.Sum(l => LineCount(l, 8, ReceiptWidth) * 8 * 1.1f) + (8 * 1.1f);

        if (Height() > ReceiptInfoHeight)
        {
            creditor = Lines(bill.Creditor, withStreet: false);
        }

        if (Height() > ReceiptInfoHeight)
        {
            debtor = Lines(bill.Debtor, withStreet: false);
        }

        return (creditor, debtor);
    }

    /// <summary>How many lines <paramref name="text"/> takes in Liberation Sans at <paramref name="size"/> pt in <paramref name="width"/> points, wrapped at spaces.</summary>
    public static int LineCount(string text, float size, float width)
    {
        var lines = 1;
        var used = 0f;
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var length = Advance(word) * size / 1000f;
            var space = used == 0f ? 0f : Advance(" ") * size / 1000f;
            if (used > 0f && used + space + length > width)
            {
                lines++;
                used = 0f;
                space = 0f;
            }

            // a word longer than the line breaks inside itself
            while (length > width)
            {
                lines++;
                length -= width;
            }

            used += space + length;
        }

        return lines;
    }

    /// <summary>The advance width of <paramref name="text"/> in thousandths of the font size (Helvetica/Arial/Liberation Sans; other letters as 0.6).</summary>
    private static float Advance(string text) => text.Sum(c => c switch
    {
        ' ' or '!' or ',' or '.' or '/' or ':' or ';' or '[' or ']' or '\\' or 'I' or 'f' or 't' => 278f,
        '\'' => 191f,
        '"' => 355f,
        '(' or ')' or '-' or '\u0060' or 'r' => 333f,
        '*' => 389f,
        '+' or '<' or '=' or '>' or '~' => 584f,
        '%' => 889f,
        '&' => 667f,
        '@' => 1015f,
        '^' => 469f,
        '{' or '}' => 334f,
        '|' => 260f,
        'i' or 'j' or 'l' => 222f,
        'J' or 'c' or 'k' or 's' or 'v' or 'x' or 'y' or 'z' => 500f,
        'F' or 'T' or 'Z' or '\u00df' => 611f,
        'L' => 556f,
        'C' or 'D' or 'H' or 'N' or 'R' or 'U' or 'w' or '\u00dc' => 722f,
        'G' or 'O' or 'Q' or '\u00d6' => 778f,
        'M' or 'm' => 833f,
        'W' => 944f,
        'A' or 'B' or 'E' or 'K' or 'P' or 'S' or 'V' or 'X' or 'Y' or '\u00c4' => 667f,
        _ when char.IsAsciiLetterOrDigit(c) || c is '#' or '$' or '?' or '_' or '\u00e4' or '\u00f6' or '\u00fc' or '\u00e9' or '\u00e8' => 556f,
        _ => 600f,
    });

    /// <summary>The corner marks of a field to fill in by hand (guidelines 3.5.3), <paramref name="width"/> x <paramref name="height"/> mm, as SVG.</summary>
    private static string CornerMarks(float width, float height)
    {
        const float arm = 3f;
        var w = width.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var h = height.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var path = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"M0,{arm} V0 H{arm} M{width - arm},0 H{width} V{arm} M{width},{height - arm} V{height} H{width - arm} M{arm},{height} H0 V{height - arm}");
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{w}mm\" height=\"{h}mm\" viewBox=\"0 0 {w} {h}\">"
            + $"<path d=\"{path}\" fill=\"none\" stroke=\"#000\" stroke-width=\"0.26\"/></svg>";
    }

    private static void Amount(IContainer container, PrintLabels labels, string currency, string? amount, float headingSize, float valueSize, float boxWidth, float boxHeight)
        => container.Row(row =>
        {
            row.ConstantItem(15 * Mm).Column(c =>
            {
                c.Item().Text(labels.QrCurrency).Bold().FontSize(headingSize);
                c.Item().Text(currency).FontSize(valueSize);
            });
            row.RelativeItem().Column(c =>
            {
                c.Item().Text(labels.QrAmount).Bold().FontSize(headingSize);
                if (amount is not null)
                {
                    c.Item().Text(amount).FontSize(valueSize);
                }
                else
                {
                    c.Item().Width(30 * Mm).Height(10 * Mm).Border(0.6f).BorderColor(Colors.Black);
                }
            });
        });
}
