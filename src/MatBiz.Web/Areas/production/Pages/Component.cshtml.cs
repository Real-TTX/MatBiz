using MatBiz.Contracts;
using MatBiz.Contracts.Production;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Production;
using MatBiz.Production.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Production.Pages;

/// <summary>What a started order really takes of a component (<c>/production/Component?id=&amp;component=</c>).</summary>
[RequireRight(ProductionModule.Write)]
public sealed class ComponentModel(ProductionOrderService orders, IBizHost host) : ProductionPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid Component { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Quantity { get; set; }

    public ProductionOrderDto Order { get; private set; } = null!;

    public OrderComponentDto Part { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        Quantity = ProductionView.Field(Part.ActualQuantity);
        return Page();
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var quantity = Number(Quantity, nameof(Quantity));
            if (!ModelState.IsValid)
            {
                return await LoadAsync(ct) ? Page() : NotFound();
            }

            try
            {
                await orders.SetActualAsync(Id, Component, quantity, Revision, ct);
                Flash(Text.T("production.Flash.Actual"));
                return Redirect(ProductionView.Order(Id));
            }
            catch (BizConflictException)
            {
                AddError(null, Text.T("production.Error.Conflict"));
                return await LoadAsync(ct) ? Page() : NotFound();
            }
        },
        async ex =>
        {
            AddError(ex.Field, Said(ex));
            return await LoadAsync(ct) ? Page() : NotFound();
        });

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await orders.FindAsync(Id, ct) is not { } order || order.Components.FirstOrDefault(c => c.ComponentId == Component) is not { } part)
        {
            return false;
        }

        (Order, Part, Revision) = (order, part, order.Revision);
        return true;
    }
}
