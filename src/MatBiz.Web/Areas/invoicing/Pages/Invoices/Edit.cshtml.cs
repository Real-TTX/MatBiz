using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Invoicing;
using MatBiz.Invoicing.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Invoicing.Pages.Invoices;

/// <summary>The editor of an invoice (<c>/invoicing/Invoices/Edit</c>); a new one starts with the settings of the module (<see cref="InvoicingDefaults"/>).</summary>
[RequireRight(InvoicingModule.Read)]
public sealed class EditModel(IServiceProvider services, InvoicingDefaults defaults) : DocumentEditPage(services)
{
    protected override string TypeId => InvoicingDocuments.Invoice;

    protected override DocumentDefaults Defaults => defaults.Invoice;
}
