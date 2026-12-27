using MatBiz.Contracts;
using MatBiz.Contracts.Service;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Service;
using MatBiz.Service.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Service.Pages.Orders;

/// <summary>Finishes a service order (<c>/service/Orders/Complete?id=</c>): it asks what was done.</summary>
[RequireRight(ServiceModule.Write)]
public sealed class CompleteModel(ServiceOrderService orders, IBizHost host) : ServicePageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Resolution { get; set; }

    /// <summary>The day the work was done.</summary>
    [BindProperty]
    public DateOnly? DoneDate { get; set; }

    public ServiceOrderDto Order { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await orders.FindAsync(Id, ct) is not { } order)
        {
            return NotFound();
        }

        (Order, Resolution, Revision, DoneDate) = (order, order.Resolution, order.Revision, order.SuggestedDoneDate);
        return ServiceRules.CanFollow(order.Status, ServiceOrderStatus.Done) ? Page() : Redirect(ServiceView.Order(Id));
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            if (string.IsNullOrWhiteSpace(Resolution))
            {
                // an empty field takes back what stood there, it never counts as the text of before
                throw new BizException("resolution_required", "service.Error.ResolutionRequired") { Field = nameof(Resolution) };
            }

            Flash(Text.T("service.Flash.Completed", (await orders.SetStatusAsync(Id, ServiceOrderStatus.Done, Resolution, Revision, DoneDate, ct)).Number));
            return Redirect(ServiceView.Order(Id));
        },
        ex =>
        {
            AddError(ex.Field is nameof(Resolution) or nameof(DoneDate) ? ex.Field : null, Said(ex));
            return ShowAsync(ct);
        });

    /// <summary>The form with what stands in it.</summary>
    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await orders.FindAsync(Id, ct) is not { } order)
        {
            return NotFound();
        }

        (Order, Revision) = (order, order.Revision);
        return Page();
    }
}
