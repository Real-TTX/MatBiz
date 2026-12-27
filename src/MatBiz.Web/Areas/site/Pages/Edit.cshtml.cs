using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Web.Fields;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Site.Pages;

/// <summary>Makes or changes a construction site (<c>/site/Edit</c>, <c>?id=</c> for one that exists, <c>?orderId=</c> for a new one of a confirmed order); deletes one with nothing on it.</summary>
[RequireRight(SiteModule.Write)]
public sealed class EditModel(SiteService sites, ICustomFields fields, IContactReader contacts, IDocuments documents, IBizHost host) : SitePageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The order a new site is made for.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? OrderId { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public Guid? ContactId { get; set; }

    [BindProperty]
    public string? Street { get; set; }

    [BindProperty]
    public string? PostalCode { get; set; }

    [BindProperty]
    public string? City { get; set; }

    [BindProperty]
    public long? ManagerId { get; set; }

    [BindProperty]
    public DateOnly? StartDate { get; set; }

    [BindProperty]
    public DateOnly? WarrantyUntil { get; set; }

    [BindProperty]
    public string? RetentionPercent { get; set; }

    [BindProperty]
    public DateOnly? RetentionDueDate { get; set; }

    [BindProperty]
    public bool ReverseCharge { get; set; }

    [BindProperty]
    public bool PrivateCustomer { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The site as it is stored; null for a new one.</summary>
    public SiteDto? Stored { get; private set; }

    /// <summary>The number of the order a new site is made for.</summary>
    public string? OrderNumber { get; private set; }

    /// <summary>Whether an order says who the customer is.</summary>
    public bool HasOrders => OrderId is not null || Stored is { OrderCount: > 0 };

    /// <summary>The customer that is chosen.</summary>
    public IReadOnlyList<Choice> Contacts { get; private set; } = [];

    /// <summary>The members of the company.</summary>
    public IReadOnlyList<Choice> Persons { get; private set; } = [];

    /// <summary>The custom fields.</summary>
    public CustomFieldFormDto Custom { get; private set; } = new(SiteNames.SiteRecord, []);

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (Id is { } id)
            {
                if (await sites.FindAsync(id, ct) is not { } s)
                {
                    return NotFound();
                }

                if (s.Status == SiteStatus.Closed)
                {
                    return Redirect(SiteView.Details(id));
                }

                OrderId = null;
                (Name, ContactId, Street, PostalCode, City, ManagerId) = (s.Name, s.ContactId, s.Street, s.PostalCode, s.City, s.ManagerId);
                (StartDate, WarrantyUntil, RetentionPercent, RetentionDueDate) = (s.StartDate, s.WarrantyUntil, SiteView.NumberField(s.RetentionPercent), s.RetentionDueDate);
                (ReverseCharge, PrivateCustomer, Notes, Revision) = (s.ReverseCharge, s.PrivateCustomer, s.Notes, s.Revision);
            }
            else if (OrderId is { } order)
            {
                if (await sites.OfOrderAsync(order, ct) is { } known)
                {
                    return Redirect(SiteView.Details(known));
                }

                var start = await sites.FromOrderAsync(order, ct);
                (Name, ContactId, Street, PostalCode, City) = (start.Name, start.ContactId, start.Street, start.PostalCode, start.City);
                (RetentionPercent, PrivateCustomer) = (SiteView.NumberField(start.RetentionPercent), start.PrivateCustomer);
            }
            else
            {
                RetentionPercent = SiteView.NumberField(sites.RetentionPercent);
            }

            return await ShowAsync(null, null, ct);
        },
        BackTo(SiteModule.SitePages));

    public Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var custom = CustomFieldForm.Read(Request.Form);
        return TryAsync(
            async () =>
            {
                var retention = Number(RetentionPercent, nameof(RetentionPercent));
                if (!ModelState.IsValid)
                {
                    return await ShowAsync(custom, null, ct);
                }

                var input = new SiteInput
                {
                    Id = ChosenId,
                    Revision = Revision,
                    OrderId = Id is null ? OrderId : null,
                    Name = Name,
                    ContactId = ContactId,
                    Street = Street,
                    PostalCode = PostalCode,
                    City = City,
                    ManagerId = ManagerId,
                    StartDate = StartDate,
                    WarrantyUntil = WarrantyUntil,
                    RetentionPercent = retention ?? 0m,
                    RetentionDueDate = RetentionDueDate,
                    ReverseCharge = ReverseCharge,
                    PrivateCustomer = PrivateCustomer,
                    Notes = Notes,
                };
                return Id is { } id
                    ? Done(await sites.SaveAsync(input, id, custom, ct), "site.Flash.Saved")
                    : await MakeAsync(
                        async () => Done(await sites.SaveAsync(input, null, custom, ct), "site.Flash.Saved"),
                        async known => await sites.FindAsync(known, ct) is { } made ? Done(made, "site.Flash.SavedBefore") : null);
            },
            async ex =>
            {
                if (ex is SiteFieldsException no)
                {
                    CustomFieldForm.AddErrors(ModelState, no.Errors, (key, args) => Text.T(key, args));
                    return await ShowAsync(custom, no.Errors, ct);
                }

                AddError(ex is BizConflictException || ex.Field == nameof(SiteInput.OrderId) ? null : ex.Field, Said(ex));
                return await ShowAsync(custom, null, ct);
            });
    }

    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => Id is not { } id
        ? Task.FromResult<IActionResult>(NotFound())
        : DoAsync(() => sites.DeleteAsync(id, Revision, ct), Text.T("site.Flash.Deleted"), SiteModule.SitePages, SiteView.Edit(id));

    private RedirectResult Done(SiteDto saved, string flash)
    {
        Flash(Text.T(flash, saved.Number));
        return Redirect(SiteView.Details(saved.Id));
    }

    private async Task<IActionResult> ShowAsync(IReadOnlyDictionary<string, string[]>? posted, IReadOnlyDictionary<string, CustomFieldError>? errors, CancellationToken ct)
    {
        Stored = Id is { } id ? await sites.FindAsync(id, ct) : null;
        if (Id is not null && Stored is null)
        {
            return NotFound();
        }

        var order = Id is null && OrderId is { } wanted && Has(SiteModule.ReadOrders) ? await documents.GetAsync(wanted, ct) : null;
        OrderNumber = order?.Number;
        if (ContactId is { } contact)
        {
            var name = (Has("contacts.read") ? (await contacts.FindAsync(contact, ct))?.Name : null) ?? (Stored?.ContactId == contact ? Stored.ContactName : null)
                ?? (order?.ContactId == contact ? order.Contact?.Name : null);
            Contacts = [new Choice(contact.ToString("D"), name ?? Text.T("doc.List.UnknownContact"))];
        }
        else if ((order?.Contact?.Name ?? Stored?.ContactName) is { } typed)
        {
            // a customer somebody typed into the order has no contact
            Contacts = [new Choice(string.Empty, typed)];
        }

        Persons = Choices(await sites.PeopleAsync(ct), ManagerId, Stored?.ManagerId == ManagerId ? Stored?.ManagerName : null);
        NewKey();
        Custom = await fields.FormAsync(SiteNames.SiteRecord, Stored?.CustomFields?.GetRawText(), posted, errors, ct);
        return Page();
    }

    /// <summary>The members of the company, and <paramref name="chosen"/> also when that is no member any more: a form keeps who it was until somebody else is chosen.</summary>
    internal static IReadOnlyList<Choice> Choices(IReadOnlyList<Contracts.People.PersonRefDto> people, long? chosen, string? name)
    {
        var members = people.Select(m => new Choice(m.PersonId.ToString(CultureInfo.InvariantCulture), m.Name)).ToList();
        if (chosen?.ToString(CultureInfo.InvariantCulture) is { } id && members.All(m => m.Value != id))
        {
            members.Add(new Choice(id, name ?? Text.T("site.Person.Former")));
        }

        return [new Choice(string.Empty, Text.T("site.Person.None")), .. members];
    }
}
