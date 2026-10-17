using System.ComponentModel.DataAnnotations;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using MatBiz.Web.Services;
using MatBiz.Web.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Pages.Admin.Users;

/// <summary>Creates and changes an account: name, address, role, the tenants, the password; and what an administrator does for a person (unlock, reset the second factor).</summary>
public sealed class EditModel(
    PlatformDbContext db,
    IPlatformContext current,
    UserService users,
    TenantService tenants,
    SignInService signIn,
    TwoFactorService twoFactor,
    UserDirectory directory,
    TimeProvider clock,
    IAuditLog audit) : PageModelBase
{
    public sealed class InputModel
    {
        [Required(ErrorMessage = "Bitte gib einen Namen ein.")]
        [StringLength(200, ErrorMessage = "Höchstens 200 Zeichen.")]
        [Display(Name = "Name")]
        public string DisplayName { get; set; } = "";

        [Required(ErrorMessage = "Bitte gib eine E-Mail-Adresse ein.")]
        [EmailAddress(ErrorMessage = "Das ist keine gültige E-Mail-Adresse.")]
        [Display(Name = "E-Mail-Adresse")]
        public string Email { get; set; } = "";

        [Display(Name = "Rolle")]
        public PlatformRole Role { get; set; } = PlatformRole.User;

        [Display(Name = "Darf sich anmelden")]
        public bool IsActive { get; set; } = true;

        [Display(Name = "Passwort")]
        public string? Password { get; set; }

        public List<long> TenantIds { get; set; } = [];
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public User? Account { get; private set; }

    public List<SelectListItem> TenantOptions { get; private set; } = [];

    public List<SelectListItem> RoleOptions { get; } =
        [new("Benutzer", nameof(PlatformRole.User)), new("Administrator", nameof(PlatformRole.Admin))];

    public bool IsMe => Id is { } id && id == current.UserId;

    public bool HasTotp => Account?.Totp is { IsConfirmed: true };

    public bool IsLocked => Account?.LockoutEndDate > clock.GetUtcNow().UtcDateTime;

    public int Sessions { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is not null)
        {
            Account = await LoadAsync();
            if (Account is null)
            {
                return NotFound();
            }

            Input = new InputModel
            {
                DisplayName = Account.DisplayName,
                Email = Account.Email,
                Role = Account.Role,
                IsActive = Account.IsActive,
                TenantIds = [.. Account.Memberships.Select(m => m.TenantId)],
            };
        }
        else if (current.TenantId is { } tenant)
        {
            Input.TenantIds = [tenant];
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        Account = Id is null ? null : await LoadAsync();
        if (Id is not null && Account is null)
        {
            return NotFound();
        }

        if (Input.Role == PlatformRole.Anonymous)
        {
            ModelState.AddModelError("Input.Role", "Anonym ist keine Rolle eines Kontos, sondern ein Freigabelink.");
        }

        if (await users.EmailTakenAsync(Input.Email, Id))
        {
            ModelState.AddModelError("Input.Email", "Diese E-Mail-Adresse gehört schon zu einem Konto.");
        }

        if ((Account is null || !string.IsNullOrEmpty(Input.Password)) && UserService.CheckPassword(Input.Password, Input.Email) is { } problem)
        {
            ModelState.AddModelError("Input.Password", problem);
        }

        if (IsMe && (Input.Role != PlatformRole.Admin || !Input.IsActive))
        {
            ModelState.AddModelError("Input.Role", "Du kannst dir selbst die Rolle Administrator oder die Anmeldung nicht nehmen.");
        }

        if (Account is { Role: PlatformRole.Admin, IsActive: true } && (Input.Role != PlatformRole.Admin || !Input.IsActive) && !await AnotherAdminAsync(Account.Id))
        {
            ModelState.AddModelError("Input.Role", "Es muss mindestens ein aktiver Administrator bleiben.");
        }

        if (!ModelState.IsValid)
        {
            await PrepareAsync();
            return Page();
        }

        var validTenants = await db.Tenant.Where(t => Input.TenantIds.Contains(t.Id)).Select(t => t.Id).ToListAsync();
        if (Account is null)
        {
            var created = await users.CreateAsync(Input.Email, Input.DisplayName, Input.Role, Input.Password!);
            created.IsActive = Input.IsActive;
            created.DefaultTenantId = validTenants.Count > 0 ? validTenants[0] : null;
            await db.SaveChangesAsync();
            await tenants.SetTenantsAsync(created.Id, validTenants);
            await audit.WriteAsync("user.created", "User", created.Id, created.Email);
            directory.Invalidate();
            Flash($"{created.DisplayName} ist angelegt.");
            return RedirectToPage("/Admin/Users/Index");
        }

        var roleChanged = Account.Role != Input.Role;
        Account.DisplayName = Input.DisplayName.Trim();
        Account.Email = SignInService.NormalizeEmail(Input.Email);
        Account.Role = Input.Role;
        await db.SaveChangesAsync();
        await tenants.SetTenantsAsync(Account.Id, validTenants);
        if (Account.IsActive != Input.IsActive)
        {
            await users.SetActiveAsync(Account, Input.IsActive);
        }

        if (!string.IsNullOrEmpty(Input.Password))
        {
            await users.ChangePasswordAsync(Account, Input.Password);
            await audit.WriteAsync("user.password-reset", "User", Account.Id, Account.Email);
        }

        if (roleChanged)
        {
            await audit.WriteAsync("user.role-changed", "User", Account.Id, $"{Account.Email}: {Input.Role}");
        }

        directory.Invalidate();
        Flash($"{Account.DisplayName} ist gespeichert.");
        return RedirectToPage("/Admin/Users/Index");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        var account = await LoadAsync();
        if (account is null || IsMe)
        {
            FlashError("Das eigene Konto kann nicht gelöscht werden.");
            return RedirectToPage("/Admin/Users/Index");
        }

        if (account is { Role: PlatformRole.Admin, IsActive: true } && !await AnotherAdminAsync(account.Id))
        {
            FlashError("Es muss mindestens ein aktiver Administrator bleiben.");
            return RedirectToPage(new { id = Id });
        }

        await signIn.EndAllSessionsAsync(account.Id);
        db.User.Remove(account);
        await db.SaveChangesAsync();
        await audit.WriteAsync("user.deleted", "User", account.Id, account.Email);
        directory.Invalidate();
        Flash($"{account.DisplayName} ist gelöscht.");
        return RedirectToPage("/Admin/Users/Index");
    }

    public async Task<IActionResult> OnPostUnlockAsync()
    {
        if (await LoadAsync() is { } account)
        {
            account.FailedLogins = 0;
            account.LockoutEndDate = null;
            await db.SaveChangesAsync();
            Flash("Die Sperre ist aufgehoben.");
        }

        return RedirectToPage(new { id = Id });
    }

    public async Task<IActionResult> OnPostResetTotpAsync()
    {
        if (await LoadAsync() is { } account)
        {
            await twoFactor.DisableAsync(account);
            await audit.WriteAsync("totp.reset", "User", account.Id, account.Email);
            Flash("Der zweite Faktor ist zurückgesetzt. Die Person kann ihn neu einrichten.");
        }

        return RedirectToPage(new { id = Id });
    }

    public async Task<IActionResult> OnPostEndSessionsAsync()
    {
        if (await LoadAsync() is { } account)
        {
            await signIn.EndAllSessionsAsync(account.Id);
            Flash("Alle Sitzungen sind beendet.");
        }

        return RedirectToPage(new { id = Id });
    }

    private Task<bool> AnotherAdminAsync(long exceptId)
        => db.User.AnyAsync(u => u.Id != exceptId && u.Role == PlatformRole.Admin && u.IsActive);

    private Task<User?> LoadAsync()
        => db.User.Include(u => u.Totp).Include(u => u.Memberships).FirstOrDefaultAsync(u => u.Id == Id);

    private async Task PrepareAsync()
    {
        var title = Account is null ? "Neuer Benutzer" : Account.DisplayName;
        Head(title, Account is null ? "Ein Konto mit lokaler Anmeldung." : Account.Email, ("Administration", null), ("Benutzer", "/Admin/Users"), (title, null));
        var all = await db.Tenant.AsNoTracking().OrderBy(t => t.Name).ToListAsync();
        TenantOptions = [.. all.Select(t => new SelectListItem(t.Name + (t.IsActive ? "" : " (inaktiv)"), t.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), Input.TenantIds.Contains(t.Id)))];
        if (Account is not null)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            Sessions = await db.UserSession.CountAsync(s => s.UserId == Account.Id && s.RevokedDate == null && s.ExpiresDate > now);
        }
    }
}
