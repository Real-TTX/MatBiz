using MatBiz.Contracts.Used;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Used.Pages.Vouchers;

/// <summary>The list of the purchase vouchers (<c>/used/Vouchers</c>).</summary>
[RequireRight(UsedRights.Margin)]
public sealed class IndexModel(IServiceProvider services) : DocumentListPage(services)
{
    protected override string TypeId => UsedDocuments.Voucher;
}
