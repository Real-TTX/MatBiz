using MatBiz.Modules.Crm.Data;
using MatBiz.Modules.Crm.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Crm.Pages.Customers;

/// <summary>One customer: overview, contact persons and history in tabs; editing, sharing and new entries from here.</summary>
[RequirePermission(CrmModule.Permissions.Read)]
public sealed class DetailsModel(CustomerService customers, PersonService persons, IPlatformContext platform, IUserDirectory users, TimeProvider clock,
    ICustomFields customFields, ILookups lookups, IRecordLinks links, CrmDbContext db, IModuleStatus modules) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    [BindProperty]
    public NoteKind NoteKind { get; set; } = NoteKind.Note;

    [BindProperty]
    public string? NoteText { get; set; }

    public Customer Customer { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplay> CustomValues { get; private set; } = [];

    public List<CustomerNote> Notes { get; private set; } = [];

    public IReadOnlyDictionary<long, string> Names { get; private set; } = new Dictionary<long, string>();

    public List<Customer> Children { get; private set; } = [];

    /// <summary>A new task about this customer (when the module of tasks is on).</summary>
    public string? NewTaskUrl => modules.IsEnabled("tasks")
        ? $"/tasks/Edit?referenceType={CrmModule.Records.Customer}&referenceId={Id}&referenceLabel={Uri.EscapeDataString(Customer.Name)}" : null;

    /// <summary>The suppliers that are this company (from the events of the supplier module).</summary>
    public List<SupplierRole> SupplierRoles { get; private set; } = [];

    public string? SupplierHref(long id) => links.Href("suppliers.supplier", id);

    public string? IndustryLabel { get; private set; }

    public string? GroupLabel { get; private set; }

    public string? Error { get; private set; }

    public List<SelectListItem> AddressKinds { get; } = Options.Of<AddressKind>(Labels.Of);

    public bool CanWrite => platform.Has(CrmModule.Permissions.Write);

    public bool CanShare => platform.Has(PlatformPermissions.Share);

    public bool UsesCreditLimit => customers.UsesCreditLimit;

    public List<SelectListItem> NoteKinds { get; } = Options.Of<NoteKind>(Labels.Of);

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    // The right of the page is "read"; a handler that writes checks "write" itself (handlers share the endpoint of the page).
    public async Task<IActionResult> OnPostNoteAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var result = await customers.AddNoteAsync(Id, new NoteInput(NoteKind, NoteText ?? string.Empty), clock, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            foreach (var (_, message) in result.Errors)
            {
                ModelState.AddModelError(nameof(NoteText), message);
            }

            Tab = "history";
            return await LoadAsync() ? Page() : NotFound();
        }

        Flash("Der Eintrag ist gespeichert.");
        return Redirect($"/crm/Customers/Details?id={Id}&tab=history");
    }

    public async Task<IActionResult> OnPostDeleteContactAsync(long contactId)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        if (await customers.FindContactAsync(contactId) is { } contact && contact.CustomerId == Id)
        {
            await customers.DeleteContactAsync(contactId);
            Flash(contact.PersonId is null ? $"{contact.FullName} ist gelöscht." : $"Die Zuordnung von {contact.FullName} ist gelöst; die Person bleibt.");
        }

        return Redirect($"/crm/Customers/Details?id={Id}&tab=contacts");
    }

    /// <summary>Links a person that exists (found with the search field) to this customer.</summary>
    public async Task<IActionResult> OnPostLinkPersonAsync(long? personId, string? position, bool isPrimary)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var result = personId is { } id
            ? await persons.LinkAsync(id, new LinkInput(Id, position, null, null, null, isPrimary), HttpContext.RequestAborted)
            : ChangeResult<Contact>.Fail("PersonId", "Bitte wähle eine Person aus der Liste.");
        if (!result.Succeeded)
        {
            Error = result.Errors.Values.First();
            Tab = "contacts";
            return await LoadAsync() ? Page() : NotFound();
        }

        Flash("Die Person ist zugeordnet.");
        return Redirect($"/crm/Customers/Details?id={Id}&tab=contacts");
    }

    public async Task<IActionResult> OnPostAddressAsync(AddressKind addressKind, string? addressName, string? street, string? postalCode, string? city, string? country, bool isDefault)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var result = await customers.SaveAddressAsync(Id, null, new AddressInput(addressKind, addressName, street, postalCode, city, country, isDefault), HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            Error = result.Errors.Values.First();
            Tab = "addresses";
            return await LoadAsync() ? Page() : NotFound();
        }

        Flash("Die Adresse ist gespeichert.");
        return Redirect($"/crm/Customers/Details?id={Id}&tab=addresses");
    }

    public async Task<IActionResult> OnPostRemoveAddressAsync(long addressId)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        await customers.RemoveAddressAsync(Id, addressId, HttpContext.RequestAborted);
        Flash("Die Adresse ist entfernt.");
        return Redirect($"/crm/Customers/Details?id={Id}&tab=addresses");
    }

    public string ShareUrl => $"/Shares/Create?type={CustomerShare.Type}&id={Id}&returnUrl={Uri.EscapeDataString($"/crm/Customers/Details?id={Id}")}";

    private async Task<bool> LoadAsync()
    {
        if (await customers.FindAsync(Id, HttpContext.RequestAborted) is not { } customer)
        {
            return false;
        }

        Customer = customer;
        CustomValues = await customFields.DisplayAsync(CrmModule.Records.Customer, customer.CustomValues, HttpContext.RequestAborted);
        Notes = await customers.NotesAsync(Id, HttpContext.RequestAborted);
        Children = await customers.ChildrenAsync(Id, HttpContext.RequestAborted);
        SupplierRoles = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(db.SupplierRole.Where(r => r.CustomerId == Id), HttpContext.RequestAborted);
        IndustryLabel = await lookups.LabelAsync(CrmModule.Lists.Industry, customer.Industry, HttpContext.RequestAborted);
        GroupLabel = await lookups.LabelAsync(CrmModule.Lists.Group, customer.Group, HttpContext.RequestAborted);
        var ids = Notes.Where(n => n.CreateUserId is not null).Select(n => n.CreateUserId!.Value).ToList();
        if (customer.OwnerUserId is { } owner)
        {
            ids.Add(owner);
        }

        Names = await users.NamesAsync(ids, HttpContext.RequestAborted);
        ViewData["OwnHead"] = true;
        Head(customer.Name, customer.Number, ("Vertrieb & Kunden", null), ("Kunden", "/crm/Customers"), (customer.Name, null));
        ViewData["ActiveHref"] = "/crm/Customers";
        return true;
    }
}
