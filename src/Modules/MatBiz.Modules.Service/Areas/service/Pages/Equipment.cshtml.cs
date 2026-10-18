using System.ComponentModel.DataAnnotations;
using MatBiz.Modules.Service.Data;
using MatBiz.Modules.Service.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Service.Pages;

/// <summary>The maintenances due (open a maintenance ticket with one click), all equipment, and the form to add or change one.</summary>
[RequirePermission(ServiceModule.Permissions.Read)]
public sealed class EquipmentModel(ServiceService service, IPlatformContext platform, ICustomFields customFields) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Bezeichnung")] public string Name { get; set; } = "";
        [Display(Name = "Seriennummer")] public string? SerialNumber { get; set; }
        [Display(Name = "Kunde")] public string? CustomerName { get; set; }
        public long? CustomerId { get; set; }
        [Display(Name = "Standort")] public string? Location { get; set; }
        [Display(Name = "In Betrieb seit")] public DateOnly? InstalledOn { get; set; }
        [Display(Name = "Wartungsintervall (Monate)")] public int? IntervalMonths { get; set; }
        [Display(Name = "Nächste Wartung")] public DateOnly? NextMaintenance { get; set; }
        [Display(Name = "Aktiv")] public bool Active { get; set; } = true;
        [Display(Name = "Notizen")] public string? Notes { get; set; }

        public EquipmentInput ToInput() => new()
        {
            Name = Name, SerialNumber = SerialNumber, CustomerName = CustomerName, CustomerId = CustomerId, Location = Location, InstalledOn = InstalledOn,
            IntervalMonths = IntervalMonths, NextMaintenance = NextMaintenance, Active = Active, Notes = Notes,
        };
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public List<Equipment> Due { get; private set; } = [];

    public List<Equipment> All { get; private set; } = [];

    /// <summary>The equipment that already has an open maintenance ticket, with its number.</summary>
    public Dictionary<long, (long Id, string Number)> OpenMaintenance { get; private set; } = [];

    public string? Error { get; private set; }

    public DateOnly Today => service.Today;

    public bool CanManage => platform.Has(ServiceModule.Permissions.Equipment);

    public bool CanWrite => platform.Has(ServiceModule.Permissions.Write);

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id && CanManage)
        {
            if (await service.FindEquipmentAsync(id) is not { } e)
            {
                return NotFound();
            }

            Input = new InputModel
            {
                Name = e.Name, SerialNumber = e.SerialNumber, CustomerName = e.CustomerName, CustomerId = e.CustomerId, Location = e.Location, InstalledOn = e.InstalledOn,
                IntervalMonths = e.IntervalMonths, NextMaintenance = e.NextMaintenance, Active = e.Active, Notes = e.Notes,
            };
        }

        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!CanManage)
        {
            return Forbid();
        }

        var posted = CustomFieldPost.Read(Request.Form);
        var result = await service.SaveEquipmentAsync(Id, Input.ToInput() with { CustomPost = posted }, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            if (result.Errors.ContainsKey(string.Empty))
            {
                return NotFound();
            }

            Error = string.Join(" ", result.Errors.Values);
            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal) ? field : "Input." + field, message);
            }

            await LoadAsync();
            CustomForm = await customFields.FormAsync(ServiceModule.Records.Equipment, Id is { } current ? (await service.FindEquipmentAsync(current))?.CustomValues : null, posted,
                result.Errors.Where(e => e.Key.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal)).ToDictionary(e => e.Key[CustomFieldPost.Prefix.Length..], e => e.Value),
                HttpContext.RequestAborted);
            return Page();
        }

        Flash(Id is null ? $"Anlage {result.Value!.Number} ist angelegt." : "Gespeichert.");
        return Redirect("/service/Equipment");
    }

    public async Task<IActionResult> OnPostPlanAsync(long equipmentId)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var result = await service.PlanMaintenanceAsync(equipmentId, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            Flash(result.Errors.Values.First());
            return Redirect("/service/Equipment");
        }

        Flash($"Wartungsauftrag {result.Value!.Number} ist angelegt.");
        return Redirect($"/service/Details?id={result.Value.Id}");
    }

    public CustomFieldForm CustomForm { get; private set; } = new(ServiceModule.Records.Equipment, []);

    private async Task LoadAsync()
    {
        CustomForm = await customFields.FormAsync(ServiceModule.Records.Equipment, Id is { } editing ? (await service.FindEquipmentAsync(editing))?.CustomValues : null, null, null,
            HttpContext.RequestAborted);
        Head("Anlagen & Wartung", platform.TenantName, ("Service", "/service"), ("Anlagen & Wartung", null));
        var ct = HttpContext.RequestAborted;
        Due = await service.Due().OrderBy(e => e.NextMaintenance).ToListAsync(ct);
        All = await service.EquipmentQuery().OrderByDescending(e => e.Active).ThenBy(e => e.Name).ToListAsync(ct);
        var open = await service.Tickets()
            .Where(t => t.Kind == TicketKind.Maintenance && t.EquipmentId != null && (t.Status == TicketStatus.New || t.Status == TicketStatus.Scheduled || t.Status == TicketStatus.InProgress))
            .Select(t => new { t.Id, t.Number, EquipmentId = t.EquipmentId!.Value }).ToListAsync(ct);
        OpenMaintenance = open.GroupBy(t => t.EquipmentId).ToDictionary(g => g.Key, g => (g.First().Id, g.First().Number));
    }
}
