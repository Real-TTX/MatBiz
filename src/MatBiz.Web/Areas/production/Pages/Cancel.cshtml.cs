using MatBiz.Contracts;
using MatBiz.Contracts.Production;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Production;
using MatBiz.Production.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Production.Pages;

/// <summary>Asks for the reason to give up an order (<c>/production/Cancel?id=</c>), or to take back pieces that were reported (<c>&amp;output=</c>).</summary>
[RequireRight(ProductionModule.Write)]
public sealed class CancelModel(ProductionOrderService orders, IBizHost host) : ProductionPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid? Output { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    public ProductionOrderDto Order { get; private set; } = null!;

    /// <summary>The report to take back; null to give up the order.</summary>
    public ProductionOutputDto? Made { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ? Page() : NotFound();

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            try
            {
                var order = Output is { } output ? await orders.ReverseAsync(Id, output, Reason, Revision, ct) : await orders.CancelAsync(Id, Reason, Revision, ct);
                Flash(Text.T(Output is null ? "production.Flash.Cancelled" : "production.Flash.Reversed", order.Number));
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
            if (ex.Field is null)
            {
                return await BackTo(ProductionView.Order(Id))(ex);
            }

            AddError(ex.Field, Said(ex));
            return await LoadAsync(ct) ? Page() : NotFound();
        });

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await orders.FindAsync(Id, ct) is not { } order || (Output is { } output && (Made = order.Outputs.FirstOrDefault(o => o.Id == output)) is null))
        {
            return false;
        }

        (Order, Revision) = (order, order.Revision);
        return true;
    }
}
