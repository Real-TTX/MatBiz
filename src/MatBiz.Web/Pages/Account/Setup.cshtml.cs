using System.ComponentModel.DataAnnotations;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using MatBiz.Web.Services;
using MatBiz.Web.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Pages.Account;

/// <summary>The first start: creates the first tenant and the first administrator (a member of it). The page exists only while there is no administrator.</summary>
[AllowAnonymous]
public sealed class SetupModel(PlatformDbContext db, UserService users, SignInService signIn, SetupState setup, IAuditLog audit, IPlatformContext platform) : PageModelBase
{
    public sealed class InputModel
    {
        [Required(ErrorMessage = "Bitte gib den Namen des Unternehmens ein.")]
        [StringLength(200, ErrorMessage = "Höchstens 200 Zeichen.")]
        [Display(Name = "Unternehmen")]
        public string Company { get; set; } = "";

        [Required(ErrorMessage = "Bitte gib deinen Namen ein.")]
        [Display(Name = "Name")]
        public string DisplayName { get; set; } = "";

        [Required(ErrorMessage = "Bitte gib eine E-Mail-Adresse ein.")]
        [EmailAddress(ErrorMessage = "Das ist keine gültige E-Mail-Adresse.")]
        [Display(Name = "E-Mail-Adresse")]
        public string Email { get; set; } = "";

        [Required(ErrorMessage = "Bitte wähle ein Passwort.")]
        [Display(Name = "Passwort")]
        public string Password { get; set; } = "";

        [Required(ErrorMessage = "Bitte wiederhole das Passwort.")]
        [Display(Name = "Passwort wiederholen")]
        public string PasswordRepeat { get; set; } = "";
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync()
    {
        ViewData["Title"] = "Einrichtung";
        return await db.User.AnyAsync(u => u.Role == PlatformRole.Admin) ? RedirectToPage("/Account/Login") : Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        ViewData["Title"] = "Einrichtung";
        if (await db.User.AnyAsync(u => u.Role == PlatformRole.Admin))
        {
            return RedirectToPage("/Account/Login");
        }

        if (ModelState.IsValid)
        {
            if (UserService.CheckPassword(Input.Password, Input.Email) is { } problem)
            {
                ModelState.AddModelError("Input.Password", problem);
            }
            else if (Input.Password != Input.PasswordRepeat)
            {
                ModelState.AddModelError("Input.PasswordRepeat", "Die Passwörter stimmen nicht überein.");
            }
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        // Nobody is signed in yet: the first steps run as the setup itself, as an administrator (the tenant is not there yet).
        User admin;
        using (platform.RunAs(null, null, "Einrichtung"))
        {
            var tenant = new Tenant { Name = Input.Company.Trim(), Slug = TenantSlug.From(Input.Company) };
            db.Tenant.Add(tenant);
            await db.SaveChangesAsync();
            PlatformEvents.TenantCreated(db, tenant);
            await db.SaveChangesAsync();

            admin = await users.CreateAsync(Input.Email, Input.DisplayName, PlatformRole.Admin, Input.Password);
            admin.DefaultTenantId = tenant.Id;
            db.TenantMember.Add(new TenantMember { TenantId = tenant.Id, UserId = admin.Id });
            await db.SaveChangesAsync();
            await audit.WriteAsync("setup", "User", admin.Id, $"Erster Administrator {admin.Email}, Mandant {tenant.Name}");
        }

        setup.MarkDone();
        await signIn.StartSessionAsync(HttpContext, admin);
        Flash("Willkommen! MatBiz ist eingerichtet.");
        return RedirectToPage("/Index");
    }
}
