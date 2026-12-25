using MatBiz.Contracts.Used;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Used.Pages.Vouchers;

/// <summary>The page of one line of a purchase voucher (<c>/used/Vouchers/Line?id=</c>).</summary>
[RequireRight(UsedRights.Margin)]
public sealed class LineModel(IServiceProvider services) : DocumentLinePage(services)
{
    protected override string TypeId => UsedDocuments.Voucher;
}
