using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Invoicing;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Invoicing.Pages.CreditNotes;

/// <summary>The view of a credit note or a cancellation invoice (<c>/invoicing/CreditNotes/Details?id=</c>): final once it is issued.</summary>
[RequireRight(InvoicingModule.Read)]
public sealed class DetailsModel(IServiceProvider services) : DocumentViewPage(services)
{
    protected override string TypeId => InvoicingDocuments.CreditNote;

    protected override string Icon => InvoicingModule.CreditNoteIcon;

    protected override bool ShowsPaper => true;

    protected override Task<DocumentPanel?> PanelAsync(DocumentDto document, CancellationToken ct) => InvoicePanel.LoadAsync(HttpContext.RequestServices, document, Language, ct);
}
