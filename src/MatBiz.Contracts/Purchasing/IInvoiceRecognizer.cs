namespace MatBiz.Contracts.Purchasing;

/// <summary>
/// Reads an invoice out of a file that has no data of an e-invoice: the text of a PDF, a scan, a picture (W-04; InvoiceMesh, later MatAi). Registered with
/// <c>services.AddScoped&lt;IInvoiceRecognizer, …&gt;()</c>; purchasing asks the registered ones in their <see cref="Order"/> and takes the first that read something,
/// else its own guess. What it says is a guess all the same: a person looks at every value before the invoice is approved.
/// </summary>
public interface IInvoiceRecognizer
{
    /// <summary>Its place among the others, the smallest first: InvoiceMesh is 10.</summary>
    int Order { get; }

    /// <summary>
    /// What <paramref name="file"/> says. It ends by itself after a time a person waits for, and a file it cannot read is no error.
    /// </summary>
    /// <param name="file">The file; its content is untrusted.</param>
    /// <param name="ct">Stops waiting.</param>
    /// <returns>Null when it is not set up or not made for this kind of file.</returns>
    Task<RecognizedInvoice?> RecognizeAsync(RecognizerFile file, CancellationToken ct = default);
}

/// <summary>A file of a supplier for an <see cref="IInvoiceRecognizer"/>.</summary>
/// <param name="Name">Its name, without a path.</param>
/// <param name="ContentType">What its bytes are (<c>application/pdf</c>), never what the sender said.</param>
/// <param name="Content">The bytes.</param>
public sealed record RecognizerFile(string Name, string ContentType, ReadOnlyMemory<byte> Content)
{
    /// <summary>VAT ids, tax number, accounts and names of the own company: they are never the supplier's.</summary>
    public IReadOnlyList<string> Own { get; init; } = [];

    /// <summary>What MatBiz read in the text of the file itself: a recogniser that sees no more than that text completes its answer with it. Null for a file without text.</summary>
    public ReadInvoiceDto? Guess { get; init; }
}

/// <summary>What an <see cref="IInvoiceRecognizer"/> came back with.</summary>
public sealed record RecognizedInvoice
{
    /// <summary>What was read, with <see cref="InvoiceSources.Recognized"/> as its source and never exact; null when nothing was.</summary>
    public ReadInvoiceDto? Read { get; init; }

    /// <summary>A report a person can read (a text or a PDF); it is attached to the draft. Null for none.</summary>
    public ReadOnlyMemory<byte>? Report { get; init; }

    /// <summary>The name of the report, its ending says what it is.</summary>
    public string? ReportName { get; init; }

    /// <summary>It is set up and did not answer: the draft says so.</summary>
    public bool Failed { get; init; }

    /// <summary>With <see cref="Failed"/>: the key of the sentence that says why and what to do; null for the usual one.</summary>
    public string? FailedKey { get; init; }
}
