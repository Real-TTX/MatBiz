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
public sealed class DetailsModel(CustomerService customers, IPlatformContext platform, IUserDirectory users, TimeProvider clock, ICustomFields customFields) : PageModelBase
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
            Flash($"{contact.FullName} ist gelöscht.");
        }

        return Redirect($"/crm/Customers/Details?id={Id}&tab=contacts");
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
