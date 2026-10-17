using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MatBiz.Modules.Crm.Data;
using MatBiz.Modules.Crm.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Crm.Pages.Contacts;

/// <summary>Creates and changes a contact person; a new one from the list asks for the customer first (a picker with search).</summary>
[RequirePermission(CrmModule.Permissions.Write)]
public sealed class EditModel(CustomerService customers, CrmDbContext db) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Kunde")]
        public long CustomerId { get; set; }

        [Display(Name = "Vorname")]
        public string FirstName { get; set; } = "";

        [Display(Name = "Nachname")]
        public string LastName { get; set; } = "";

        [Display(Name = "Funktion")]
        public string? Position { get; set; }

        [Display(Name = "E-Mail")]
        public string? Email { get; set; }

        [Display(Name = "Telefon")]
        public string? Phone { get; set; }

        [Display(Name = "Hauptkontakt")]
        public bool IsPrimary { get; set; }
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? CustomerId { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public List<SelectListItem> Customers { get; private set; } = [];

    public string Back => Input.CustomerId > 0 ? $"/crm/Customers/Details?id={Input.CustomerId}&tab=contacts" : "/crm/Contacts";

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            var contact = await customers.FindContactAsync(id);
            if (contact is null)
            {
                return NotFound();
            }

            Input = new InputModel
            {
                CustomerId = contact.CustomerId, FirstName = contact.FirstName, LastName = contact.LastName, Position = contact.Position,
                Email = contact.Email, Phone = contact.Phone, IsPrimary = contact.IsPrimary,
            };
        }
        else
        {
            Input.CustomerId = CustomerId ?? 0;
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (Input.CustomerId <= 0)
        {
            ModelState.AddModelError("Input.CustomerId", "Bitte wähle den Kunden.");
            await PrepareAsync();
            return Page();
        }

        var input = new ContactInput
        {
            FirstName = Input.FirstName, LastName = Input.LastName, Position = Input.Position, Email = Input.Email, Phone = Input.Phone, IsPrimary = Input.IsPrimary,
        };
        var result = await customers.SaveContactAsync(Input.CustomerId, Id, input, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field.Length == 0 ? string.Empty : "Input." + field, message);
            }

            await PrepareAsync();
            return Page();
        }

        Flash($"{result.Value!.FullName} ist gespeichert.");
        return Redirect($"/crm/Customers/Details?id={Input.CustomerId}&tab=contacts");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (Id is { } id && await customers.FindContactAsync(id) is { } contact)
        {
            await customers.DeleteContactAsync(id);
            Flash($"{contact.FullName} ist gelöscht.");
            return Redirect($"/crm/Customers/Details?id={contact.CustomerId}&tab=contacts");
        }

        return Redirect("/crm/Contacts");
    }

    private async Task PrepareAsync()
    {
        var title = Id is null ? "Neuer Ansprechpartner" : $"{Input.FirstName} {Input.LastName}".Trim();
        Head(title, null, ("Vertrieb & Kunden", null), ("Ansprechpartner", "/crm/Contacts"), (title, null));
        ViewData["ActiveHref"] = "/crm/Contacts";
        Customers = await db.Customer.AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new SelectListItem(c.Name + " (" + c.Number + ")", c.Id.ToString(CultureInfo.InvariantCulture), c.Id == Input.CustomerId))
            .ToListAsync();
    }
}
