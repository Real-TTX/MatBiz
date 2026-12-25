using MatBiz.Contacts;
using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Contacts.Pages;

/// <summary>A further address of a contact (<c>/contacts/Address?contact=&amp;id=</c>): new (without id), change, delete.</summary>
[RequireRight(ContactsModule.Write)]
public sealed class AddressModel(ContactService contacts, AddressService addresses) : UiPageModel
{
    /// <summary>The contact.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid Contact { get; set; }

    /// <summary>The address; null for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public AddressKind Kind { get; set; } = AddressKind.Shipping;

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Addition { get; set; }

    [BindProperty]
    public string? Street { get; set; }

    [BindProperty]
    public string? PostalCode { get; set; }

    [BindProperty]
    public string? City { get; set; }

    [BindProperty]
    public string? Country { get; set; }

    [BindProperty]
    public bool IsDefault { get; set; }

    /// <summary>The name of the contact (the heading).</summary>
    public string ContactName { get; private set; } = string.Empty;

    /// <summary>The list the contact stands in (the first crumb).</summary>
    public (string Title, string Href) List { get; private set; } = ContactView.List(false, false);

    public IReadOnlyList<Choice> Kinds { get; } = ContactView.AddressKinds();

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await contacts.GetAsync(Contact, ct) is not { } contact)
        {
            return NotFound();
        }

        Show(contact);
        if (Id is not { } id)
        {
            Country = contact.Country;
            return Page();
        }

        if (await addresses.GetAsync(Contact, id, ct) is not { } a)
        {
            return NotFound();
        }

        (Revision, Kind, Name, Addition, Street, PostalCode, City, Country, IsDefault) = (a.Revision, a.Kind, a.Name, a.Addition, a.Street, a.PostalCode, a.City, a.Country, a.IsDefault);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try
        {
            await addresses.SaveAsync(
                Contact,
                new AddressInput { Id = Id, Kind = Kind, Name = Name, Addition = Addition, Street = Street, PostalCode = PostalCode, City = City, Country = Country, IsDefault = IsDefault },
                Revision,
                ct: ct);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            Show(await contacts.GetAsync(Contact, ct));
            return Page();
        }

        Flash(Text.T("contacts.Address.Saved"));
        return Redirect($"/contacts/Details?id={Contact}&tab=addresses");
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (Id is not { } id || await addresses.GetAsync(Contact, id, ct) is null)
        {
            return NotFound();
        }

        try
        {
            await addresses.DeleteAsync(id, ct);
        }
        catch (BizException ex)
        {
            AddError(null, Text.T(ex.TextKey, [.. ex.Args]));
            Show(await contacts.GetAsync(Contact, ct));
            return Page();
        }

        Flash(Text.T("contacts.Address.Deleted"));
        return Redirect($"/contacts/Details?id={Contact}&tab=addresses");
    }

    private void Show(ContactDto? contact)
    {
        ContactName = contact?.Name ?? string.Empty;
        List = ContactView.List(contact is { IsCustomer: true }, contact is { IsSupplier: true });
    }
}
