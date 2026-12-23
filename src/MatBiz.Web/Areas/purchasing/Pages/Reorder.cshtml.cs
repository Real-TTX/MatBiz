using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>
/// "Bestellvorschlag" (<c>/purchasing/Reorder</c>): what should be ordered, with a check for each item; "Bestellungen anlegen" makes one draft for each
/// supplier. Quantities are changed there. 404 without the module stock. The card on the page of the stock posts here too.
/// </summary>
[RequireRight(PurchasingModule.Read)]
public sealed class ReorderModel(ReorderService reorder, IBizHost host) : PurchasingPage(host)
{
    /// <summary>The items that are checked.</summary>
    [BindProperty]
    public List<Guid> Items { get; set; } = [];

    public ReorderProposalDto Proposal { get; private set; } = null!;

    public bool CanOrder => reorder.CanOrder;

    /// <summary>Whether an item is checked: every one with a supplier until somebody chose.</summary>
    public bool IsChosen(ReorderLineDto line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.SupplierId is not null && (HttpContext.Request.Method != "POST" || Items.Contains(line.ItemId));
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ? Page() : NotFound();

    /// <summary>"Bestellungen anlegen": one draft for each supplier; what somebody ordered meanwhile is left out and said.</summary>
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!reorder.CanOrder)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!reorder.Available)
        {
            return NotFound();
        }

        if (Items.Count == 0)
        {
            AddError(null, Text.T("purchasing.Error.NothingChosen"));
            return await LoadAsync(ct) ? Page() : NotFound();
        }

        ReorderResultDto? made = null;
        if (!await TryAsync(async () => made = await reorder.CreateOrdersAsync(new ReorderOrdersInput(Items), ct)))
        {
            return await LoadAsync(ct) ? Page() : NotFound();
        }

        Flash(Message(made!));
        return Redirect(made!.Orders is [var one] ? "/purchasing/Edit?id=" + one.OrderId.ToString("D") : made.Orders.Count > 1 ? "/purchasing?state=" + PurchaseOrderStates.Draft + "&view=all" : "/purchasing/Reorder");
    }

    private static string Message(ReorderResultDto made)
    {
        var parts = new List<string>();
        if (made.Orders.Count > 0)
        {
            parts.Add(made.Orders.Count == 1 ? Text.T("purchasing.Reorder.Made.One") : Text.T("purchasing.Reorder.Made", made.Orders.Count));
        }

        if (made.Covered.Count > 0)
        {
            parts.Add(made.Covered.Count == 1 ? Text.T("purchasing.Reorder.AlreadyCovered.One") : Text.T("purchasing.Reorder.AlreadyCovered", made.Covered.Count));
        }

        if (made.WithoutSupplier.Count > 0)
        {
            parts.Add(made.WithoutSupplier.Count == 1 ? Text.T("purchasing.Reorder.LostSupplier.One") : Text.T("purchasing.Reorder.LostSupplier", made.WithoutSupplier.Count));
        }

        return string.Join(' ', parts);
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (!reorder.Available)
        {
            return false;
        }

        Proposal = await reorder.ProposeAsync(ct);
        return true;
    }
}
