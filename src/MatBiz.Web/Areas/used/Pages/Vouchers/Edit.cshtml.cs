using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Used;
using MatBiz.Used.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Used.Pages.Vouchers;

/// <summary>The editor of a purchase voucher (<c>/used/Vouchers/Edit</c>); a new one starts with the declaration of the settings (<see cref="VoucherDefaults"/>).</summary>
[RequireRight(UsedRights.Margin)]
public sealed class EditModel(IServiceProvider services, VoucherDefaults defaults) : DocumentEditPage(services)
{
    protected override string TypeId => UsedDocuments.Voucher;

    protected override DocumentDefaults Defaults => defaults.Voucher;
}
