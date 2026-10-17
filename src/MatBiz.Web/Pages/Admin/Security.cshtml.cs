using System.ComponentModel.DataAnnotations;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Configuration;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Admin;

/// <summary>The settings of the installation itself (app.json): address, time zone, sessions, the second factor, share links, the audit log, plugins.</summary>
public sealed class SecurityModel(ConfigStore config, IAuditLog audit) : PageModelBase
{
    public sealed class InputModel
    {
        [Url(ErrorMessage = "Das ist keine gültige Adresse.")]
        [Display(Name = "Öffentliche Adresse")]
        public string? PublicUrl { get; set; }

        [Required(ErrorMessage = "Bitte gib eine Zeitzone ein.")]
        [Display(Name = "Zeitzone")]
        public string TimeZone { get; set; } = "Europe/Berlin";

        [Display(Name = "Cookie nur über HTTPS")]
        public bool ForceSecureCookie { get; set; }

        [Range(1, 365, ErrorMessage = "Zwischen 1 und 365 Tagen.")]
        [Display(Name = "Sitzungsdauer (Tage)")]
        public int SessionDays { get; set; } = 14;

        [Display(Name = "Zweiter Faktor für Administratoren")]
        public bool RequireTotpForAdmins { get; set; }

        [Display(Name = "Zweiter Faktor für alle")]
        public bool RequireTotpForAll { get; set; }

        [Range(1, 365, ErrorMessage = "Zwischen 1 und 365 Tagen.")]
        [Display(Name = "Freigabelinks gelten standardmäßig (Tage)")]
        public int ShareLinkDays { get; set; } = 14;

        [Range(0, 3650, ErrorMessage = "Zwischen 0 und 3650 Tagen.")]
        [Display(Name = "Audit-Log aufbewahren (Tage)")]
        public int AuditRetentionDays { get; set; } = 365;

        [Display(Name = "Assembly-Plugins erlauben")]
        public bool AllowAssemblyPlugins { get; set; } = true;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public void OnGet()
    {
        var c = config.Current;
        Input = new InputModel
        {
            PublicUrl = c.Server.PublicUrl,
            TimeZone = c.Server.TimeZone,
            ForceSecureCookie = c.Server.ForceSecureCookie,
            SessionDays = c.Security.SessionDays,
            RequireTotpForAdmins = c.Security.RequireTotpForAdmins,
            RequireTotpForAll = c.Security.RequireTotpForAll,
            ShareLinkDays = c.Security.ShareLinkDays,
            AuditRetentionDays = c.Security.AuditRetentionDays,
            AllowAssemblyPlugins = c.Plugins.AllowAssemblyPlugins,
        };
        Prepare();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(Input.TimeZone ?? string.Empty, out _))
        {
            ModelState.AddModelError("Input.TimeZone", "Diese Zeitzone ist unbekannt (z. B. Europe/Berlin).");
        }

        if (!ModelState.IsValid)
        {
            Prepare();
            return Page();
        }

        var zoneChanged = config.Current.Server.TimeZone != Input.TimeZone;
        config.Update(c =>
        {
            c.Server.PublicUrl = (Input.PublicUrl ?? string.Empty).Trim().TrimEnd('/');
            c.Server.TimeZone = Input.TimeZone!;
            c.Server.ForceSecureCookie = Input.ForceSecureCookie;
            c.Security.SessionDays = Input.SessionDays;
            c.Security.RequireTotpForAdmins = Input.RequireTotpForAdmins || Input.RequireTotpForAll;
            c.Security.RequireTotpForAll = Input.RequireTotpForAll;
            c.Security.ShareLinkDays = Input.ShareLinkDays;
            c.Security.AuditRetentionDays = Input.AuditRetentionDays;
            c.Plugins.AllowAssemblyPlugins = Input.AllowAssemblyPlugins;
        });
        if (zoneChanged)
        {
            Fmt.Configure(Input.TimeZone!);
        }

        await audit.WriteAsync("settings.changed", "AppConfig", null, "Sicherheit und Server", ct);
        Flash("Die Einstellungen sind gespeichert." + (Input.ForceSecureCookie != config.Current.Server.ForceSecureCookie ? " Das Cookie folgt nach einem Neustart." : string.Empty));
        return RedirectToPage();
    }

    private void Prepare() => Head("Sicherheit", "Einstellungen der Installation (data/config/app.json). Datenbank und Server lassen sich auch per Umgebungsvariable setzen.",
        ("Administration", null), ("Sicherheit", null));
}
