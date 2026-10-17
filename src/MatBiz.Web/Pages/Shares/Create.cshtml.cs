using System.ComponentModel.DataAnnotations;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Platform;
using MatBiz.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Shares;

/// <summary>Makes a share link to one record of a module (the role "Anonym"): title, message, expiry, an optional password; the link is shown at the end.</summary>
[RequirePermission(PlatformCoreModule.Permissions.Share)]
public sealed class CreateModel(ShareService shares, IPlatformContext platform, ModuleRegistry registry, IAuditLog audit) : PageModelBase
{
    public sealed class InputModel
    {
        [Required(ErrorMessage = "Bitte gib einen Titel ein.")]
        [StringLength(200, ErrorMessage = "Höchstens 200 Zeichen.")]
        [Display(Name = "Titel")]
        public string Title { get; set; } = "";

        [StringLength(1000, ErrorMessage = "Höchstens 1000 Zeichen.")]
        [Display(Name = "Nachricht an die Empfänger")]
        public string? Message { get; set; }

        [Range(1, 365, ErrorMessage = "Zwischen 1 und 365 Tagen.")]
        [Display(Name = "Gültig (Tage)")]
        public int Days { get; set; } = 14;

        [Display(Name = "Mit Passwort schützen")]
        public bool UsePassword { get; set; }

        [Display(Name = "Passwort")]
        public string? Password { get; set; }
    }

    [BindProperty(SupportsGet = true)]
    public string Type { get; set; } = "";

    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public string? CreatedLink { get; private set; }

    public string Label { get; private set; } = "";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var resource = await LoadAsync(ct);
        if (resource is null)
        {
            return NotFound();
        }

        Input = new InputModel { Title = resource.Title, Days = shares.DefaultDays };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is null)
        {
            return NotFound();
        }

        if (Input.UsePassword && (Input.Password is null || Input.Password.Length < 6))
        {
            ModelState.AddModelError("Input.Password", "Das Passwort braucht mindestens 6 Zeichen.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var link = await shares.CreateAsync(Type, Id, Input.Title, Input.Message, Input.Days, Input.UsePassword ? Input.Password : null, ct);
        await audit.WriteAsync("share.created", "ShareLink", link.Id, $"{Type} #{Id}: {link.Title}", ct);
        CreatedLink = shares.LinkOf(link);
        return Page();
    }

    private async Task<SharedResource?> LoadAsync(CancellationToken ct)
    {
        var type = shares.TypeOf(Type);
        if (type is null || !registry.IsEnabled(type.ModuleId, platform.TenantId) || !platform.Has(type.Permission))
        {
            return null;
        }

        Label = type.Label;
        Head("Freigabelink erstellen", $"{type.Label}: nur lesen, ohne Konto, mit Ablaufdatum.", ("Freigabelink", null));
        var probe = new MatBiz.Web.Data.Entities.ShareLink { TenantId = platform.TenantId ?? 0, ResourceType = Type, ResourceId = Id };
        return await shares.LoadAsync(probe, ct);
    }

    public string Back => SafeReturn(ReturnUrl, "/");
}
