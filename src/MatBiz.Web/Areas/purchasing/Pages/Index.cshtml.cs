using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>The list of the purchase orders (<c>/purchasing</c>), with "Exportieren" for whoever may.</summary>
[RequireRight(PurchasingModule.Read)]
public sealed class IndexModel(IServiceProvider services) : DocumentListPage(services)
{
    /// <summary>Whether there is a reorder proposal: it needs the module stock.</summary>
    public bool HasProposal { get; } = services.GetRequiredService<ReorderService>().Available;

    public override string NewLabel => Type.Name;

    protected override string TypeId => PurchasingDocuments.Order;

    protected override string? ExportType => PurchasingDocuments.Order;
}
