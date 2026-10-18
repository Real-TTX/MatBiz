using MatBiz.Modules.Crm.Data;
using MatBiz.Modules.Crm.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Crm.Pages.Persons;

/// <summary>A person: contact data, the companies it works for (link to another one, change or end a link), custom fields.</summary>
[RequirePermission(CrmModule.Permissions.Read)]
public sealed class DetailsModel(PersonService persons, IPlatformContext platform, ICustomFields customFields, ILookups lookups, IModuleStatus modules) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty]
    public long? CompanyId { get; set; }

    [BindProperty]
    public string? Position { get; set; }

    [BindProperty]
    public string? Department { get; set; }

    [BindProperty]
    public string? WorkEmail { get; set; }

    [BindProperty]
    public string? WorkPhone { get; set; }

    [BindProperty]
    public bool IsPrimary { get; set; }

    public Person Person { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplay> CustomValues { get; private set; } = [];

    public string? SalutationLabel { get; private set; }

    public string? Error { get; private set; }

    public bool CanWrite => platform.Has(CrmModule.Permissions.Write);

    /// <summary>A new task about this person (when the module of tasks is on).</summary>
    public string? NewTaskUrl => modules.IsEnabled("tasks")
        ? $"/tasks/Edit?referenceType={CrmModule.Records.Person}&referenceId={Id}&referenceLabel={Uri.EscapeDataString(Person.FullName)}" : null;

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    public async Task<IActionResult> OnPostLinkAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var result = await persons.LinkAsync(Id, new LinkInput(CompanyId ?? 0, Position, Department, WorkEmail, WorkPhone, IsPrimary), HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            Error = result.Errors.Values.First();
            return await LoadAsync() ? Page() : NotFound();
        }

        Flash("Die Zuordnung ist gespeichert.");
        return Redirect($"/crm/Persons/Details?id={Id}#links");
    }

    public async Task<IActionResult> OnPostUnlinkAsync(long customerId)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        await persons.UnlinkAsync(Id, customerId, HttpContext.RequestAborted);
        Flash("Die Zuordnung ist gelöst.");
        return Redirect($"/crm/Persons/Details?id={Id}#links");
    }

    private async Task<bool> LoadAsync()
    {
        if (await persons.FindAsync(Id, HttpContext.RequestAborted) is not { } person)
        {
            return false;
        }

        Person = person;
        CustomValues = await customFields.DisplayAsync(CrmModule.Records.Person, person.CustomValues, HttpContext.RequestAborted);
        SalutationLabel = await lookups.LabelAsync(CrmModule.Lists.Salutation, person.Salutation, HttpContext.RequestAborted);
        ViewData["OwnHead"] = true;
        ViewData["ActiveHref"] = "/crm/Persons";
        Head(person.FullName, null, ("Vertrieb & Kunden", null), ("Personen", "/crm/Persons"), (person.FullName, null));
        return true;
    }
}
