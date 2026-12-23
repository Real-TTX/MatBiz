using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Texts;
using MatBiz.Rendering;

namespace MatBiz.Invoicing.Business;

/// <summary>
/// The title of a credit note on paper: "Stornorechnung" for all of an invoice, "Rechnungskorrektur" for a part. In German tax law "Gutschrift" is an
/// invoice the customer writes, so the word stays in the pages.
/// </summary>
internal sealed class CreditNotePrint : IPrintCustomizer
{
    public string TypeId => InvoicingDocuments.CreditNote;

    public PrintDocument Customize(DocumentDto document, PrintDocument print)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(print);
        return document.Kind == DocumentKind.Cancellation
            ? print with { Title = Text.In(BizLanguages.Normalize(document.Language), "invoicing.Print.Cancellation") }
            : print;
    }
}
