using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Pages.Admin.Webhooks;

/// <summary>The webhooks of the active tenant: addresses that get its events, signed, with retries.</summary>
public sealed class IndexModel(PlatformDbContext db, IPlatformContext platform) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        Head("Webhooks", $"Ereignisse des Mandanten {platform.TenantName} an andere Systeme senden (HTTP POST, signiert mit HMAC-SHA256).",
            ("Administration", null), ("Webhooks", null));
        var spec = new ListSpec<WebhookSubscription>
        {
            Id = "webhooks",
            Action = "/Admin/Webhooks",
            Label = "Webhooks",
            Noun = "Webhooks",
            SearchPlaceholder = "Name oder Adresse …",
            Search = (q, text) =>
            {
                var like = SqlLike.Contains(text);
                return q.Where(w => EF.Functions.ILike(w.Name, like) || EF.Functions.ILike(w.Url, like));
            },
            Filters =
            [
                new FilterSpec<WebhookSubscription>("status", "Status", [new("aktiv", "Aktiv"), new("aus", "Ausgeschaltet"), new("fehler", "Mit Fehlern")],
                    (q, v) => v switch { "aktiv" => q.Where(w => w.IsActive), "aus" => q.Where(w => !w.IsActive), _ => q.Where(w => w.FailedInRow > 0) }),
            ],
            Sorts = new Dictionary<string, (string, Func<IQueryable<WebhookSubscription>, bool, IOrderedQueryable<WebhookSubscription>>)>
            {
                ["name"] = ("Name", (q, d) => d ? q.OrderByDescending(w => w.Name) : q.OrderBy(w => w.Name)),
                ["last"] = ("Letzte Zustellung", (q, d) => d ? q.OrderByDescending(w => w.LastDeliveryDate) : q.OrderBy(w => w.LastDeliveryDate)),
            },
            DefaultSort = "name",
        };

        var result = await ListBuilder.RunAsync(db.WebhookSubscription.AsNoTracking(), Request, spec, HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        Table = TableModel.Of("webhook-table", "Webhooks", result.Items,
        [
            (new TableColumn("Name"), w => Ui.NameWithSub(w.Name, $"/Admin/Webhooks/Edit?id={w.Id}", w.PluginId is null ? null : "Plugin " + w.PluginId)),
            (new TableColumn("Adresse", HideOnPhone: true, Mono: true), w => Ui.Text(w.Url)),
            (new TableColumn("Ereignisse", HideOnPhone: true), w => Ui.Text(w.EventTypes.Count == 0 ? "alle" : string.Join(", ", w.EventTypes))),
            (new TableColumn("Letzte Zustellung", HideOnPhone: true), w => Ui.Text(w.LastDeliveryDate is null ? "noch keine" : $"{Fmt.Moment(w.LastDeliveryDate)} · HTTP {w.LastStatusCode}")),
            (new TableColumn("Status"), w => !w.IsActive ? Ui.Pill("aus", "plain") : w.FailedInRow > 0 ? Ui.Pill($"{w.FailedInRow} Fehler", "warn") : Ui.Pill("aktiv", "ok")),
        ],
        w => [new RowAction("edit", "Bearbeiten", $"/Admin/Webhooks/Edit?id={w.Id}")]);
        Table = Table with { EmptyTitle = "Keine Webhooks", EmptyText = "Lege einen Webhook an, um andere Systeme über Änderungen zu informieren.", EmptyIcon = "webhook" };
    }
}
