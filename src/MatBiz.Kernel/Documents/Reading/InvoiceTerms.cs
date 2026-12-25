using MatBiz.Contracts.Purchasing;
using MatBiz.Rendering.EInvoicing;

namespace MatBiz.Kernel.Documents.Reading;

/// <summary>What the codes of an invoice in the terms of EN 16931 mean here (W-04): for a module that gets an invoice from somewhere else than <see cref="IInvoiceFileReader"/>.</summary>
public static class InvoiceTerms
{
    /// <summary>Whether an invoice of the kind <paramref name="code"/> (BT-3, UNTDID 1001) takes back.</summary>
    public static bool IsCreditNote(string? code) => InvoiceCodes.IsCreditNote(code);

    /// <summary>The word for the unit <paramref name="code"/> (BT-130, UN/ECE Recommendation 20): ours, or the code itself when there is none.</summary>
    public static string? Unit(string? code) => InvoiceCodes.Unit(code);

    /// <summary>The amounts of a credit note are below zero here, whatever sign the paper has; an invoice below zero is a credit note.</summary>
    public static ReadInvoiceDto Signed(ReadInvoiceDto read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var gross = read.Totals?.Gross ?? read.Totals?.Net ?? read.Totals?.Payable
            ?? (read.Taxes.Count > 0 ? read.Taxes.Sum(t => t.Net + t.Tax) : read.Lines.Sum(l => l.Net));
        if (read.Kind == ReadInvoiceKind.Invoice)
        {
            return gross < 0m ? read with { Kind = ReadInvoiceKind.CreditNote } : read;
        }

        return gross <= 0m ? read : read with
        {
            Lines = [.. read.Lines.Select(l => l with { Quantity = -l.Quantity, Net = -l.Net })],
            Allowances = [.. read.Allowances.Select(a => a with { Amount = -a.Amount })],
            Taxes = [.. read.Taxes.Select(t => t with { Net = -t.Net, Tax = -t.Tax })],
            Totals = read.Totals is not { } s ? null : new ReadTotalsDto(-s.Lines, -s.Net, -s.Tax, -s.Gross, -s.Prepaid, -s.Rounding, -s.Payable),
        };
    }
}
