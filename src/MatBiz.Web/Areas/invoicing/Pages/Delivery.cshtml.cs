using MatBiz.Contracts;
using MatBiz.Invoicing;
using MatBiz.Invoicing.Business;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Invoicing.Pages;

/// <summary>
/// "In Rechnung stellen" (<c>/invoicing/Delivery?id=</c> a delivery note, W-02): its button posts to <c>Start</c>, which makes the draft of the invoice at once,
/// or opens this page when its order has more delivery notes that are not billed: those chosen go into one draft.
/// </summary>
[RequireRight(InvoicingModule.Write)]
public sealed class DeliveryModel(DeliveryInvoicing invoicing, IBizHost host) : UiPageModel
{
    /// <summary>The delivery note the button was pressed at.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The delivery notes that go into the draft.</summary>
    [BindProperty]
    public List<Guid> Picked { get; set; } = [];

    /// <summary>What can be billed: this one first, then the other ones of its order.</summary>
    public IReadOnlyList<BillableDelivery> Deliveries { get; private set; } = [];

    public string Language => BizLanguages.Normalize(host.Actor.Language);

    /// <summary>The page of the delivery note.</summary>
    public string BackHref => "/Open/" + Contracts.Sales.SalesDocuments.Delivery + "/" + Id.ToString("D");

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(async () =>
    {
        Picked = [Id];
        return await ShowAsync(ct);
    });

    /// <summary>The button at the delivery note: the draft at once when there is nothing to choose, else the choice.</summary>
    public Task<IActionResult> OnPostStartAsync(CancellationToken ct) => RunAsync(async () =>
        (await invoicing.ForAsync(Id, ct)).Count > 1 ? Redirect(DeliveryInvoicing.Page + "?id=" + Id.ToString("D")) : await CreateAsync([Id], ct));

    /// <summary>The draft over the delivery notes chosen.</summary>
    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(async () =>
    {
        if (Picked.Count == 0)
        {
            AddError(nameof(Picked), Text.In(Language, "invoicing.Error.PickDelivery"));
            return await ShowAsync(ct);
        }

        // only what the page offers: nobody bills another order with it
        var offered = await invoicing.ForAsync(Id, ct);
        return await CreateAsync([.. offered.Select(d => d.Id).Where(Picked.Contains)], ct);
    });

    private async Task<IActionResult> CreateAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            throw new BizException(DeliveryInvoicing.NothingToInvoice, "invoicing.Error.NothingToInvoice");
        }

        var draft = await invoicing.CreateAsync(ids, ct);
        Flash(Text.In(Language, "invoicing.Delivery.Done"));
        return Redirect(InvoicingModule.InvoicePages + "/Edit?id=" + draft.Id);
    }

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        Deliveries = await invoicing.ForAsync(Id, ct);
        if (Deliveries.Count > 0)
        {
            return Page();
        }

        FlashError(Text.In(Language, "invoicing.Error.NothingToInvoice"));
        return Redirect(BackHref);
    }

    /// <summary>A refusal shows on the choice (what was ticked stays), or, when nothing is left to choose, at the delivery note.</summary>
    private async Task<IActionResult> RunAsync(Func<Task<IActionResult>> step)
    {
        try
        {
            return await step();
        }
        catch (BizException ex) when (ex.Code == BizActor.ForbiddenCode)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex) when (ex.Code is "not_found" or "module_off" or "no_company")
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            var said = Text.In(Language, ex.TextKey, [.. ex.Args]);
            Deliveries = await invoicing.ForAsync(Id, HttpContext.RequestAborted);
            if (Deliveries.Count < 2)
            {
                FlashError(said);
                return Redirect(BackHref);
            }

            AddError(null, said);
            return Page();
        }
    }
}
