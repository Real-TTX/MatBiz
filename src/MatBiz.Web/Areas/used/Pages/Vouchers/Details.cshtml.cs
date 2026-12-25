using MatBiz.Contracts.Used;
using MatBiz.Used;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Used.Pages.Vouchers;

/// <summary>The view of a purchase voucher (<c>/used/Vouchers/Details?id=</c>): its paper to sign, its files, and cancelling it.</summary>
[RequireRight(UsedRights.Margin)]
public sealed class DetailsModel(IServiceProvider services) : DocumentViewPage(services)
{
    protected override string TypeId => UsedDocuments.Voucher;

    protected override string Icon => UsedModule.VoucherIcon;
}
