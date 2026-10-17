using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Pages.Admin.Tenants;

/// <summary>Creates and changes a tenant: name, short name, description, active, and who works in it.</summary>
public sealed class EditModel(PlatformDbContext db, TenantService tenants, IAuditLog audit) : PageModelBase
{
    public sealed class InputModel
    {
        [Required(ErrorMessage = "Bitte gib einen Namen ein.")]
        [StringLength(200, ErrorMessage = "Höchstens 200 Zeichen.")]
        [Display(Name = "Name")]
        public string Name { get; set; } = "";

        [StringLength(60, ErrorMessage = "Höchstens 60 Zeichen.")]
        [Display(Name = "Kürzel")]
        public string? Slug { get; set; }

        [StringLength(1000, ErrorMessage = "Höchstens 1000 Zeichen.")]
        [Display(Name = "Beschreibung")]
        public string? Description { get; set; }

        [Display(Name = "Aktiv")]
        public bool IsActive { get; set; } = true;

        public List<long> MemberIds { get; set; } = [];
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public Tenant? Tenant { get; private set; }

    public List<SelectListItem> People { get; private set; } = [];

    public Dictionary<string, string> PeopleHints { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is not null)
        {
            Tenant = await LoadAsync();
            if (Tenant is null)
            {
                return NotFound();
            }

            Input = new InputModel
            {
                Name = Tenant.Name,
                Slug = Tenant.Slug,
                Description = Tenant.Description,
                IsActive = Tenant.IsActive,
                MemberIds = [.. Tenant.Members.Select(m => m.UserId)],
            };
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        Tenant = Id is null ? null : await LoadAsync();
        if (Id is not null && Tenant is null)
        {
            return NotFound();
        }

        var slug = string.IsNullOrWhiteSpace(Input.Slug) ? TenantSlug.From(Input.Name) : Input.Slug.Trim().ToLowerInvariant();
        if (ModelState.IsValid && await tenants.CheckAsync(Input.Name, slug, Id) is { } problem)
        {
            ModelState.AddModelError("Input.Slug", problem);
        }

        if (!ModelState.IsValid)
        {
            await PrepareAsync();
            return Page();
        }

        var members = await db.User.Where(u => Input.MemberIds.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        if (Tenant is null)
        {
            var created = await tenants.CreateAsync(Input.Name, slug, Input.Description);
            await tenants.SetMembersAsync(created.Id, members);
            await audit.WriteAsync("tenant.created", "Tenant", created.Id, created.Name);
            Flash($"Der Mandant {created.Name} ist angelegt.");
            return RedirectToPage("/Admin/Tenants/Index");
        }

        Tenant.Name = Input.Name.Trim();
        Tenant.Slug = slug;
        Tenant.Description = string.IsNullOrWhiteSpace(Input.Description) ? null : Input.Description.Trim();
        await db.SaveChangesAsync();
        if (Tenant.IsActive != Input.IsActive)
        {
            await tenants.SetActiveAsync(Tenant, Input.IsActive);
        }

        await tenants.SetMembersAsync(Tenant.Id, members);
        Flash($"Der Mandant {Tenant.Name} ist gespeichert.");
        return RedirectToPage("/Admin/Tenants/Index");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        var tenant = await LoadAsync();
        if (tenant is null)
        {
            return RedirectToPage("/Admin/Tenants/Index");
        }

        if (await db.Tenant.CountAsync() <= 1)
        {
            FlashError("Der letzte Mandant kann nicht gelöscht werden.");
            return RedirectToPage(new { id = Id });
        }

        // Soft delete: the data of the modules stays in the database (with this tenant id) and can be brought back from the database if needed.
        db.Tenant.Remove(tenant);
        db.TenantMember.RemoveRange(tenant.Members);
        await db.SaveChangesAsync();
        await tenants.SetActiveAsync(tenant, false);
        await audit.WriteAsync("tenant.deleted", "Tenant", tenant.Id, tenant.Name);
        Flash($"Der Mandant {tenant.Name} ist gelöscht.");
        return RedirectToPage("/Admin/Tenants/Index");
    }

    private Task<Tenant?> LoadAsync() => db.Tenant.Include(t => t.Members).FirstOrDefaultAsync(t => t.Id == Id);

    private async Task PrepareAsync()
    {
        var title = Tenant is null ? "Neuer Mandant" : Tenant.Name;
        Head(title, Tenant is null ? "Eine Organisation mit eigenen Daten." : $"Kürzel {Tenant.Slug}", ("Administration", null), ("Mandanten", "/Admin/Tenants"), (title, null));
        var users = await db.User.AsNoTracking().Where(u => u.IsActive).OrderBy(u => u.DisplayName).ToListAsync();
        People = [.. users.Select(u => new SelectListItem(u.DisplayName, u.Id.ToString(CultureInfo.InvariantCulture), Input.MemberIds.Contains(u.Id)))];
        PeopleHints = users.ToDictionary(u => u.Id.ToString(CultureInfo.InvariantCulture), u => u.Email + (u.Role == PlatformRole.Admin ? " · Administrator" : string.Empty));
    }
}
