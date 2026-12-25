using MatBiz.Contracts;
using MatBiz.Contracts.Production;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Production;
using MatBiz.Production.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Production.Pages;

/// <summary>Ends an order although not everything is made (<c>/production/Close?id=</c>), and asks what became of the rest of its components: back in the stock, or used up.</summary>
[RequireRight(ProductionModule.Write)]
public sealed class CloseModel(ProductionOrderService orders, IBizHost host) : ProductionPage(host)
{
    /// <summary>The rest of the components stays in the stock.</summary>
    public const string Back = "back";

    /// <summary>The rest of the components was used up.</summary>
    public const string Used = "used";

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The id of the report of what was used up: pressing the button twice makes one.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary><see cref="Back"/> or <see cref="Used"/>.</summary>
    [BindProperty]
    public string? Material { get; set; } = Back;

    public ProductionOrderDto Order { get; private set; } = null!;

    /// <summary>The components the order did not take yet.</summary>
    public IReadOnlyList<OrderComponentDto> Left => [.. Order.Components.Where(c => c.ActualQuantity > c.ConsumedQuantity)];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Key = Guid.CreateVersion7();
        return await LoadAsync(ct) ? Page() : NotFound();
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            try
            {
                var order = Material == Used
                    ? await orders.CompleteAsync(Id, new CompleteInput { RequestId = Key, Quantity = 0m }, Revision, ct)
                    : await orders.CloseAsync(Id, Revision, ct);
                Flash(Text.T("production.Flash.Closed", order.Number));
                return Redirect(ProductionView.Order(Id));
            }
            catch (BizConflictException)
            {
                AddError(null, Text.T("production.Error.Conflict"));
                return await LoadAsync(ct) ? Page() : NotFound();
            }
        },
        ex => ex.Field?.StartsWith("components[", StringComparison.Ordinal) == true

            // which numbers were used up is asked where numbers are asked for
            ? Task.FromResult<IActionResult>(Redirect(ProductionView.Complete(Id) + "&quantity=0"))
            : BackTo(ProductionView.Order(Id))(ex));

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await orders.FindAsync(Id, ct) is not { Status: ProductionStatus.Started, CompletedQuantity: > 0m } order)
        {
            return false;
        }

        (Order, Revision) = (order, order.Revision);
        return true;
    }
}
