using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Sales;
using MatBiz.Sales;
using MatBiz.Sales.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Sales.Pages.Orders;

/// <summary>
/// The view of an order (<c>/sales/Orders/Details?id=</c>): its actions, what it was made from and what was made from it. A delivery note is made through
/// <see cref="DeliveryService.CreateFromOrderAsync"/> (W-02), as on the tab "Lieferungen".
/// </summary>
[RequireRight(SalesModule.OrdersRead)]
public sealed class DetailsModel(IServiceProvider services, DeliveryService deliveries) : DocumentViewPage(services)
{
    protected override string TypeId => SalesDocuments.Order;

    protected override string Icon => SalesModule.OrderIcon;

    protected override string SuccessorHandler => "Take";

    /// <summary>Takes the order over into a draft of <paramref name="target"/> and opens it; a delivery note gets everything still open.</summary>
    public async Task<IActionResult> OnPostTakeAsync(string? target, CancellationToken ct)
    {
        if (target != SalesDocuments.Delivery)
        {
            return await OnPostSuccessorAsync(target, ct);
        }

        try
        {
            var delivery = await deliveries.CreateFromOrderAsync(Id, ct: ct);
            Flash(T("sales.Delivery.Made"));
            return Redirect("/sales/Deliveries/Edit?id=" + delivery.Id);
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

    /// <summary>Nothing more is delivered from a completed order.</summary>
    protected override bool OffersSuccessor(DocumentDto document, DocumentTypeDto type, DocumentTypeDto target)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(target);
        return target.Id != SalesDocuments.Delivery || document.State != OrderStates.Completed;
    }
}
