using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Sales;
using MatBiz.Sales;
using MatBiz.Sales.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sales.Pages.Quotes;

/// <summary>The editor of a quote (<c>/sales/Quotes/Edit</c>); a new one starts with the settings of the module (<see cref="SalesDefaults"/>).</summary>
[RequireRight(SalesModule.QuotesRead)]
public sealed class EditModel(IServiceProvider services, SalesDefaults defaults) : DocumentEditPage(services)
{
    protected override string TypeId => SalesDocuments.Quote;

    protected override DocumentDefaults Defaults => defaults.For(TypeId);
}
