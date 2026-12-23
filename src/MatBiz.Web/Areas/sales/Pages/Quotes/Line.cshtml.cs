using MatBiz.Contracts.Sales;
using MatBiz.Sales;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sales.Pages.Quotes;

/// <summary>The page of one line of a quote (<c>/sales/Quotes/Line?document=</c>).</summary>
[RequireRight(SalesModule.QuotesRead)]
public sealed class LineModel(IServiceProvider services) : DocumentLinePage(services)
{
    protected override string TypeId => SalesDocuments.Quote;
}
