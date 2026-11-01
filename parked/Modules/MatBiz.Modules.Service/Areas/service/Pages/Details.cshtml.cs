using MatBiz.Modules.Service.Data;
using MatBiz.Modules.Service.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Service.Pages;

/// <summary>A ticket: what and for whom, moving it on (with what was done), hours and material.</summary>
[RequirePermission(ServiceModule.Permissions.Read)]
public sealed class DetailsModel(ServiceService service, IPlatformContext platform, IUserDirectory users, IRecordLinks links, ICustomFields customFields) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty]
    public string? Resolution { get; set; }

    [BindProperty]
    public ItemKind ItemKind { get; set; }

    [BindProperty]
    public string? ItemText { get; set; }

    [BindProperty]
    public decimal? Quantity { get; set; }

    [BindProperty]
    public decimal? UnitPrice { get; set; }

    [BindProperty]
    public DateOnly? WorkDate { get; set; }

    public Ticket Ticket { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplay> CustomValues { get; private set; } = [];

    public IReadOnlyDictionary<long, string> Names { get; private set; } = new Dictionary<long, string>();

    public string? Error { get; private set; }

    public bool CanWrite => platform.Has(ServiceModule.Permissions.Write);

    public bool IsOpen => ServiceService.IsOpen(Ticket);

    public string? CustomerHref => links.Href("crm.customer", Ticket.CustomerId);

    public List<SelectListItem> ItemKinds { get; } = Options.Of<ItemKind>(Labels.Of);

    public DateOnly Today => service.Today;

    public string Currency => service.Currency;

    public decimal HourlyRate => service.HourlyRate;

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    public async Task<IActionResult> OnPostStatusAsync(TicketStatus status)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        return await DoneAsync(await service.SetStatusAsync(Id, status, Resolution, HttpContext.RequestAborted), $"Der Auftrag ist jetzt „{Labels.Of(status)}“.");
    }

    public async Task<IActionResult> OnPostItemAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var error = await service.AddItemAsync(Id, new ItemInput(ItemKind, ItemText, Quantity ?? 0, UnitPrice, WorkDate), HttpContext.RequestAborted);
        return await DoneAsync(error, ItemKind == ItemKind.Labor ? "Die Zeit ist gebucht." : "Das Material ist gebucht.");
    }

    public async Task<IActionResult> OnPostRemoveItemAsync(long itemId)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        return await DoneAsync(await service.RemoveItemAsync(Id, itemId, HttpContext.RequestAborted), "Die Position ist entfernt.");
    }

    private async Task<IActionResult> DoneAsync(string? error, string success)
    {
        if (error is null)
        {
            Flash(success);
            return Redirect($"/service/Details?id={Id}");
        }

        Error = error;
        return await LoadAsync() ? Page() : NotFound();
    }

    private async Task<bool> LoadAsync()
    {
        if (await service.FindAsync(Id, HttpContext.RequestAborted) is not { } ticket)
        {
            return false;
        }

        Ticket = ticket;
        CustomValues = await customFields.DisplayAsync(ServiceModule.Records.Ticket, ticket.CustomValues, HttpContext.RequestAborted);
        Resolution ??= ticket.Resolution;
        Names = await users.NamesAsync(ticket.Items.Where(i => i.UserId is not null).Select(i => i.UserId!.Value).Append(ticket.TechnicianUserId ?? 0), HttpContext.RequestAborted);
        ViewData["OwnHead"] = true;
        ViewData["ActiveHref"] = "/service";
        Head(ticket.Title, ticket.Number, ("Service", "/service"), (ticket.Title, null));
        return true;
    }
}
