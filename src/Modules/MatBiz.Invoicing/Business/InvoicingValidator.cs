using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;

namespace MatBiz.Invoicing.Business;

/// <summary>The rules of invoices and credit notes beyond those of the core.</summary>
internal sealed class InvoicingValidator(ICompanyReader companies) : IDocumentValidator
{
    /// <summary>A credit note without its invoice.</summary>
    public const string CreditNoteAlone = "credit_note_alone";

    /// <summary>An invoice below zero.</summary>
    public const string InvoiceNegative = "invoice_negative";

    /// <summary>An invoice (or a credit note) whose lines have no quantity: it bills nothing, and nothing could take it back.</summary>
    public const string WithoutQuantity = "invoice_without_quantity";

    /// <summary>The company has no full address (a notice; an e-invoice is refused by the core).</summary>
    public const string SellerAddressMissing = "seller_address_missing";

    /// <summary>The company has neither a tax number nor a VAT ID (a notice; an e-invoice is refused by the core).</summary>
    public const string SellerTaxIdMissing = "seller_tax_id_missing";

    public async Task ValidateAsync(DocumentValidationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Type.Id is not (InvoicingDocuments.Invoice or InvoicingDocuments.CreditNote))
        {
            return;
        }

        var document = context.Document;
        if (context.Type.Id == InvoicingDocuments.CreditNote && document.Kind == DocumentKind.Regular)
        {
            // it always takes back an invoice (POST invoices/{id}/counter). Thrown, not added: not even a draft of one is kept
            throw new BizException(CreditNoteAlone, "invoicing.Error.CreditNoteAlone");
        }

        // zero is allowed (goods given for free); below zero it would be a credit note without an invoice
        if (document.Kind == DocumentKind.Regular && document.Totals.Gross < 0m)
        {
            context.Add(InvoiceNegative, "invoicing.Problem.Negative", nameof(DocumentInput.Lines));
        }

        // goods given for free have a quantity
        var items = document.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        if (items.Count > 0 && items.All(l => l.Quantity == 0m))
        {
            context.Add(WithoutQuantity, "invoicing.Problem.NoQuantity", "Lines.Quantity");
        }

        if (document.EInvoiceFormat != EInvoiceFormat.None || await companies.CurrentAsync(ct) is not { } company)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(company.TaxNumber) && string.IsNullOrWhiteSpace(company.VatId))
        {
            context.Add(SellerTaxIdMissing, "invoicing.Problem.SellerTaxIdMissing", blocking: false);
        }

        if (string.IsNullOrWhiteSpace(company.Street) || string.IsNullOrWhiteSpace(company.PostalCode) || string.IsNullOrWhiteSpace(company.City))
        {
            context.Add(SellerAddressMissing, "invoicing.Problem.SellerAddressMissing", blocking: false);
        }
    }
}
