using MatBiz.Modules.Production.Data;
using MatBiz.Modules.Production.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Production.Pages;

/// <summary>A production order: the article, the components needed, start, complete or cancel.</summary>
[RequirePermission(ProductionModule.Permissions.Read)]
public sealed class DetailsModel(ProductionService production, IPlatformContext platform, IRecordLinks links) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    public ProductionOrder Order { get; private set; } = null!;

    public string? Error { get; private set; }

    public bool CanWrite => platform.Has(ProductionModule.Permissions.Write);

    public DateOnly Today => production.Today;

    public string? ProductHref(long id) => links.Href("products.product", id);

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    public Task<IActionResult> OnPostStartAsync() => ChangeAsync(() => production.StartAsync(Id, HttpContext.RequestAborted), "Der Auftrag ist gestartet.");

    public Task<IActionResult> OnPostCompleteAsync()
        => ChangeAsync(() => production.CompleteAsync(Id, HttpContext.RequestAborted), "Der Auftrag ist abgeschlossen; das Lager bucht Komponenten und Fertigprodukt.");

    public Task<IActionResult> OnPostCancelAsync() => ChangeAsync(() => production.CancelAsync(Id, Reason, HttpContext.RequestAborted), "Der Auftrag ist storniert.");

    private async Task<IActionResult> ChangeAsync(Func<Task<string?>> change, string success)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        if (await change() is { } error)
        {
            Error = error;
            return await LoadAsync() ? Page() : NotFound();
        }

        Flash(success);
        return Redirect($"/production/Details?id={Id}");
    }

    private async Task<bool> LoadAsync()
    {
        if (await production.FindAsync(Id, HttpContext.RequestAborted) is not { } order)
        {
            return false;
        }

        Order = order;
        ViewData["OwnHead"] = true;
        ViewData["ActiveHref"] = "/production";
        Head(order.Number, order.ProductName, ("Fertigungsaufträge", "/production"), (order.Number, null));
        return true;
    }
}
