using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Pages.Admin.ApiKeys;

/// <summary>The API keys of the active tenant: who may call the REST API from outside, with which rights.</summary>
public sealed class IndexModel(PlatformDbContext db, ApiKeyService keys, IPlatformContext platform, TimeProvider clock, IAuditLog audit) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        Head("API-Schlüssel", $"Zugänge zur REST-API (/api/v1) für den Mandanten {platform.TenantName}. Ein Schlüssel hat genau die Rechte, mit denen er erstellt wurde.",
            ("Administration", null), ("API-Schlüssel", null));
        var now = clock.GetUtcNow().UtcDateTime;
        var spec = new ListSpec<ApiKey>
        {
            Id = "apikeys",
            Action = "/Admin/ApiKeys",
            Label = "API-Schlüssel",
            Noun = "Schlüssel",
            SearchPlaceholder = "Name oder Anfang des Schlüssels …",
            Search = (q, text) =>
            {
                var like = SqlLike.Contains(text);
                return q.Where(k => EF.Functions.ILike(k.Name, like) || EF.Functions.ILike(k.Prefix, like));
            },
            Filters =
            [
                new FilterSpec<ApiKey>("status", "Status", [new("aktiv", "Aktiv"), new("widerrufen", "Widerrufen oder abgelaufen")],
                    (q, v) => v == "aktiv" ? q.Where(k => k.RevokedDate == null && (k.ExpiresDate == null || k.ExpiresDate > now)) : q.Where(k => k.RevokedDate != null || k.ExpiresDate <= now)),
            ],
            Sorts = new Dictionary<string, (string, Func<IQueryable<ApiKey>, bool, IOrderedQueryable<ApiKey>>)>
            {
                ["created"] = ("Erstellt", (q, d) => d ? q.OrderByDescending(k => k.CreateDate) : q.OrderBy(k => k.CreateDate)),
                ["name"] = ("Name", (q, d) => d ? q.OrderByDescending(k => k.Name) : q.OrderBy(k => k.Name)),
                ["used"] = ("Zuletzt benutzt", (q, d) => d ? q.OrderByDescending(k => k.LastUsedDate) : q.OrderBy(k => k.LastUsedDate)),
            },
            DefaultSort = "created",
            DefaultDescending = true,
        };

        var result = await ListBuilder.RunAsync(db.ApiKey.AsNoTracking(), Request, spec, HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        Table = TableModel.Of("apikey-table", "API-Schlüssel", result.Items,
        [
            (new TableColumn("Name"), k => Ui.NameWithSub(k.Name, null, k.PluginId is null ? null : "Plugin " + k.PluginId)),
            (new TableColumn("Schlüssel", Mono: true), k => Ui.Text(k.Prefix + "…")),
            (new TableColumn("Rechte", HideOnPhone: true), k => Ui.TextOrNone(string.Join(", ", k.Permissions))),
            (new TableColumn("Läuft ab", HideOnPhone: true), k => Ui.Text(k.ExpiresDate is null ? "nie" : Fmt.Date(k.ExpiresDate))),
            (new TableColumn("Zuletzt benutzt", HideOnPhone: true), k => Ui.Text(k.LastUsedDate is null ? "noch nie" : Fmt.Moment(k.LastUsedDate))),
            (new TableColumn("Status"), k => k.RevokedDate is not null ? Ui.Pill("widerrufen", "plain") : k.IsActive(now) ? Ui.Pill("aktiv", "ok") : Ui.Pill("abgelaufen", "warn")),
        ]);
        Table = Table with { EmptyTitle = "Keine Schlüssel", EmptyText = "Erstelle einen Schlüssel für eine Integration.", EmptyIcon = "plug" };
        Revocable = result.Items.Where(k => k.RevokedDate is null).Select(k => (k.Id, k.Name)).ToList();
    }

    /// <summary>The keys of this page that can still be revoked (a form below the table, so that the row stays a plain table row).</summary>
    public List<(long Id, string Name)> Revocable { get; private set; } = [];

    public async Task<IActionResult> OnPostRevokeAsync(long id)
    {
        await keys.RevokeAsync(id);
        await audit.WriteAsync("apikey.revoked", "ApiKey", id);
        Flash("Der Schlüssel ist widerrufen. Aufrufe damit werden ab sofort abgelehnt.");
        return RedirectToPage();
    }
}
