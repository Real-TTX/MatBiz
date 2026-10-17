using MatBiz.Sdk.Ui;
using MatBiz.Web.Data;
using MatBiz.Web.Platform;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Pages.Admin;

/// <summary>
/// The event catalogue: every event type the installed modules publish, with version and payload, and the envelope every event comes in.
/// Integrations and webhooks are built against it; the contract test keeps it backward compatible.
/// </summary>
public sealed class EventsModel(ModuleRegistry registry, PlatformDbContext db) : PageModelBase
{
    public IReadOnlyList<EventContract> Events { get; private set; } = [];

    public int Pending { get; private set; }

    public int Failed { get; private set; }

    public async Task OnGetAsync()
    {
        Head("Ereignisse", "Was die Module veröffentlichen: in der Outbox des Moduls gespeichert (in derselben Transaktion), dann an Module, Plugins und Webhooks zugestellt.",
            ("Administration", null), ("Ereignisse", null));
        Events = EventCatalog.Describe(registry.Events);
        Pending = await db.OutboxMessage.CountAsync(m => m.ProcessedDate == null);
        Failed = await db.WebhookDelivery.CountAsync(d => d.State == Data.Entities.DeliveryState.Failed);
    }

    public string ModuleName(string id) => registry.Find(id)?.Module.Name ?? id;
}
