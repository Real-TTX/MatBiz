using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MatBiz.Modules.Purchasing.Data;
using MatBiz.Modules.Purchasing.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Purchasing.Pages;

/// <summary>A purchase order: head, lines (with what arrived), the next steps, goods receipts (the open quantities are suggested).</summary>
[RequirePermission(PurchasingModule.Permissions.Read)]
public sealed class DetailsModel(PurchasingService purchasing, IPlatformContext platform, IRecordLinks links, ICustomFields customFields) : PageModelBase
{
    public sealed class LineModel
    {
        [Display(Name = "Artikel")]
        public long? ProductId { get; set; }

        [Display(Name = "Text")]
        public string? Description { get; set; }

        [Display(Name = "Menge")]
        public decimal? Quantity { get; set; }

        [Display(Name = "Einzelpreis netto")]
        public decimal? UnitPrice { get; set; }
    }

    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty]
    public LineModel Line { get; set; } = new();

    [BindProperty]
    public string? Reason { get; set; }

    /// <summary>The quantities of a goods receipt, by line id.</summary>
    [BindProperty]
    public Dictionary<long, decimal> Receive { get; set; } = [];

    [BindProperty]
    public string? DeliveryNote { get; set; }

    [BindProperty]
    public DateOnly? ReceiptDate { get; set; }

    public PurchaseOrder Order { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplay> CustomValues { get; private set; } = [];

    public List<GoodsReceipt> Receipts { get; private set; } = [];

    public IReadOnlyList<(decimal Rate, decimal Net, decimal Vat)> Vat { get; private set; } = [];

    public List<SelectListItem> Products { get; private set; } = [];

    public string? ReceiveError { get; private set; }

    public string? SupplierHref => links.Href("suppliers.supplier", Order.SupplierId);

    public bool CanWrite => platform.Has(PurchasingModule.Permissions.Write);

    public bool CanReceive => platform.Has(PurchasingModule.Permissions.Receive) && PurchasingService.CanReceive(Order);

    public bool Editable => CanWrite && PurchasingService.IsEditable(Order);

    public DateOnly Today => purchasing.Today;

    public string Money(decimal amount) => Fmt.Money(amount, Order.Currency);

    public static string Quantity(decimal value) => Fmt.Number(value, value == decimal.Truncate(value) ? 0 : 3);

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    public async Task<IActionResult> OnPostLineAsync()
    {
        if (!CanWriteRight())
        {
            return Forbid();
        }

        var result = await purchasing.AddLineAsync(Id, new PurchaseLineInput
        {
            ProductId = Line.ProductId is > 0 ? Line.ProductId : null, Description = Line.Description, Quantity = Line.Quantity, UnitPrice = Line.UnitPrice,
        }, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            if (result.Errors.ContainsKey(string.Empty) || !await LoadAsync())
            {
                return NotFound();
            }

            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field == "Status" ? string.Empty : "Line." + field, message);
            }

            return Page();
        }

        return Redirect($"/purchasing/Details?id={Id}#lines");
    }

    public async Task<IActionResult> OnPostRemoveLineAsync(long lineId)
    {
        if (!CanWriteRight())
        {
            return Forbid();
        }

        if (await purchasing.RemoveLineAsync(Id, lineId, HttpContext.RequestAborted) is { } error)
        {
            Flash(error);
        }

        return Redirect($"/purchasing/Details?id={Id}#lines");
    }

    public async Task<IActionResult> OnPostPlaceAsync()
    {
        if (!CanWriteRight())
        {
            return Forbid();
        }

        var result = await purchasing.PlaceAsync(Id, HttpContext.RequestAborted);
        Flash(result.Succeeded ? "Bestellt. Drucke die Bestellung oder sende sie dem Lieferanten." : result.Errors.Values.First());
        return Redirect($"/purchasing/Details?id={Id}");
    }

    public async Task<IActionResult> OnPostCancelAsync()
    {
        if (!CanWriteRight())
        {
            return Forbid();
        }

        var result = await purchasing.CancelAsync(Id, Reason, HttpContext.RequestAborted);
        Flash(result.Succeeded ? "Die Bestellung ist storniert." : result.Errors.Values.First());
        return Redirect($"/purchasing/Details?id={Id}");
    }

    public async Task<IActionResult> OnPostReceiveAsync()
    {
        if (!platform.Has(PurchasingModule.Permissions.Receive))
        {
            return Forbid();
        }

        var input = new ReceiptInput(ReceiptDate, DeliveryNote, [.. Receive.Select(r => new ReceiptLineInput(r.Key, r.Value))]);
        var result = await purchasing.ReceiveAsync(Id, input, ct: HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            if (result.Errors.ContainsKey(string.Empty) || !await LoadAsync())
            {
                return NotFound();
            }

            ReceiveError = string.Join(" ", result.Errors.Values);
            return Page();
        }

        Flash("Der Wareneingang ist gebucht.");
        return Redirect($"/purchasing/Details?id={Id}#receipts");
    }

    private bool CanWriteRight() => platform.Has(PurchasingModule.Permissions.Write);

    private async Task<bool> LoadAsync()
    {
        if (await purchasing.FindAsync(Id, HttpContext.RequestAborted) is not { } order)
        {
            return false;
        }

        Order = order;
        CustomValues = await customFields.DisplayAsync(PurchasingModule.Records.Order, order.CustomValues, HttpContext.RequestAborted);
        Vat = PurchasingService.VatGroups(order.Lines);
        Receipts = await purchasing.ReceiptsAsync(Id, HttpContext.RequestAborted);
        if (PurchasingService.IsEditable(order))
        {
            Products = [.. (await purchasing.ProductsForAsync(order.SupplierId, HttpContext.RequestAborted)).Select(x => new SelectListItem(
                $"{x.Product.Name} ({x.Product.Number})" + (x.Price is { } p ? $" · {Fmt.Money(p.Price, order.Currency)}" + (p.IsPreferred ? " · bevorzugt" : "") : " · ohne Preis dieses Lieferanten"),
                x.Product.ProductId.ToString(CultureInfo.InvariantCulture)))];
        }

        ViewData["OwnHead"] = true;
        ViewData["ActiveHref"] = "/purchasing";
        Head($"Bestellung {order.Number}", order.SupplierName, ("Einkauf", null), ("Bestellungen", "/purchasing"), (order.Number, null));
        return true;
    }
}
