using MatBiz.Contracts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Invoicing;
using MatBiz.Invoicing.Business;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Api.Invoicing;

/// <summary>
/// The API of invoices and credit notes under <c>/api/apps/v1/invoicing</c>: the endpoints of every document type for both
/// (<see cref="DocumentApi.MapDocumentType"/>; <c>POST invoices/from</c> makes the invoice of an order, <c>POST invoices/{id}/counter</c> a credit note),
/// one list of both, its counts, and what is open of an invoice.
/// </summary>
public sealed class InvoicingApi : IModuleApi
{
    public string ModuleId => ModuleIds.Invoicing;

    /// <summary>
    /// Maps <c>invoices</c> and <c>credit-notes</c>, <c>GET invoices</c> (the list of both with <c>status</c>, <c>kind</c>, <c>contact</c>, <c>period</c>,
    /// <c>q</c> and <c>sort</c>), <c>GET invoices/summary</c> and <c>GET invoices/{id}/balance</c>.
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        DocumentApi.MapDocumentType(module, InvoicingDocuments.Invoice, sp => sp.GetRequiredService<InvoicingDefaults>().Invoice, list: false);
        DocumentApi.MapDocumentType(module, InvoicingDocuments.CreditNote);

        module.MapGet("/invoices", (HttpRequest request, InvoiceService invoices, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await invoices.ListAsync(ListRequests.Read(request, invoices.ListDefinition(), pageSize: true), ct))))
            .RequireRight(InvoicingModule.Read)
            .Produces<PageResult<InvoiceListItem>>();

        module.MapGet("/invoices/summary", (InvoiceService invoices, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await invoices.SummaryAsync(ct))))
            .RequireRight(InvoicingModule.Read)
            .Produces<InvoiceSummaryDto>();

        module.MapGet("/invoices/{id:guid}/balance", (Guid id, InvoiceService invoices, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await invoices.BalanceAsync(id, ct) ?? throw new BizException("not_found", "doc.Error.NotFound"))))
            .RequireRight(InvoicingModule.Read)
            .Produces<InvoiceBalanceDto>();
    }
}
