using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Projects;
using MatBiz.Domain.Projects;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Projects;
using MatBiz.Projects.Business;
using MatBiz.Web.Fields;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Projects.Pages;

/// <summary>Makes or changes a project (<c>/projects/Edit</c>, <c>?id=</c> for one that exists, <c>?contact=</c> for a new one of a customer); deletes one without hours.</summary>
[RequireRight(ProjectsModule.Write)]
public sealed class EditModel(
    ProjectService projects, TimeService times, ICustomFields fields, IContactReader contacts, IItemReader items, IModules modules, IBizHost host) : ProjectPageModel(host)
{
    /// <summary>How many services the picker offers at once.</summary>
    private const int PickSize = 20;

    private readonly IBizHost _host = host;

    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The customer: a contact.</summary>
    [BindProperty]
    public Guid? ContactId { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public ProjectStatus Status { get; set; } = ProjectStatus.Active;

    [BindProperty]
    public long? ManagerId { get; set; }

    [BindProperty]
    public DateOnly? StartDate { get; set; }

    [BindProperty]
    public DateOnly? EndDate { get; set; }

    [BindProperty]
    public decimal? BudgetHours { get; set; }

    [BindProperty]
    public decimal? BudgetAmount { get; set; }

    [BindProperty]
    public decimal? HourlyRate { get; set; }

    [BindProperty]
    public Guid? ItemId { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The project as it is stored; null for a new one.</summary>
    public ProjectDto? Stored { get; private set; }

    /// <summary>The customer that is chosen.</summary>
    public IReadOnlyList<Choice> Contacts { get; private set; } = [];

    /// <summary>The service that is chosen.</summary>
    public IReadOnlyList<Choice> Items { get; private set; } = [];

    /// <summary>The members of the company.</summary>
    public IReadOnlyList<Choice> Persons { get; private set; } = [];

    /// <summary>The states.</summary>
    public IReadOnlyList<Choice> Statuses { get; } = [.. Enum.GetValues<ProjectStatus>().Select(s => new Choice(s.ToString(), ProjectView.Status(s).Label))];

    /// <summary>The custom fields.</summary>
    public CustomFieldFormDto Custom { get; private set; } = new(ProjectsNames.ProjectRecord, []);

    /// <summary>Whether services can be chosen.</summary>
    public bool ItemsOn => modules.IsOn(ModuleIds.Items, _host.Actor.CompanyId) && Has("items.read");

    /// <summary>The price of an hour from the settings, shown where the project has none.</summary>
    public decimal? DefaultRate => projects.DefaultRate;

    public Task<IActionResult> OnGetAsync(Guid? contact, CancellationToken ct) => TryAsync(
        async () =>
        {
            if (Id is { } id)
            {
                if (await projects.GetAsync(id, ct) is not { } p)
                {
                    return NotFound();
                }

                (ContactId, Name, Status, ManagerId, StartDate, EndDate) = (p.ContactId, p.Name, p.Status, p.ManagerId, p.StartDate, p.EndDate);
                (BudgetHours, BudgetAmount, HourlyRate, ItemId, Description, Revision) = (p.BudgetHours, p.BudgetAmount, p.HourlyRate, p.ItemId, p.Description, p.Revision);
            }
            else
            {
                (ContactId, StartDate) = (contact, await times.TodayAsync(ct));

                // an administrator can work here without being a member; only a member leads a project
                ManagerId = (await times.MembersAsync(ct)).Any(m => m.PersonId == PersonId) ? PersonId : null;
            }

            return await ShowAsync(null, null, ct);
        },
        BackTo(ProjectsModule.Pages));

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

                var input = new ProjectInput
                {
                    Id = ChosenId,
                    Revision = Revision,
                    Name = Name,
                    Status = Status,
                    ContactId = ContactId,
                    ManagerId = ManagerId,
                    StartDate = StartDate,
                    EndDate = EndDate,
                    BudgetHours = BudgetHours,
                    BudgetAmount = BudgetAmount,
                    HourlyRate = HourlyRate,
                    ItemId = ItemId,
                    Description = Description,
                };
                return Id is { } id
                    ? Done(await projects.SaveAsync(input, id, custom, ct), "projects.Flash.Saved")
                    : await MakeAsync(
                        async () => Done(await projects.SaveAsync(input, null, custom, ct), "projects.Flash.Saved"),
                        async known => await projects.GetAsync(known, ct) is { } made ? Done(made, "projects.Flash.SavedBefore") : null);
            },
            async ex =>
            {
                if (ex is ProjectFieldsException no)
                {
                    CustomFieldForm.AddErrors(ModelState, no.Errors, (key, args) => Text.T(key, args));
                    return await ShowAsync(custom, no.Errors, ct);
                }

                AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
                return await ShowAsync(custom, null, ct);
            });
    }

    private RedirectResult Done(ProjectDto saved, string flash)
    {
        Flash(Text.T(flash, saved.Name));
        return Redirect(ProjectView.Details(saved.Id));
    }

    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => Id is not { } id
        ? Task.FromResult<IActionResult>(NotFound())
        : TryAsync(
            async () =>
            {
                await projects.DeleteAsync(id, Revision, ct);
                Flash(Text.T("projects.Flash.Deleted"));
                return Redirect(ProjectsModule.Pages);
            },
            BackTo(ProjectView.Edit(id)));

    /// <summary>The services the picker offers.</summary>
    public async Task<IActionResult> OnGetItemsAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        if (!ItemsOn)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var number = Math.Clamp(page ?? 1, 1, 100);
        var found = await items.SearchAsync(q ?? string.Empty, Math.Min((number * PickSize) + 1, 100), ItemKind.Service, ct);
        return new JsonResult(new
        {
            items = found.Skip((number - 1) * PickSize).Take(PickSize).Select(i => new { value = i.AppId.ToString("D"), name = Named(i), description = i.UnitLabel }),
            more = found.Count > number * PickSize,
        });
    }

    private static string Named(ItemRef item) => item.Number + " " + item.Name;

    private async Task<IActionResult> ShowAsync(IReadOnlyDictionary<string, string[]>? posted, IReadOnlyDictionary<string, CustomFieldError>? errors, CancellationToken ct)
    {
        Stored = Id is { } id ? await projects.GetAsync(id, ct) : null;
        if (Id is not null && Stored is null)
        {
            return NotFound();
        }

        if (ContactId is { } contact)
        {
            var name = (Has("contacts.read") ? (await contacts.FindAsync(contact, ct))?.Name : null) ?? (Stored?.ContactId == contact ? Stored.ContactName : null);
            Contacts = [new Choice(contact.ToString("D"), name ?? Text.T("doc.List.UnknownContact"))];
        }

        if (ItemId is { } item)
        {
            Items = [new Choice(item.ToString("D"), await items.FindAsync(item, ct) is { } found ? Named(found) : Text.T("projects.Item.Unknown"))];
        }

        var members = (await times.MembersAsync(ct)).ToList();
        if (ManagerId is { } manager && members.All(m => m.PersonId != manager))
        {
            // who led it is no member any more: the form keeps it until somebody else is chosen
            members.Add(new PersonRefDto(manager, Text.T("projects.Person.Former"), string.Empty, false));
        }

        Persons = [new Choice(string.Empty, Text.T("projects.Person.None")), .. members.Select(m => new Choice(m.PersonId.ToString(CultureInfo.InvariantCulture), m.Name))];
        NewKey();
        Custom = await fields.FormAsync(ProjectsNames.ProjectRecord, Stored?.CustomFields?.GetRawText(), posted, errors, ct);
        return Page();
    }
}
