using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Companies;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Rendering.EInvoicing;

namespace MatBiz.Kernel.Documents.Reading;

/// <summary>What the codes of an invoice in the terms of EN 16931 mean here (W-04): for a module that gets an invoice from somewhere else than <see cref="IInvoiceFileReader"/>.</summary>
public static class InvoiceTerms
{
    /// <summary>Whether an invoice of the kind <paramref name="code"/> (BT-3, UNTDID 1001) takes back.</summary>
    public static bool IsCreditNote(string? code) => InvoiceCodes.IsCreditNote(code);

    /// <summary>The word for the unit <paramref name="code"/> (BT-130, UN/ECE Recommendation 20): ours, or the code itself when there is none.</summary>
    public static string? Unit(string? code) => InvoiceCodes.Unit(code);

    /// <summary>
    /// What a recogniser <paramref name="found"/>, completed with what MatBiz read itself in the text of the same file (C-06). What the recogniser left out comes
    /// from <paramref name="guess"/>: with an account that is missing the warning about a new one would be missing too. The total of the text counts when the recogniser names
    /// another one that does not add up: a difference to the lines is then said, not hidden. Applied twice it is the same. Whether the whole file was read is what the recogniser says.
    /// </summary>
    /// <param name="found">What the recogniser says.</param>
    /// <param name="guess">What MatBiz read itself; null for nothing.</param>
    public static ReadInvoiceDto Completed(ReadInvoiceDto found, ReadInvoiceDto? guess)
    {
        ArgumentNullException.ThrowIfNull(found);
        if (guess is null)
        {
            return found;
        }

        var own = guess.Kind == found.Kind ? guess : Turned(guess);
        var totals = TotalsOf(found.Totals, own.Totals);
        var discount = found.CashDiscountPercent > 0m ? found : own;
        return found with
        {
            Seller = SellerOf(found.Seller, own.Seller),
            Number = found.Number ?? own.Number,
            InvoiceDate = found.InvoiceDate ?? own.InvoiceDate,
            SupplyDate = found.SupplyDate ?? own.SupplyDate,
            SupplyDateTo = found.SupplyDate is null ? own.SupplyDateTo : found.SupplyDateTo,
            DueDate = found.DueDate ?? own.DueDate,
            OrderReference = found.OrderReference ?? own.OrderReference,
            PrecedingInvoice = found.PrecedingInvoice ?? own.PrecedingInvoice,
            Currency = found.Currency ?? own.Currency,
            Taxes = found.Taxes.Count == 0 && Fits(own.Taxes, totals) ? own.Taxes : found.Taxes,
            Totals = totals,
            PaymentTerms = found.PaymentTerms ?? own.PaymentTerms,
            CashDiscountPercent = discount.CashDiscountPercent,
            CashDiscountDays = discount.CashDiscountDays,
        };
    }

    /// <summary>
    /// The totals of the recogniser when they add up or the total of the text is one of them; it fills in one they lack, and it counts when they name another. What was paid
    /// before and the rounding are always those of the recogniser: the text is not asked for them.
    /// </summary>
    private static ReadTotalsDto? TotalsOf(ReadTotalsDto? found, ReadTotalsDto? own) => (found, own) switch
    {
        (_, null or { Gross: null }) => found,
        (null, _) => own,
        _ when own.Gross == found.Gross || own.Gross == found.Payable || own.Gross == found.Net => found,
        ({ Net: { } net, Tax: { } tax, Gross: { } gross }, _) when Math.Abs(net + tax - gross) <= StatedTotals.Tolerance => found,
        ({ Gross: null, Payable: null }, _) => found with { Gross = own.Gross, Payable = own.Gross - found.Prepaid + found.Rounding },
        _ => own with { Prepaid = found.Prepaid, Rounding = found.Rounding, Payable = own.Gross - found.Prepaid + found.Rounding },
    };

    private static ReadPartyDto? SellerOf(ReadPartyDto? found, ReadPartyDto? own)
    {
        if (own is null || own == new ReadPartyDto())
        {
            return found;
        }

        found ??= new ReadPartyDto();
        return found with
        {
            Name = found.Name ?? own.Name,
            VatId = VatId.LooksValid(found.VatId) ? found.VatId : own.VatId ?? found.VatId,
            Iban = Iban.IsValid(found.Iban) ? found.Iban : own.Iban ?? found.Iban,
        };
    }

    /// <summary>Whether amounts per tax belong to these totals: with others they would say something else than the paper.</summary>
    private static bool Fits(IReadOnlyList<ReadTaxDto> taxes, ReadTotalsDto? totals)
    {
        bool Same(decimal? total, decimal sum) => total is not { } amount || Math.Abs(amount - sum) <= StatedTotals.Tolerance;
        return totals is not null && Same(totals.Net, taxes.Sum(t => t.Net)) && Same(totals.Tax, taxes.Sum(t => t.Tax)) && Same(totals.Gross, taxes.Sum(t => t.Net + t.Tax));
    }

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

        return gross <= 0m ? read : Turned(read);
    }

    /// <summary>The same with the other sign.</summary>
    private static ReadInvoiceDto Turned(ReadInvoiceDto read) => read with
    {
        Lines = [.. read.Lines.Select(l => l with { Quantity = -l.Quantity, Net = -l.Net })],
        Allowances = [.. read.Allowances.Select(a => a with { Amount = -a.Amount })],
        Taxes = [.. read.Taxes.Select(t => t with { Net = -t.Net, Tax = -t.Tax })],
        Totals = read.Totals is not { } s ? null : new ReadTotalsDto(-s.Lines, -s.Net, -s.Tax, -s.Gross, -s.Prepaid, -s.Rounding, -s.Payable),
    };
}
