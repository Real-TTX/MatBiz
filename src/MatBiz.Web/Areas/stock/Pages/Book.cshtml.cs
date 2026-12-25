using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Texts;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Stock.Pages;

/// <summary>
/// Books a receipt or an issue by hand (<c>/stock/Book?item=&amp;kind=Issue&amp;location=</c>). What a unit cost is asked only of whoever may see purchase
/// prices. Other modules add fields through the extensions of lines (K-13: serial numbers).
/// </summary>
[RequireRight(StockModule.Book)]
public sealed class BookModel(StockService stock, LocationService locations) : StockFormPage(stock, locations)
{
    [BindProperty(SupportsGet = true)]
    public StockMovementKind Kind { get; set; } = StockMovementKind.Receipt;

    [BindProperty(SupportsGet = true, Name = "location")]
    public Guid? LocationId { get; set; }

    [BindProperty]
    public string? Quantity { get; set; }

    [BindProperty]
    public string? UnitCost { get; set; }

    [BindProperty]
    public DateOnly? MovementDate { get; set; }

    [BindProperty]
    public string? Note { get; set; }

    /// <summary>What was typed into the fields of the extensions, by <c>&lt;extension&gt;.&lt;key&gt;</c>.</summary>
    [BindProperty(Name = nameof(Ext))]
    public Dictionary<string, string?> Ext { get; set; } = [];

    /// <summary>The fields other modules add.</summary>
    public IReadOnlyList<(string ExtensionId, LineFieldDto Field)> Fields { get; private set; } = [];

    /// <summary>Whether the form shows fields nobody saw yet, and booked nothing for that.</summary>
    public bool HasNewFields { get; private set; }

    public bool SeesCosts => Stock.SeesCosts;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        await LoadAsync(ct);
        Fields = await Stock.FieldsAsync(ItemId, 0m, locationId: LocationId, ct: ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(bool next, CancellationToken ct)
    {
        var typed = Number(Quantity, nameof(Quantity));
        if (typed < 0m)
        {
            AddError(nameof(Quantity), Text.T("stock.Error.QuantityPositive", MatBiz.Domain.Stock.StockRules.MaxQuantity));
        }

        var quantity = Kind == StockMovementKind.Issue ? -typed : typed;
        var cost = SeesCosts && Kind == StockMovementKind.Receipt ? Number(UnitCost, nameof(UnitCost)) : null;
        Fields = await Stock.FieldsAsync(ItemId, quantity ?? 0m, StockView.Typed(Ext), LocationId, ct);

        // the item was chosen in this form (or another one than before): its fields are shown first, with everything that was typed. An empty field is posted too
        if (ModelState.IsValid && quantity is not null && Fields.Where(f => f.Field.Type is not (LineFieldType.Bool or LineFieldType.Info)).GroupBy(f => f.ExtensionId, StringComparer.Ordinal)
                .Any(e => e.All(f => !Ext.ContainsKey(f.ExtensionId + "." + f.Field.Key))))
        {
            HasNewFields = true;
            await LoadAsync(ct);
            return Page();
        }

        var data = StockView.Extensions(Fields, Ext, key => AddError($"Ext[{key}]", Text.T("stock.Error.Number")));
        MovementDto? booked = null;
        if (await TryAsync(
                async () => booked = await Stock.BookAsync(
                    new BookingInput { ItemId = ItemId, LocationId = LocationId, Quantity = quantity, UnitCost = cost, MovementDate = MovementDate, Note = Note, Extensions = data }, ct),
                field => field switch
                {
                    nameof(BookingInput.LocationId) => "location",
                    { } ext when ext.StartsWith(LineExtensionsResult.Prefix, StringComparison.Ordinal) => $"Ext[{ext[LineExtensionsResult.Prefix.Length..]}]",
                    _ => field,
                }))
        {
            Flash(Text.T("stock.Booked", StockView.Signed(booked!.Quantity, booked.Unit), booked.ItemName, StockView.Quantity(booked.Balance)));
            return After(next, $"/stock/Book?kind={Kind}&location={LocationId}");
        }

        await LoadAsync(ct);
        return Page();
    }
}
