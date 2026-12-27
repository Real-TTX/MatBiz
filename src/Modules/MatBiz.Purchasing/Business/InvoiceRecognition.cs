using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Documents.Reading;
using Microsoft.Extensions.Logging;

namespace MatBiz.Purchasing.Business;

/// <summary>The recogniser MatBiz has itself: the XML of the file, or the text of the PDF.</summary>
internal sealed class BuiltInRecognizer(PurchasingContext context) : IInvoiceRecognizer
{
    /// <summary>Its guess is what is left when nobody else read anything.</summary>
    public int Order => int.MaxValue;

    public async Task<RecognizedInvoice?> RecognizeAsync(RecognizerFile file, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        return new RecognizedInvoice { Read = await context.Reader.ReadAsync(file.Content.ToArray(), file.Own, ct) };
    }
}

/// <summary>
/// Reads the file of a supplier (W-04): the data of an e-invoice when it has them, for they are what the supplier meant; else a connected recogniser, else the
/// guess of MatBiz. Whatever a recogniser does, the file comes in.
/// </summary>
internal sealed class InvoiceRecognition(
    PurchasingContext context, BuiltInRecognizer builtIn, IEnumerable<IInvoiceRecognizer> recognizers, ILogger<InvoiceRecognition> logger)
{
    public async Task<RecognizedInvoice> ReadAsync(byte[] content, string fileName, string contentType, CancellationToken ct)
    {
        var company = await context.CompanyAsync(ct);
        string?[] own = [.. MatBiz.Domain.Tax.VatId.Spellings(company.VatId), company.VatId, company.TaxNumber, company.Name, company.NameLine2, .. company.BankAccounts.Select(b => b.Iban)];
        var file = new RecognizerFile(fileName, contentType, content) { Own = [.. own.OfType<string>().Where(o => !string.IsNullOrWhiteSpace(o))] };
        var result = await builtIn.RecognizeAsync(file, ct) ?? new RecognizedInvoice();
        if (result.Read is { Exact: true })
        {
            return result;
        }

        file = file with { Guess = result.Read };
        foreach (var recognizer in recognizers.OrderBy(r => r.Order))
        {
            var found = await AskAsync(recognizer, file, ct);
            result = result with
            {
                Report = found?.Report ?? result.Report,
                ReportName = found?.ReportName ?? result.ReportName,
                Failed = result.Failed || found is { Failed: true },

                // the first that failed is the one that was meant to read it
                FailedKey = result.Failed ? result.FailedKey : found?.FailedKey,
            };
            if (found?.Read is { } read)
            {
                // a recogniser guesses, whatever it says of itself; what it left out and MatBiz read stays
                return result with { Read = InvoiceTerms.Completed(read, file.Guess) with { Source = InvoiceSources.Recognized, Exact = false }, Failed = false, FailedKey = null };
            }
        }

        return result;
    }

    private async Task<RecognizedInvoice?> AskAsync(IInvoiceRecognizer recognizer, RecognizerFile file, CancellationToken ct)
    {
        try
        {
            return await recognizer.RecognizeAsync(file, ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("The recogniser {Recognizer} could not read a file ({Error}).", recognizer.GetType().Name, e.GetType().Name);
            return new RecognizedInvoice { Failed = true };
        }
    }
}
