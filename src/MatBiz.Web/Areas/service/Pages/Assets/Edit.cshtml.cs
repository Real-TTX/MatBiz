using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Service;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Service;
using MatBiz.Service.Business;
using MatBiz.Web.Fields;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Service.Pages.Assets;

/// <summary>Makes or changes an installation (<c>/service/Assets/Edit</c>, <c>?id=</c> for one that exists, <c>?contact=</c> for a new one of a customer); deletes one without orders.</summary>
[RequireRight(ServiceModule.Assets)]
public sealed class EditModel(AssetService assets, ServiceOrderService orders, ICustomFields fields, IContactReader contacts, IBizHost host) : ServicePageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? SerialNumber { get; set; }

    /// <summary>The customer: a contact.</summary>
    [BindProperty]
    public Guid? ContactId { get; set; }

    [BindProperty]
    public string? Location { get; set; }

    [BindProperty]
    public DateOnly? InstalledOn { get; set; }

    [BindProperty]
    public int? IntervalMonths { get; set; }

    [BindProperty]
    public DateOnly? LastMaintenance { get; set; }

    [BindProperty]
    public DateOnly? NextMaintenance { get; set; }

    [BindProperty]
    public bool IsActive { get; set; } = true;

    [BindProperty]
    public string? Notes { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The installation as it is stored; null for a new one.</summary>
    public AssetDto? Stored { get; private set; }

    /// <summary>The customer that is chosen.</summary>
    public IReadOnlyList<Choice> Contacts { get; private set; } = [];

    /// <summary>The custom fields.</summary>
    public CustomFieldFormDto Custom { get; private set; } = new(ServiceNames.AssetRecord, []);

    public Task<IActionResult> OnGetAsync(Guid? contact, CancellationToken ct) => TryAsync(
        async () =>
        {
            if (Id is { } id)
            {
                if (await assets.FindAsync(id, ct) is not { } a)
                {
                    return NotFound();
                }

                (Name, SerialNumber, ContactId, Location, InstalledOn, IntervalMonths) = (a.Name, a.SerialNumber, a.ContactId, a.Location, a.InstalledOn, a.IntervalMonths);
                (LastMaintenance, NextMaintenance, IsActive, Notes, Revision) = (a.LastMaintenance, a.NextMaintenance, a.IsActive, a.Notes, a.Revision);
            }
            else
            {
                ContactId = contact;
            }

            return await ShowAsync(null, null, ct);
        },
        BackTo(ServiceModule.AssetPages));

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

                var input = new AssetInput
                {
                    Id = ChosenId,
                    Revision = Revision,
                    Name = Name,
                    SerialNumber = SerialNumber,
                    ContactId = ContactId,
                    Location = Location,
                    InstalledOn = InstalledOn,
                    IntervalMonths = IntervalMonths,
                    LastMaintenance = LastMaintenance,
                    NextMaintenance = NextMaintenance,
                    IsActive = IsActive,
                    Notes = Notes,
                };
                if (Id is { } id)
                {
                    var before = await assets.FindAsync(id, ct);
                    var saved = await assets.SaveAsync(input, id, custom, ct);

                    // work that was begun stays with the customer before
                    if (before is not null && before.ContactId != saved.ContactId && saved.OpenMaintenanceId is { } open && await orders.FindAsync(open, ct) is { } stays && stays.ContactId != saved.ContactId)
                    {
                        Flash(Text.T("service.Flash.AssetSavedStays", saved.Name, stays.Number, stays.ContactName ?? "\u2013"));
                        return Redirect(ServiceView.Asset(saved.Id));
                    }

                    return Done(saved, "service.Flash.AssetSaved");
                }

                return await MakeAsync(
                    async () => Done(await assets.SaveAsync(input, null, custom, ct), "service.Flash.AssetSaved"),
                    async known => await assets.FindAsync(known, ct) is { } made ? Done(made, "service.Flash.AssetSavedBefore") : null);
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

    private RedirectResult Done(AssetDto saved, string flash)
    {
        Flash(Text.T(flash, saved.Name));
        return Redirect(ServiceView.Asset(saved.Id));
    }

    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => Id is not { } id
        ? Task.FromResult<IActionResult>(NotFound())
        : DoAsync(() => assets.DeleteAsync(id, Revision, ct), Text.T("service.Flash.AssetDeleted"), ServiceModule.AssetPages, ServiceView.EditAsset(id));

    private async Task<IActionResult> ShowAsync(IReadOnlyDictionary<string, string[]>? posted, IReadOnlyDictionary<string, CustomFieldError>? errors, CancellationToken ct)
    {
        Stored = Id is { } id ? await assets.FindAsync(id, ct) : null;
        if (Id is not null && Stored is null)
        {
            return NotFound();
        }

        if (ContactId is { } contact)
        {
            var name = (Has("contacts.read") ? (await contacts.FindAsync(contact, ct))?.Name : null) ?? (Stored?.ContactId == contact ? Stored.ContactName : null);
            Contacts = [new Choice(contact.ToString("D"), name ?? Text.T("doc.List.UnknownContact"))];
        }

        NewKey();
        Custom = await fields.FormAsync(ServiceNames.AssetRecord, Stored?.CustomFields?.GetRawText(), posted, errors, ct);
        return Page();
    }
}
