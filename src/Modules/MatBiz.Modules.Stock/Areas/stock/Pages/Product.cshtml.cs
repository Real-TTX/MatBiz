using System.Globalization;
using MatBiz.Modules.Stock.Data;
using MatBiz.Modules.Stock.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Stock.Pages;

/// <summary>One article in the stock: per warehouse, the reservations, the last movements; booking, counting, transferring, the reorder point.</summary>
[RequirePermission(StockModule.Permissions.Read)]
public sealed class ProductModel(StockService stock, IPlatformContext platform, IRecordLinks links) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty]
    public long? WarehouseId { get; set; }

    [BindProperty]
    public long? ToWarehouseId { get; set; }

    [BindProperty]
    public decimal? Quantity { get; set; }

    [BindProperty]
    public string? Note { get; set; }

    [BindProperty]
    public decimal? Minimum { get; set; }

    public StockRow Row { get; private set; } = null!;

    public List<(Warehouse Warehouse, decimal Quantity)> Levels { get; private set; } = [];

    public List<StockReservation> Reservations { get; private set; } = [];

    public List<StockMovement> Movements { get; private set; } = [];

    public Dictionary<long, Warehouse> WarehouseById { get; private set; } = [];

    public List<SelectListItem> Warehouses { get; private set; } = [];

    public string? Error { get; private set; }

    public bool CanBook => platform.Has(StockModule.Permissions.Book);

    public bool CanManage => platform.Has(StockModule.Permissions.Manage);

    public string? ProductHref => links.Href("products.product", Id);

    public string? ReferenceHref(StockMovement m) => links.Href(m.ReferenceType, m.ReferenceId);

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    public Task<IActionResult> OnPostReceiveAsync() => BookAsync(MovementKind.Receipt);

    public Task<IActionResult> OnPostIssueAsync() => BookAsync(MovementKind.Issue);

    public async Task<IActionResult> OnPostCountAsync()
    {
        if (!CanBook)
        {
            return Forbid();
        }

        var (_, error) = await stock.CountAsync(Id, WarehouseId, Quantity ?? -1, string.IsNullOrWhiteSpace(Note) ? null : Note, HttpContext.RequestAborted);
        return await DoneAsync(error, "Die Inventur ist gebucht.");
    }

    public async Task<IActionResult> OnPostTransferAsync()
    {
        if (!CanBook)
        {
            return Forbid();
        }

        var error = WarehouseId is null || ToWarehouseId is null
            ? "Bitte wähle beide Lager."
            : await stock.TransferAsync(Id, WarehouseId.Value, ToWarehouseId.Value, Quantity ?? 0, Note, HttpContext.RequestAborted);
        return await DoneAsync(error, "Die Umbuchung ist gebucht.");
    }

    public async Task<IActionResult> OnPostMinimumAsync()
    {
        if (!CanManage)
        {
            return Forbid();
        }

        return await DoneAsync(await stock.SetMinimumAsync(Id, Minimum, HttpContext.RequestAborted), "Der Meldebestand ist gespeichert.");
    }

    private async Task<IActionResult> BookAsync(MovementKind kind)
    {
        if (!CanBook)
        {
            return Forbid();
        }

        if (Quantity is not > 0)
        {
            return await DoneAsync("Die Menge muss größer als 0 sein.", null);
        }

        var quantity = kind == MovementKind.Issue ? -Quantity.Value : Quantity.Value;
        var (_, error) = await stock.BookAsync(new Booking(Id, WarehouseId, kind, quantity, Note: string.IsNullOrWhiteSpace(Note) ? null : Note.Trim()), allowNegative: false, HttpContext.RequestAborted);
        return await DoneAsync(error, kind == MovementKind.Receipt ? "Der Zugang ist gebucht." : "Der Abgang ist gebucht.");
    }

    private async Task<IActionResult> DoneAsync(string? error, string? success)
    {
        if (error is null)
        {
            Flash(success!);
            return Redirect($"/stock/Product?id={Id}");
        }

        Error = error;
        return await LoadAsync() ? Page() : NotFound();
    }

    private async Task<bool> LoadAsync()
    {
        if (await stock.RowAsync(Id, HttpContext.RequestAborted) is not { } row)
        {
            return false;
        }

        Row = row;
        await stock.DefaultWarehouseAsync(HttpContext.RequestAborted);
        Levels = await stock.LevelsAsync(Id, HttpContext.RequestAborted);
        WarehouseById = Levels.ToDictionary(l => l.Warehouse.Id, l => l.Warehouse);
        Warehouses = [.. Levels.Select(l => new SelectListItem($"{l.Warehouse.Code} · {l.Warehouse.Name}", l.Warehouse.Id.ToString(CultureInfo.InvariantCulture)))];
        Reservations = await stock.ReservationsAsync(Id, HttpContext.RequestAborted);
        Movements = await stock.Movements().Where(m => m.ProductId == Id).OrderByDescending(m => m.Id).Take(50).ToListAsync(HttpContext.RequestAborted);
        Minimum ??= row.MinQuantity;
        ViewData["OwnHead"] = true;
        ViewData["ActiveHref"] = "/stock";
        Head(row.Name, row.Number, ("Artikel & Lager", null), ("Bestände", "/stock"), (row.Name, null));
        return true;
    }
}
