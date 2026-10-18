using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MatBiz.Modules.Service.Data;
using MatBiz.Modules.Service.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Service.Pages;

/// <summary>A new or open ticket: what, for whom, which equipment, who and when.</summary>
[RequirePermission(ServiceModule.Permissions.Write)]
public sealed class EditModel(ServiceService service, IUserDirectory users, ICustomFields customFields) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Betreff")] public string Title { get; set; } = "";
        [Display(Name = "Art")] public TicketKind Kind { get; set; } = TicketKind.Repair;
        [Display(Name = "Priorität")] public TicketPriority Priority { get; set; } = TicketPriority.Normal;
        [Display(Name = "Kunde")] public string? CustomerName { get; set; }
        public long? CustomerId { get; set; }
        [Display(Name = "Anlage")] public long? EquipmentId { get; set; }
        [Display(Name = "Techniker")] public long? TechnicianUserId { get; set; }
        [Display(Name = "Termin")] public DateOnly? ScheduledDate { get; set; }
        [Display(Name = "Beschreibung")] public string? Description { get; set; }

        public TicketInput ToInput() => new()
        {
            Title = Title, Kind = Kind, Priority = Priority, CustomerName = CustomerName, CustomerId = CustomerId, EquipmentId = EquipmentId,
            TechnicianUserId = TechnicianUserId, ScheduledDate = ScheduledDate, Description = Description,
        };
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public List<SelectListItem> Kinds { get; } = Options.Of<TicketKind>(Labels.Of);

    public List<SelectListItem> Priorities { get; } = Options.Of<TicketPriority>(Labels.Of);

    public List<SelectListItem> People { get; private set; } = [];

    public List<SelectListItem> EquipmentItems { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(long? equipment)
    {
        if (Id is { } id)
        {
            if (await service.FindAsync(id) is not { } t)
            {
                return NotFound();
            }

            if (!ServiceService.IsOpen(t))
            {
                return Redirect($"/service/Details?id={id}");
            }

            Input = new InputModel
            {
                Title = t.Title, Kind = t.Kind, Priority = t.Priority, CustomerName = t.CustomerName, CustomerId = t.CustomerId, EquipmentId = t.EquipmentId,
                TechnicianUserId = t.TechnicianUserId, ScheduledDate = t.ScheduledDate, Description = t.Description,
            };
        }
        else
        {
            Input.EquipmentId = equipment;
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var posted = CustomFieldPost.Read(Request.Form);
        var result = await service.SaveAsync(Id, Input.ToInput() with { CustomPost = posted }, HttpContext.RequestAborted);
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

            await PrepareAsync(posted, result.Errors.Where(e => e.Key.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal))
                .ToDictionary(e => e.Key[CustomFieldPost.Prefix.Length..], e => e.Value));
            return Page();
        }

        Flash(Id is null ? $"Auftrag {result.Value!.Number} ist angelegt." : "Gespeichert.");
        return Redirect($"/service/Details?id={result.Value!.Id}");
    }

    public CustomFieldForm CustomForm { get; private set; } = new(ServiceModule.Records.Ticket, []);

    private async Task PrepareAsync(IReadOnlyDictionary<string, string[]>? posted = null, IReadOnlyDictionary<string, string>? customErrors = null)
    {
        var stored = Id is { } id ? (await service.FindAsync(id, HttpContext.RequestAborted))?.CustomValues : null;
        CustomForm = await customFields.FormAsync(ServiceModule.Records.Ticket, stored, posted, customErrors, HttpContext.RequestAborted);
        var title = Id is null ? "Neuer Serviceauftrag" : Input.Title;
        ViewData["ActiveHref"] = "/service";
        Head(title, null, ("Service", "/service"), (title, null));
        People = [.. (await users.MembersAsync(HttpContext.RequestAborted)).Select(u => new SelectListItem(u.Name, u.Id.ToString(CultureInfo.InvariantCulture)))];
        var equipment = await service.EquipmentQuery().Where(e => e.Active || e.Id == Input.EquipmentId).OrderBy(e => e.Name).ToListAsync(HttpContext.RequestAborted);
        EquipmentItems = [.. equipment.Select(e => new SelectListItem($"{e.Name} ({e.Number}{(e.CustomerName is null ? "" : ", " + e.CustomerName)})", e.Id.ToString(CultureInfo.InvariantCulture)))];
    }
}
