using MatBiz.Contacts;
using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Contacts.Pages;

/// <summary>
/// A contact person of a company (<c>/contacts/Link?company=&amp;person=</c>): link a person that exists or a new one (first and last name) to a
/// company, change the link (function, department, e-mail, phone, main contact) or end it. Ending a link keeps the person.
/// </summary>
[RequireRight(ContactsModule.Write)]
public sealed class LinkModel(ContactService contacts, ContactLinkService links, IContactReader reader) : UiPageModel
{
    /// <summary>The company.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Company { get; set; }

    /// <summary>The person.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Person { get; set; }

    /// <summary>The first name of a new person (when no person is chosen).</summary>
    [BindProperty]
    public string? FirstName { get; set; }

    /// <summary>The last name of a new person.</summary>
    [BindProperty]
    public string? LastName { get; set; }

    [BindProperty]
    public string? Position { get; set; }

    [BindProperty]
    public string? Department { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public string? Phone { get; set; }

    [BindProperty]
    public bool IsPrimary { get; set; }

    /// <summary>Whether the link exists (change and end it) or is made.</summary>
    public bool Exists { get; private set; }

    /// <summary>Whether the page came from the company (else from the person).</summary>
    [BindProperty(SupportsGet = true)]
    public bool FromPerson { get; set; }

    public string? CompanyName { get; private set; }

    public string? PersonName { get; private set; }

    /// <summary>The list the contact the page came from stands in (the first crumb).</summary>
    public (string Title, string Href) List { get; private set; } = ContactView.List(false, false);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Company is null && Person is null)
        {
            return NotFound();
        }

        FromPerson = Company is null;
        await NamesAsync(ct);
        if (Company is { } company && Person is { } person)
        {
            if ((await links.PersonsOfAsync(company, ct)).FirstOrDefault(l => l.PersonId == person) is not { } link)
            {
                return NotFound();
            }

            Exists = true;
            (Position, Department, Email, Phone, IsPrimary) = (link.Position, link.Department, link.Email, link.Phone, link.IsPrimary);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try
        {
            if (Person is null && Company is not null && (!string.IsNullOrWhiteSpace(LastName) || !string.IsNullOrWhiteSpace(FirstName)))
            {
                // a new person, made from the names, then linked
                Person = (await contacts.CreateAsync(new ContactInput { Kind = ContactKind.Person, FirstName = FirstName, LastName = LastName, Email = Email, Phone = Phone }, ct)).Id;
            }

            if (Person is not { } person)
            {
                throw new BizException("not_person", "contacts.Error.ChoosePerson") { Field = nameof(Person) };
            }

            if (Company is not { } company)
            {
                throw new BizException("not_company", "contacts.Error.NotCompany") { Field = nameof(Company) };
            }

            await links.LinkAsync(new LinkInput { PersonId = person, CompanyId = company, Position = Position, Department = Department, Email = Email, Phone = Phone, IsPrimary = IsPrimary }, ct);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            await NamesAsync(ct);
            return Page();
        }

        Flash(Text.T("contacts.Link.Saved"));
        return Redirect(Back());
    }

    public async Task<IActionResult> OnPostUnlinkAsync(CancellationToken ct)
    {
        if (Company is not { } company || Person is not { } person)
        {
            return NotFound();
        }

        try
        {
            await links.UnlinkAsync(person, company, ct);
        }
        catch (BizException ex)
        {
            AddError(null, Text.T(ex.TextKey, [.. ex.Args]));
            Exists = true;
            await NamesAsync(ct);
            return Page();
        }

        Flash(Text.T("contacts.Link.Ended"));
        return Redirect(Back());
    }

    /// <summary>The page the form goes back to: the tab of the company (or of the person it came from).</summary>
    public string Back() => FromPerson && Person is { } person
        ? $"/contacts/Details?id={person}&tab=persons"
        : Company is { } company ? $"/contacts/Details?id={company}&tab=persons" : "/contacts";

    private async Task NamesAsync(CancellationToken ct)
    {
        var company = Company is { } companyId ? await reader.FindAsync(companyId, ct) : null;
        var person = Person is { } personId ? await reader.FindAsync(personId, ct) : null;
        (CompanyName, PersonName) = (company?.Name, person?.Name);
        var from = FromPerson ? person : company;
        List = ContactView.List(from is { IsCustomer: true }, from is { IsSupplier: true });
    }
}
