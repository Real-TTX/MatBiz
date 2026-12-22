using MatBiz.Contracts;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company.People;

/// <summary>
/// A person of the company (<c>/Company/People/Edit?id=…</c>): its roles and the rights it has here now, leaving the company; without an id an
/// account is added by its exact address. Rights that MatIdentity sets are shown as fixed, with its sentence.
/// </summary>
[RequireRight(KernelRights.RolesManage)]
public sealed class EditModel(IBizHost host, PeopleService people, RoleService roles, IRightCatalog catalog) : AccessPageModel(host)
{
    /// <summary>The person; null to add one.</summary>
    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    /// <summary>The address of the account to add.</summary>
    [BindProperty]
    public string? Email { get; set; }

    /// <summary>The person shown; null while adding.</summary>
    public CompanyPersonDto? Person { get; private set; }

    /// <summary>Every role of the company.</summary>
    public IReadOnlyList<RoleDto> Roles { get; private set; } = [];

    /// <summary>The roles that are checked.</summary>
    public IReadOnlySet<Guid> Checked { get; private set; } = new HashSet<Guid>();

    /// <summary>The rights of the company by module (to show the person's).</summary>
    public IReadOnlyList<RightGroupDto> Groups { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        if (Id is { } id)
        {
            Person = await people.GetAsync(id, ct);
            if (Person is null)
            {
                return NotFound();
            }

            Checked = Person.Roles.Select(r => r.Id).ToHashSet();
        }
        else
        {
            Checked = new HashSet<Guid>();
        }

        await LoadAsync(ct);
        if (Id is null && Roles.FirstOrDefault(r => r.Key == RoleRules.MemberRole) is { } member)
        {
            Checked = new HashSet<Guid> { member.Id };
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        var wanted = Posted("Role").Select(v => Guid.TryParse(v, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
        try
        {
            if (Id is { } id)
            {
                await people.SetRolesAsync(id, wanted, ct);
                Flash(Text.T("rights.People.Saved"));
                return Redirect("/Company/People/Edit?id=" + id);
            }

            var added = await people.AddByEmailAsync(Email, wanted, ct);
            Flash(Text.T("rights.People.Added", added.Name));
            return Redirect("/Company/People/Edit?id=" + added.PersonId);
        }
        catch (BizException ex)
        {
            Show(ex);
            Checked = wanted.ToHashSet();
            if (Id is { } shown)
            {
                Person = await people.GetAsync(shown, ct);
            }

            await LoadAsync(ct);
            return Page();
        }
    }

    public async Task<IActionResult> OnPostRemoveAsync(CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await people.RemoveAsync(id, ct);
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
            return Redirect("/Company/People/Edit?id=" + id);
        }

        Flash(Text.T("rights.People.Removed"));
        return Redirect("/Company/People");
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Roles = await roles.ListAsync(ct);
        Groups = catalog.For(Actor.CompanyId);
    }
}
