using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;

namespace MatBiz.Kernel.Documents.Editing;

/// <summary>A stored document as the input that would store it again (the editor shows it, a copy starts from it).</summary>
public static class DocumentInputs
{
    /// <summary>
    /// The input of <paramref name="document"/>: every field as it is stored, the lines with their ids and their own tax case. The due date stays
    /// open when it is the one the payment term gives (so it follows a new date).
    /// </summary>
    public static DocumentInput From(DocumentDto document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new DocumentInput
        {
            Id = document.Id,
            Revision = document.Revision,
            DocumentDate = document.DocumentDate,
            SupplyDate = document.SupplyDate,
            SupplyDateTo = document.SupplyDateTo,
            DueDate = document.DueDate == DocumentMath.DueDate(document.DocumentDate, document.PaymentTermDays) ? null : document.DueDate,
            ValidUntil = document.ValidUntil,
            ContactId = document.ContactId,
            Contact = document.Contact,
            BillingAddress = document.BillingAddress,
            ShippingAddress = document.ShippingAddress,
            Currency = document.Currency,
            PriceMode = document.PriceMode,
            TaxCase = document.TaxCase,
            ExemptionReason = document.ExemptionReason,
            EInvoiceFormat = document.EInvoiceFormat,
            BuyerReference = document.BuyerReference,
            DiscountPercent = document.DiscountPercent,
            DiscountAmount = document.DiscountAmount,
            DiscountLabel = document.DiscountLabel,
            PaymentTermDays = document.PaymentTermDays,
            CashDiscountPercent = document.CashDiscountPercent,
            CashDiscountDays = document.CashDiscountDays,
            Reference = document.Reference,
            Subject = document.Subject,
            IntroText = document.IntroText,
            ClosingText = document.ClosingText,
            Language = document.Language,
            Fields = document.Fields,
            Stated = document.Stated,
            Lines = [.. document.Lines.Select(Line)],
        };
    }

    /// <summary>The input of a stored line.</summary>
    public static DocumentLineInput Line(DocumentLineDto line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new DocumentLineInput
        {
            Id = line.Id,
            Kind = line.Kind,
            ItemId = line.ItemId,
            ItemNumber = line.ItemNumber,
            Name = line.Name,
            Description = line.Description,
            Quantity = line.Quantity,
            Unit = line.Unit,
            UnitPrice = line.UnitPrice,
            DiscountPercent = line.DiscountPercent,
            StatedAmount = line.StatedAmount,
            TaxCase = line.OwnTaxCase,
            RateClass = line.RateClass,
            SourceLineId = line.SourceLineId,
            Fields = line.Fields,
            Extensions = line.Extensions,
        };
    }
}
