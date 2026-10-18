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

/// <summary>The head of a purchase order: supplier (fixed once saved), dates, the supplier's reference, the notes on the order.</summary>
[RequirePermission(PurchasingModule.Permissions.Write)]
public sealed class EditModel(PurchasingService purchasing, IPlatformContext platform, ICustomFields customFields) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Lieferant")]
        public long SupplierId { get; set; }

        [Display(Name = "Bestelldatum")]
        public DateOnly? OrderDate { get; set; }

        [Display(Name = "Liefertermin")]
        public DateOnly? ExpectedDate { get; set; }

        [Display(Name = "Referenz des Lieferanten")]
        public string? SupplierReference { get; set; }

        [Display(Name = "Hinweise auf der Bestellung")]
        public string? Notes { get; set; }

        [Display(Name = "Bemerkungen")]
        public string? Remarks { get; set; }

        public OrderInput ToInput() => new()
        {
            SupplierId = SupplierId, OrderDate = OrderDate, ExpectedDate = ExpectedDate, SupplierReference = SupplierReference, Notes = Notes, Remarks = Remarks,
        };
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public PurchaseOrder? Order { get; private set; }

    public bool CanDelete => platform.Has(PurchasingModule.Permissions.Delete);

    public List<SelectListItem> Suppliers { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(long? supplierId)
    {
        if (Id is { } id)
        {
            Order = await purchasing.FindAsync(id);
            if (Order is null)
            {
                return NotFound();
            }

            if (!PurchasingService.IsEditable(Order))
            {
                return Redirect($"/purchasing/Details?id={id}");
            }

            var o = Order;
            Input = new InputModel
            {
                SupplierId = o.SupplierId, OrderDate = o.OrderDate, ExpectedDate = o.ExpectedDate, SupplierReference = o.SupplierReference, Notes = o.Notes, Remarks = o.Remarks,
            };
        }
        else
        {
            Input.SupplierId = supplierId ?? 0;
            Input.OrderDate = purchasing.Today;
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (Id is { } existing)
        {
            Order = await purchasing.FindAsync(existing);
        }

        var posted = CustomFieldPost.Read(Request.Form);
        var input = Input.ToInput() with { CustomPost = posted };
        var result = Id is { } id ? await purchasing.UpdateAsync(id, input, HttpContext.RequestAborted) : await purchasing.CreateAsync(input, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            if (result.Errors.ContainsKey(string.Empty))
            {
                return NotFound();
            }

            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal) ? field : "Input." + field, message);
            }

            await PrepareAsync();
            return Page();
        }

        Flash(Id is null ? $"Bestellung {result.Value!.Number} ist angelegt. Jetzt die Positionen." : "Gespeichert.");
        return Redirect($"/purchasing/Details?id={result.Value!.Id}");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (!CanDelete)
        {
            return Forbid();
        }

        if (Id is { } id && await purchasing.DeleteAsync(id, HttpContext.RequestAborted) is { } error)
        {
            Flash(error);
            return Redirect($"/purchasing/Details?id={id}");
        }

        Flash("Die Bestellung ist gelöscht.");
        return Redirect("/purchasing");
    }

    public CustomFieldForm CustomForm { get; private set; } = new(PurchasingModule.Records.Order, []);

    private async Task PrepareAsync()
    {
        var posted = Request.HasFormContentType ? CustomFieldPost.Read(Request.Form) : null;
        var errors = ModelState.Where(e => e.Key.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal) && e.Value is { Errors.Count: > 0 })
            .ToDictionary(e => e.Key[CustomFieldPost.Prefix.Length..], e => e.Value!.Errors[0].ErrorMessage);
        CustomForm = await customFields.FormAsync(PurchasingModule.Records.Order, Order?.CustomValues, posted, errors, HttpContext.RequestAborted);
        var title = Order is null ? "Neue Bestellung" : $"Bestellung {Order.Number}";
        ViewData["ActiveHref"] = "/purchasing";
        Head(title, Order?.SupplierName ?? "Die Nummer wird beim Speichern vergeben.", ("Einkauf", null), ("Bestellungen", "/purchasing"), (title, null));
        Suppliers = [.. (await purchasing.SuppliersAsync(HttpContext.RequestAborted)).Select(s => new SelectListItem($"{s.Name} ({s.Number})", s.SupplierId.ToString(CultureInfo.InvariantCulture)))];
        if (Order is not null && Suppliers.All(s => s.Value != Order.SupplierId.ToString(CultureInfo.InvariantCulture)))
        {
            Suppliers.Add(new SelectListItem($"{Order.SupplierName} ({Order.SupplierNumber})", Order.SupplierId.ToString(CultureInfo.InvariantCulture)));
        }
    }
}
