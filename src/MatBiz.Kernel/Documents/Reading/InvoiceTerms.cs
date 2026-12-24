using MatBiz.Rendering.EInvoicing;

namespace MatBiz.Kernel.Documents.Reading;

/// <summary>What the codes of an invoice in the terms of EN 16931 mean here (W-04): for a module that gets an invoice from somewhere else than <see cref="IInvoiceFileReader"/>.</summary>
public static class InvoiceTerms
{
    /// <summary>Whether an invoice of the kind <paramref name="code"/> (BT-3, UNTDID 1001) takes back.</summary>
    public static bool IsCreditNote(string? code) => InvoiceCodes.IsCreditNote(code);

    /// <summary>The word for the unit <paramref name="code"/> (BT-130, UN/ECE Recommendation 20): ours, or the code itself when there is none.</summary>
    public static string? Unit(string? code) => InvoiceCodes.Unit(code);
}
