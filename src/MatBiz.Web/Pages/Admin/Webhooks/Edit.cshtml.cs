using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Events;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Configuration;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Pages.Admin.Webhooks;

/// <summary>A webhook: its address, the events it gets, its secret (shown once), its last deliveries and a test.</summary>
public sealed class EditModel(PlatformDbContext db, ModuleRegistry registry, SecretProtector secrets, IPlatformContext platform, TimeProvider clock, IAuditLog audit) : PageModelBase
{
    public const string TestEvent = "platform.webhook.test";

    public sealed class InputModel
    {
        [Required(ErrorMessage = "Bitte gib einen Namen ein.")]
        [StringLength(100, ErrorMessage = "Höchstens 100 Zeichen.")]
        [Display(Name = "Name")]
        public string Name { get; set; } = "";

        [Required(ErrorMessage = "Bitte gib die Adresse ein.")]
        [Url(ErrorMessage = "Das ist keine gültige Adresse.")]
        [Display(Name = "Adresse")]
        public string Url { get; set; } = "";

        [Display(Name = "Aktiv")]
        public bool IsActive { get; set; } = true;

        [Display(Name = "Alle Ereignisse")]
        public bool AllEvents { get; set; } = true;

        public List<string> EventTypes { get; set; } = [];
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public WebhookSubscription? Hook { get; private set; }

    public List<SelectListItem> Events { get; private set; } = [];

    public Dictionary<string, string> EventHints { get; private set; } = [];

    public List<WebhookDelivery> Deliveries { get; private set; } = [];

    /// <summary>Shown once: after the webhook was created or its secret renewed.</summary>
    public string? NewSecret { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is not null)
        {
            Hook = await db.WebhookSubscription.FirstOrDefaultAsync(w => w.Id == Id);
            if (Hook is null)
            {
                return NotFound();
            }

            Input = new InputModel { Name = Hook.Name, Url = Hook.Url, IsActive = Hook.IsActive, AllEvents = Hook.EventTypes.Count == 0, EventTypes = Hook.EventTypes };
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (platform.TenantId is null)
        {
            FlashError("Wähle zuerst einen Mandanten.");
            return RedirectToPage("/Admin/Webhooks/Index");
        }

        Hook = Id is null ? null : await db.WebhookSubscription.FirstOrDefaultAsync(w => w.Id == Id);
        if (Id is not null && Hook is null)
        {
            return NotFound();
        }

        if (Uri.TryCreate(Input.Url, UriKind.Absolute, out var uri) && uri.Scheme is not ("https" or "http"))
        {
            ModelState.AddModelError("Input.Url", "Nur http:// und https:// sind möglich.");
        }

        var types = Input.AllEvents ? [] : Input.EventTypes.Where(t => registry.Event(t) is not null).Distinct().ToList();
        if (!Input.AllEvents && types.Count == 0)
        {
            ModelState.AddModelError("Input.EventTypes", "Bitte wähle mindestens ein Ereignis oder „Alle Ereignisse“.");
        }

        if (!ModelState.IsValid)
        {
            await PrepareAsync();
            return Page();
        }

        var created = Hook is null;
        string? secret = null;
        if (Hook is null)
        {
            secret = WebhookSignature.NewSecret();
            Hook = new WebhookSubscription { SecretProtected = secrets.Protect(secret) };
            db.WebhookSubscription.Add(Hook);
        }

        Hook.Name = Input.Name.Trim();
        Hook.Url = Input.Url.Trim();
        Hook.IsActive = Input.IsActive;
        Hook.EventTypes = types;
        if (Input.IsActive)
        {
            Hook.FailedInRow = 0;
        }

        await db.SaveChangesAsync();
        await audit.WriteAsync(created ? "webhook.created" : "webhook.updated", "WebhookSubscription", Hook.Id, Hook.Url);
        if (secret is null)
        {
            Flash("Der Webhook ist gespeichert.");
            return RedirectToPage("/Admin/Webhooks/Index");
        }

        Id = Hook.Id;
        NewSecret = secret;
        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostSecretAsync()
    {
        Hook = await db.WebhookSubscription.FirstOrDefaultAsync(w => w.Id == Id);
        if (Hook is null)
        {
            return NotFound();
        }

        NewSecret = WebhookSignature.NewSecret();
        Hook.SecretProtected = secrets.Protect(NewSecret);
        await db.SaveChangesAsync();
        await audit.WriteAsync("webhook.secret-renewed", "WebhookSubscription", Hook.Id, Hook.Url);
        Input = new InputModel { Name = Hook.Name, Url = Hook.Url, IsActive = Hook.IsActive, AllEvents = Hook.EventTypes.Count == 0, EventTypes = Hook.EventTypes };
        await PrepareAsync();
        return Page();
    }

    /// <summary>Queues a test event for this webhook only: the sender delivers it within seconds, the list below shows the answer.</summary>
    public async Task<IActionResult> OnPostTestAsync()
    {
        var hook = await db.WebhookSubscription.FirstOrDefaultAsync(w => w.Id == Id);
        if (hook is null)
        {
            return NotFound();
        }

        using var data = JsonDocument.Parse(JsonSerializer.Serialize(new { message = "Testnachricht von MatBiz", webhook = hook.Name }, EventEnvelope.Json));
        var envelope = new EventEnvelope(Guid.NewGuid(), TestEvent, 1, clock.GetUtcNow().UtcDateTime, hook.TenantId, platform.UserId, PlatformCoreModule.ModuleId,
            platform.CorrelationId, data.RootElement.Clone());
        db.WebhookDelivery.Add(new WebhookDelivery
        {
            SubscriptionId = hook.Id,
            TenantId = hook.TenantId,
            EventId = envelope.Id,
            EventType = TestEvent,
            Payload = envelope.ToJson(),
        });
        await db.SaveChangesAsync();
        Flash("Eine Testnachricht ist unterwegs. Lade die Seite in einigen Sekunden neu, um die Antwort zu sehen.");
        return RedirectToPage(new { id = Id });
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        var hook = await db.WebhookSubscription.FirstOrDefaultAsync(w => w.Id == Id);
        if (hook is not null)
        {
            db.WebhookSubscription.Remove(hook);
            await db.SaveChangesAsync();
            await audit.WriteAsync("webhook.deleted", "WebhookSubscription", hook.Id, hook.Url);
            Flash("Der Webhook ist gelöscht.");
        }

        return RedirectToPage("/Admin/Webhooks/Index");
    }

    private async Task PrepareAsync()
    {
        var title = Hook is null ? "Neuer Webhook" : Hook.Name;
        Head(title, "Jede Zustellung trägt X-MatBiz-Event, X-MatBiz-Delivery, X-MatBiz-Timestamp und X-MatBiz-Signature (sha256=HMAC über Zeitstempel.Body).",
            ("Administration", null), ("Webhooks", "/Admin/Webhooks"), (title, null));
        Events = [.. registry.Events.Select(e => new SelectListItem(e.Type, e.Type, Input.EventTypes.Contains(e.Type)))];
        EventHints = registry.Events.ToDictionary(e => e.Type, e => $"v{e.Version} · {e.Description}");
        if (Hook is not null && Hook.Id > 0)
        {
            Deliveries = await db.WebhookDelivery.AsNoTracking().Where(d => d.SubscriptionId == Hook.Id).OrderByDescending(d => d.Id).Take(20).ToListAsync();
        }
    }
}
