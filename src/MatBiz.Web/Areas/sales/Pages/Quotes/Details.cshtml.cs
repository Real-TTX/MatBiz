using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Sales;
using MatBiz.Sales;
using MatBiz.Sales.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Sales.Pages.Quotes;

/// <summary>
/// The view of a quote (<c>/sales/Quotes/Details?id=</c>): its actions, "Als Auftrag übernehmen" through <see cref="SalesService.ToOrderAsync"/>
/// (a quote that is only sent is accepted with it) and "Kopieren".
/// </summary>
[RequireRight(SalesModule.QuotesRead)]
public sealed class DetailsModel(IServiceProvider services, SalesService sales) : DocumentViewPage(services)
{
    protected override string TypeId => SalesDocuments.Quote;

    protected override string Icon => SalesModule.QuoteIcon;

    protected override string SuccessorHandler => "ToOrder";

    /// <summary>Makes the order from everything that is open and opens it.</summary>
    public async Task<IActionResult> OnPostToOrderAsync(CancellationToken ct)
    {
        try
        {
            var order = await sales.ToOrderAsync(Id, ct: ct);
            Flash(T("sales.ToOrder.Done", order.Number ?? string.Empty));
            return Redirect("/sales/Orders/Edit?id=" + order.Id);
        }
        catch (BizException ex) when (Refusal(ex) is { } refused)
        {
            return refused;
        }
        catch (BizException ex)
        {
            AddError(null, T(ex.TextKey, [.. ex.Args]));
            return await ShowAgainAsync(ct);
        }
    }

    /// <summary>An accepted quote becomes an order; a sent one too, for whoever may accept it.</summary>
    protected override bool OffersSuccessor(DocumentDto document, DocumentTypeDto type, DocumentTypeDto target) =>
        target.Id != SalesDocuments.Order || document.State == QuoteStates.Accepted || (document.State == QuoteStates.Sent && type.CanWrite);
}
