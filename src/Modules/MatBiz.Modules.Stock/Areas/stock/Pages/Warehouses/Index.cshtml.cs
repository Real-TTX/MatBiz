using MatBiz.Modules.Stock.Data;
using MatBiz.Modules.Stock.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;

namespace MatBiz.Modules.Stock.Pages.Warehouses;

/// <summary>The warehouses of the tenant; the default one takes the goods of purchasing and gives those of sales.</summary>
[RequirePermission(StockModule.Permissions.Manage)]
public sealed class IndexModel(StockService stock, IPlatformContext platform) : PageModelBase
{
    public TableModel Table { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        Head("Lagerorte", platform.TenantName, ("Artikel & Lager", null), ("Lagerorte", null));
        await stock.DefaultWarehouseAsync(HttpContext.RequestAborted);
        var warehouses = await stock.WarehousesAsync(HttpContext.RequestAborted);
        Table = TableModel.Of("warehouse-table", "Lagerorte", warehouses,
        [
            (new TableColumn("Kürzel", Mono: true), w => Ui.Link(w.Code, $"/stock/Warehouses/Edit?id={w.Id}")),
            (new TableColumn("Name"), w => Ui.Text(w.Name)),
            (new TableColumn("Anschrift", HideOnPhone: true), w => Ui.TextOrNone(w.Address)),
            (new TableColumn("Standard"), w => w.IsDefault ? Ui.Pill("Standard", "accent") : Ui.None),
        ],
        w => [new RowAction("edit", "Bearbeiten", $"/stock/Warehouses/Edit?id={w.Id}")]);
    }
}
