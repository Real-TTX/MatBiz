using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MatBiz.Core.Security;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Services;
using MatBiz.Sdk.Ui;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Web.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Pages.Account;

public sealed class ProfileModel(PlatformDbContext db, IPlatformContext current, UserService users, SignInService signIn, IAuditLog audit) : PageModelBase
{
    public sealed class ProfileInput
    {
        [Required(ErrorMessage = "Bitte gib deinen Namen ein.")]
        [Display(Name = "Name")]
        public string DisplayName { get; set; } = "";

        [Display(Name = "Darstellung")]
        public string Theme { get; set; } = "system";
    }

    public sealed class PasswordInput
    {
        [Display(Name = "Aktuelles Passwort")]
        public string? Current { get; set; }

        [Required(ErrorMessage = "Bitte gib das neue Passwort ein.")]
        [Display(Name = "Neues Passwort")]
        public string New { get; set; } = "";

        [Required(ErrorMessage = "Bitte wiederhole das neue Passwort.")]
        [Display(Name = "Neues Passwort wiederholen")]
        public string Repeat { get; set; } = "";
    }

    [BindProperty]
    public ProfileInput Profile { get; set; } = new();

    [BindProperty]
    public PasswordInput Password { get; set; } = new();

    public string Email { get; private set; } = "";

    public bool HasPassword { get; private set; }

    public async Task OnGetAsync()
    {
        var user = await LoadAsync();
        Prepare(user);
    }

    public async Task<IActionResult> OnPostProfileAsync()
    {
        var user = await LoadAsync();
        ModelState.Remove("Password.New");
        ModelState.Remove("Password.Repeat");
        if (!ModelState.IsValid)
        {
            Prepare(user);
            return Page();
        }

        user.DisplayName = Profile.DisplayName.Trim();
        user.Theme = Profile.Theme is "light" or "dark" ? Profile.Theme : "system";
        await db.SaveChangesAsync();
        await signIn.RefreshAsync(HttpContext, user);
        Flash("Dein Profil ist gespeichert.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostPasswordAsync()
    {
        var user = await LoadAsync();
        ModelState.Remove("Profile.DisplayName");
        if (user.PasswordHash is not null && !PasswordHasher.Verify(Password.Current ?? string.Empty, user.PasswordHash))
        {
            ModelState.AddModelError("Password.Current", "Das aktuelle Passwort stimmt nicht.");
        }

        if (UserService.CheckPassword(Password.New, user.Email) is { } problem)
        {
            ModelState.AddModelError("Password.New", problem);
        }
        else if (Password.New != Password.Repeat)
        {
            ModelState.AddModelError("Password.Repeat", "Die Passwörter stimmen nicht überein.");
        }

        if (!ModelState.IsValid)
        {
            Prepare(user);
            return Page();
        }

        var keep = Guid.TryParse(User.FindFirstValue(PlatformClaims.Session), out var token) ? token : (Guid?)null;
        await users.ChangePasswordAsync(user, Password.New, keep);
        await audit.WriteAsync("password.changed", "User", user.Id);
        Flash("Das Passwort ist geändert. Andere Geräte sind abgemeldet.");
        return RedirectToPage();
    }

    private async Task<User> LoadAsync()
        => await db.User.Include(u => u.Totp).FirstAsync(u => u.Id == current.UserId);

    private void Prepare(User user)
    {
        Email = user.Email;
        HasPassword = user.PasswordHash is not null;
        Head("Mein Konto", "Dein Name, deine Darstellung und dein Passwort.", ("Mein Konto", null));
    }
}
