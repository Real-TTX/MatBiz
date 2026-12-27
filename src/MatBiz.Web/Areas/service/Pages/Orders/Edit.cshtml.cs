using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Service;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Service;
using MatBiz.Service.Business;
using MatBiz.Web.Fields;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Service.Pages.Orders;

/// <summary>Makes or changes a service order (<c>/service/Orders/Edit</c>, <c>?id=</c> for one that exists, <c>?contact=</c> or <c>?asset=</c> for a new one); deletes one with nothing on it.</summary>
[RequireRight(ServiceModule.Write)]
public sealed class EditModel(ServiceOrderService orders, AssetService assets, ICustomFields fields, IContactReader contacts, IBizHost host) : ServicePageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public string? Title { get; set; }

    [BindProperty]
    public ServiceOrderKind Kind { get; set; }

    [BindProperty]
    public ServicePriority Priority { get; set; } = ServicePriority.Normal;

    /// <summary>The customer: a contact.</summary>
    [BindProperty]
    public Guid? ContactId { get; set; }

    [BindProperty]
    public Guid? AssetId { get; set; }

    [BindProperty]
    public long? TechnicianId { get; set; }

    [BindProperty]
    public DateOnly? ScheduledDate { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public string? Resolution { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The order as it is stored; null for a new one.</summary>
    public ServiceOrderDto? Stored { get; private set; }

    /// <summary>The customer that is chosen.</summary>
    public IReadOnlyList<Choice> Contacts { get; private set; } = [];

    /// <summary>The installation that is chosen.</summary>
    public IReadOnlyList<Choice> Assets { get; private set; } = [];

    /// <summary>The members of the company.</summary>
    public IReadOnlyList<Choice> Persons { get; private set; } = [];

    public IReadOnlyList<Choice> Kinds { get; } = [.. Enum.GetValues<ServiceOrderKind>().Select(k => new Choice(k.ToString(), ServiceView.Kind(k)))];

    public IReadOnlyList<Choice> Priorities { get; } = [.. Enum.GetValues<ServicePriority>().Select(p => new Choice(p.ToString(), ServiceView.Priority(p).Label))];

    /// <summary>The custom fields.</summary>
    public CustomFieldFormDto Custom { get; private set; } = new(ServiceNames.OrderRecord, []);

    public Task<IActionResult> OnGetAsync(Guid? contact, Guid? asset, CancellationToken ct) => TryAsync(
        async () =>
        {
            if (Id is { } id)
            {
                if (await orders.FindAsync(id, ct) is not { } o)
                {
                    return NotFound();
                }

                if (o.Status is ServiceOrderStatus.Billed or ServiceOrderStatus.Cancelled)
                {
                    return Redirect(ServiceView.Order(id));
                }

                (Title, Kind, Priority, ContactId, AssetId, TechnicianId) = (o.Title, o.Kind, o.Priority, o.ContactId, o.AssetId, o.TechnicianId);
                (ScheduledDate, Description, Resolution, Revision) = (o.ScheduledDate, o.Description, o.Resolution, o.Revision);
            }
            else
            {
                (ContactId, AssetId) = (contact, asset);
            }

            return await ShowAsync(null, null, ct);
        },
        BackTo(ServiceModule.OrderPages));

    public Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var custom = CustomFieldForm.Read(Request.Form);
        return TryAsync(
            async () =>
            {
                if (!ModelState.IsValid)
                {
                    return await ShowAsync(custom, null, ct);
                }

                var input = new ServiceOrderInput
                {
                    Id = ChosenId,
                    Revision = Revision,
                    Title = Title,
                    Kind = Kind,
                    Priority = Priority,
                    ContactId = ContactId,
                    AssetId = AssetId,
                    TechnicianId = TechnicianId,
                    ScheduledDate = ScheduledDate,
                    Description = Description,
                    Resolution = Resolution,
                };
                return Id is { } id
                    ? Done(await orders.SaveAsync(input, id, custom, ct), "service.Flash.OrderSaved")
                    : await MakeAsync(
                        async () => Done(await orders.SaveAsync(input, null, custom, ct), "service.Flash.OrderSaved"),
                        async known => await orders.FindAsync(known, ct) is { } made ? Done(made, "service.Flash.OrderSavedBefore") : null);
            },
            async ex =>
            {
                if (ex is ServiceFieldsException no)
                {
                    CustomFieldForm.AddErrors(ModelState, no.Errors, (key, args) => Text.T(key, args));
                    return await ShowAsync(custom, no.Errors, ct);
                }

                AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
                return await ShowAsync(custom, null, ct);
            });
    }

    private RedirectResult Done(ServiceOrderDto saved, string flash)
    {
        // the installation brought its customer with it: said, never silent
        Flash(ContactId is not null && saved.ContactId != ContactId && saved.ContactName is { } customer
            ? Text.T("service.Flash.OrderSavedContact", saved.Number, customer)
            : Text.T(flash, saved.Number));
        return Redirect(ServiceView.Order(saved.Id));
    }

    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => Id is not { } id
        ? Task.FromResult<IActionResult>(NotFound())
        : DoAsync(() => orders.DeleteAsync(id, Revision, ct), Text.T("service.Flash.OrderDeleted"), ServiceModule.OrderPages, ServiceView.EditOrder(id));

    private async Task<IActionResult> ShowAsync(IReadOnlyDictionary<string, string[]>? posted, IReadOnlyDictionary<string, CustomFieldError>? errors, CancellationToken ct)
    {
        Stored = Id is { } id ? await orders.FindAsync(id, ct) : null;
        if (Id is not null && Stored is null)
        {
            return NotFound();
        }

        if (AssetId is { } asset)
        {
            Assets = [new Choice(asset.ToString("D"), await assets.FindAsync(asset, ct) is { } found ? found.Number + " \u00b7 " + found.Name : Text.T("service.Filter.Unknown"))];
        }

        if (ContactId is { } contact)
        {
            var name = (Has("contacts.read") ? (await contacts.FindAsync(contact, ct))?.Name : null) ?? (Stored?.ContactId == contact ? Stored.ContactName : null);
            Contacts = [new Choice(contact.ToString("D"), name ?? Text.T("doc.List.UnknownContact"))];
        }

        Persons = await PersonsAsync(orders, TechnicianId, null, ct);
        NewKey();
        Custom = await fields.FormAsync(ServiceNames.OrderRecord, Stored?.CustomFields?.GetRawText(), posted, errors, ct);
        return Page();
    }

    /// <summary>The members of the company, and <paramref name="chosen"/> also when that is no member any more: a form keeps who it was until somebody else is chosen.</summary>
    internal static async Task<IReadOnlyList<Choice>> PersonsAsync(ServiceOrderService orders, long? chosen, string? name, CancellationToken ct)
    {
        var members = (await orders.TechniciansAsync(ct)).Select(m => new Choice(m.PersonId.ToString(CultureInfo.InvariantCulture), m.Name)).ToList();
        if (chosen?.ToString(CultureInfo.InvariantCulture) is { } id && members.All(m => m.Value != id))
        {
            members.Add(new Choice(id, name ?? Text.T("service.Person.Former")));
        }

        return [new Choice(string.Empty, Text.T("service.Person.None")), .. members];
    }
}
