using MatBiz.Contracts;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>
/// "Wareneingang" (<c>/purchasing/Receive</c>): the orders whose goods are expected; with <c>?id=</c> one of them with what is open. "Alles angekommen"
/// books it with one click, "Mengen anpassen" makes a draft with everything open. No price is on it: it is the page of whoever only books goods in.
/// </summary>
[RequireRight(PurchasingModule.Receive)]
public sealed class ReceiveModel(ReceiptService receipts, ICompanyClock clock, IBizHost host) : PurchasingPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public string? DeliveryNote { get; set; }

    [BindProperty]
    public DateOnly? ReceiptDate { get; set; }

    [BindProperty]
    public Guid? LocationId { get; set; }

    /// <summary>The orders whose goods are expected; empty when one is shown.</summary>
    public IReadOnlyList<ExpectedOrderDto> Expected { get; private set; } = [];

    /// <summary>The order that is shown; null for the list.</summary>
    public ExpectedOrderDto? Order { get; private set; }

    /// <summary>What is still open of it.</summary>
    public IReadOnlyList<OpenLineDto> Open { get; private set; } = [];

    /// <summary>The draft of a goods receipt somebody began; null for none.</summary>
    public ReceiptDto? Draft { get; private set; }

    /// <summary>The locations to choose from; empty when there is nothing to choose.</summary>
    public IReadOnlyList<Choice> Locations { get; private set; } = [];

    /// <summary>The currency of an order whose goods get no value in the stock; null for none.</summary>
    public string? NoCost { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Id is null)
        {
            Expected = await receipts.ExpectedAsync(ct);
            return Page();
        }

        ReceiptDate = await clock.TodayAsync(ct);
        return await LoadAsync(ct) ? Page() : NotFound();
    }

    /// <summary>"Alles angekommen": books everything that is open.</summary>
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        ReceiptDto? booked = null;
        var asks = false;
        if (Id is not { } id || !await TryAsync(async () =>
            {
                try
                {
                    booked = await receipts.ReceiveAsync(id, Input(), ct);
                }
                catch (DocumentProblemsException ex) when (ex.Problems.Any(p => p.Field?.StartsWith("ext.", StringComparison.Ordinal) == true))
                {
                    // a line asks for more than its quantity (serial numbers, a batch): that is typed at the line of a draft
                    (asks, booked) = (true, await receipts.CreateDraftAsync(id, Input(), ct));
                }
            }))
        {
            return await LoadAsync(ct) ? Page() : NotFound();
        }

        if (asks)
        {
            Flash(Text.T("purchasing.Receive.Asks"));
            return Redirect("/purchasing/Receipts/Edit?id=" + booked!.Id.ToString("D"));
        }

        Flash(Text.T("purchasing.Receive.Booked", booked!.Number ?? string.Empty));
        return Redirect("/purchasing/Receipts/Details?id=" + booked.Id.ToString("D"));
    }

    /// <summary>"Mengen anpassen": a draft with everything that is open, to change before it is booked.</summary>
    public async Task<IActionResult> OnPostPartAsync(CancellationToken ct)
    {
        ReceiptDto? draft = null;
        if (Id is not { } id || !await TryAsync(async () => draft = await receipts.CreateDraftAsync(id, Input(), ct)))
        {
            return await LoadAsync(ct) ? Page() : NotFound();
        }

        Flash(Text.T("purchasing.Receive.Draft"));
        return Redirect("/purchasing/Receipts/Edit?id=" + draft!.Id.ToString("D"));
    }

    private ReceiptInput Input() => new() { DeliveryNote = DeliveryNote, ReceiptDate = ReceiptDate, LocationId = LocationId };

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (Id is not { } id || await receipts.OpenAsync(id, ct) is not { } order || order.State == PurchaseOrderStates.Draft)
        {
            return false;
        }

        Order = order;
        Open = [.. order.Lines.Where(l => l.Open > 0m)];
        Draft = (await receipts.ListAsync(id, ct)).LastOrDefault(r => r.Phase == DocumentPhase.Draft);
        Locations = await LocationChoices.ListAsync(receipts, ct);
        NoCost = await receipts.CurrencyWithoutCostAsync(id, ct);
        return true;
    }
}
