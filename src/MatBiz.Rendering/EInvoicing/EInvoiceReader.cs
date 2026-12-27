namespace MatBiz.Rendering.EInvoicing;

/// <summary>The text of a PDF as far as it is looked at (<see cref="EInvoiceReader.Text"/>).</summary>
/// <param name="Text">The lines of the first pages.</param>
/// <param name="IsPartial">The file has more pages, or more text, than that.</param>
public sealed record InvoiceText(string Text, bool IsPartial);

/// <summary>
/// Reads the invoice of a supplier (W-04, taken over from MatBill's <c>EInvoice.Read</c> and widened to EN 16931): an XML in the syntax CII or UBL, the XML
/// inside a PDF (ZUGFeRD, Factur-X), or, without one, what the text of the first pages looks like. The files come from strangers: no document type
/// definition, no outside entity, nothing fetched, and limits on everything (<see cref="EInvoiceReadOptions"/>). A file it cannot read is no error, it gives
/// null.
/// </summary>
public static class EInvoiceReader
{
    /// <summary>The pages of a PDF a guess looks at.</summary>
    internal const int GuessPages = 3;

    /// <summary>
    /// Whether <paramref name="content"/> is a PDF. The library that opens one can be brought to end the process it runs in (<see cref="StackOverflowException"/>,
    /// all the memory there is): a server reads the PDF of a stranger in a process of its own.
    /// </summary>
    public static bool IsPdf(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return InvoicePdf.IsPdf(content);
    }

    /// <summary>
    /// The text of the first pages of a PDF, line by line, for whoever reads it another way (C-06); null when there is none (a scan), when it cannot be read, and
    /// for a PDF with the file of an e-invoice in it, whether or not that one can be read: its text goes nowhere.
    /// </summary>
    /// <param name="content">The bytes of the file.</param>
    /// <param name="maxLength">The most characters; what comes after them is left out.</param>
    /// <param name="ct">Ends the reading between two pages.</param>
    public static InvoiceText? Text(byte[] content, int maxLength, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLength);
        var options = new EInvoiceReadOptions();
        return content.Length <= options.MaxBytes && InvoicePdf.IsPdf(content) ? InvoicePdf.Text(content, maxLength, options, ct) : null;
    }

    /// <summary>What <paramref name="content"/> says; null when it is no invoice this can read.</summary>
    /// <param name="content">The bytes of the file; its name and type say nothing here.</param>
    /// <param name="options">The limits; null for the usual ones.</param>
    /// <param name="ct">Ends the reading between two steps (<see cref="OperationCanceledException"/>); a caller that must not wait longer runs it beside itself.</param>
    public static ReadInvoice? Read(byte[] content, EInvoiceReadOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        options ??= new EInvoiceReadOptions();
        if (content.Length == 0 || content.Length > options.MaxBytes)
        {
            return null;
        }

        ct.ThrowIfCancellationRequested();
        if (InvoicePdf.IsPdf(content))
        {
            return InvoicePdf.Read(content, options, ct);
        }

        return InvoiceXml.LooksLikeXml(content) ? InvoiceXml.Read(content, ReadInvoiceOrigin.Xml, options, ct) : null;
    }
}
