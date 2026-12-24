using MatBiz.Contracts.Purchasing;

namespace MatBiz.Purchasing.Business;

/// <summary>What came of reading a file.</summary>
/// <param name="Read">What was read; null when nothing was.</param>
/// <param name="Report">The report of a connected recogniser; null for none.</param>
/// <param name="ReportName">Its name.</param>
internal sealed record RecognitionResult(ReadInvoiceDto? Read, byte[]? Report = null, string? ReportName = null);

/// <summary>Reads the file of a supplier (W-04): its XML when it has one; else a connected recogniser, else a guess from the text of the PDF.</summary>
internal sealed class InvoiceRecognition(PurchasingContext context)
{
    public async Task<RecognitionResult> ReadAsync(byte[] content, string fileName, string contentType, CancellationToken ct)
    {
        var company = await context.CompanyAsync(ct);
        string?[] own = [company.VatId, company.TaxNumber, company.Name, company.NameLine2, .. company.BankAccounts.Select(b => b.Iban)];
        var read = await context.Reader.ReadAsync(content, [.. own.OfType<string>().Where(o => !string.IsNullOrWhiteSpace(o))], ct);
        _ = (fileName, contentType);
        return new RecognitionResult(read);
    }
}
