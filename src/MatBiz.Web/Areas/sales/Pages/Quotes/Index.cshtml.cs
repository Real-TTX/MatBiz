using MatBiz.Contracts.Sales;
using MatBiz.Sales;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sales.Pages.Quotes;

/// <summary>The list of the quotes (<c>/sales/Quotes</c>).</summary>
[RequireRight(SalesModule.QuotesRead)]
public sealed class IndexModel(IServiceProvider services) : DocumentListPage(services)
{
    protected override string TypeId => SalesDocuments.Quote;
}
