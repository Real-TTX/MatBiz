using System.ComponentModel.DataAnnotations;
using MatBiz.Modules.Crm.Data;
using MatBiz.Modules.Crm.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Crm.Pages.Persons;

/// <summary>Creates and changes a person (the names reach every company of the person).</summary>
[RequirePermission(CrmModule.Permissions.Write)]
public sealed class EditModel(PersonService persons, ICustomFields customFields, ILookups lookups, IPlatformContext platform) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Anrede")] public string? Salutation { get; set; }
        [Display(Name = "Titel")] public string? Title { get; set; }
        [Display(Name = "Vorname")] public string? FirstName { get; set; }
        [Display(Name = "Nachname")] public string LastName { get; set; } = "";
        [Display(Name = "E-Mail")] public string? Email { get; set; }
        [Display(Name = "Telefon")] public string? Phone { get; set; }
        [Display(Name = "Mobil")] public string? Mobile { get; set; }
        [Display(Name = "Geburtstag")] public DateOnly? BirthDate { get; set; }
        [Display(Name = "Bemerkungen")] public string? Remarks { get; set; }

        public PersonInput ToInput(IReadOnlyDictionary<string, string[]> custom) => new()
        {
            Salutation = Salutation, Title = Title, FirstName = FirstName ?? "", LastName = LastName, Email = Email, Phone = Phone, Mobile = Mobile, BirthDate = BirthDate,
            Remarks = Remarks, CustomPost = custom,
        };
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    /// <summary>A new person for this company (from the contacts of a customer).</summary>
    [BindProperty(SupportsGet = true)]
    public long? Customer { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public Person? Person { get; private set; }

    public List<SelectListItem> Salutations { get; private set; } = [];

    public CustomFieldForm CustomForm { get; private set; } = new(CrmModule.Records.Person, []);

    public bool CanDelete => platform.Has(CrmModule.Permissions.Delete);

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            if (await persons.FindAsync(id) is not { } p)
            {
                return NotFound();
            }

            Person = p;
            Input = new InputModel
            {
                Salutation = p.Salutation, Title = p.Title, FirstName = p.FirstName, LastName = p.LastName, Email = p.Email, Phone = p.Phone, Mobile = p.Mobile,
                BirthDate = p.BirthDate, Remarks = p.Remarks,
            };
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var posted = CustomFieldPost.Read(Request.Form);
        var result = await persons.SaveAsync(Id, Input.ToInput(posted), HttpContext.RequestAborted);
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

            Person = Id is { } id ? await persons.FindAsync(id) : null;
            await PrepareAsync(posted, result.Errors.Where(e => e.Key.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal))
                .ToDictionary(e => e.Key[CustomFieldPost.Prefix.Length..], e => e.Value));
            return Page();
        }

        var person = result.Value!;
        if (Id is null && Customer is { } customer)
        {
            await persons.LinkAsync(person.Id, new LinkInput(customer, null, null, null, null, false), HttpContext.RequestAborted);
            Flash($"{person.FullName} ist angelegt und dem Kunden zugeordnet.");
            return Redirect($"/crm/Persons/Details?id={person.Id}#links");
        }

        Flash(Id is null ? $"{person.FullName} ist angelegt." : $"{person.FullName} ist gespeichert.");
        return Redirect($"/crm/Persons/Details?id={person.Id}");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (!CanDelete)
        {
            return Forbid();
        }

        if (Id is { } id && await persons.DeleteAsync(id, HttpContext.RequestAborted))
        {
            Flash("Die Person ist gelöscht; die Firmen bleiben.");
        }

        return Redirect("/crm/Persons");
    }

    private async Task PrepareAsync(IReadOnlyDictionary<string, string[]>? posted = null, IReadOnlyDictionary<string, string>? customErrors = null)
    {
        var title = Person?.FullName ?? "Neue Person";
        ViewData["ActiveHref"] = "/crm/Persons";
        Head(title, null, ("Vertrieb & Kunden", null), ("Personen", "/crm/Persons"), (title, null));
        Salutations = [.. (await lookups.ValuesAsync(CrmModule.Lists.Salutation, false, HttpContext.RequestAborted)).Select(v => new SelectListItem(v.Label, v.Key))];
        CustomForm = await customFields.FormAsync(CrmModule.Records.Person, Person?.CustomValues, posted, customErrors, HttpContext.RequestAborted);
    }
}
