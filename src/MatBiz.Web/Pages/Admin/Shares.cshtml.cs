using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using MatBiz.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Pages.Admin;

/// <summary>The share links of the active tenant (the role "Anonym"): who shared what, until when, how often it was opened; a link can be revoked.</summary>
public sealed class SharesModel(PlatformDbContext db, ShareService shares, UserDirectory users, IPlatformContext platform, TimeProvider clock, IAuditLog audit) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public List<ShareLink> Active { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Head("Freigaben", $"Links ohne Anmeldung (Rolle Anonym) im Mandanten {platform.TenantName}: nur lesen, mit Ablaufdatum, widerrufbar.", ("Administration", null), ("Freigaben", null));
        var now = clock.GetUtcNow().UtcDateTime;
        var types = shares.Types().Select(t => new FilterOption(t.ResourceType, t.Label)).ToList();
        var spec = new ListSpec<ShareLink>
        {
            Id = "shares",
            Action = "/Admin/Shares",
            Label = "Freigaben",
            Noun = "Freigaben",
            SearchPlaceholder = "Titel …",
            Search = (q, text) => q.Where(l => EF.Functions.ILike(l.Title, SqlLike.Contains(text))),
            Filters =
            [
                new FilterSpec<ShareLink>("status", "Status", [new("aktiv", "Aktiv"), new("beendet", "Abgelaufen oder widerrufen")],
                    (q, v) => v == "aktiv" ? q.Where(l => l.RevokedDate == null && l.ExpiresDate > now) : q.Where(l => l.RevokedDate != null || l.ExpiresDate <= now)),
                new FilterSpec<ShareLink>("art", "Art", types, (q, v) => q.Where(l => l.ResourceType == v)),
            ],
            Sorts = new Dictionary<string, (string, Func<IQueryable<ShareLink>, bool, IOrderedQueryable<ShareLink>>)>
            {
                ["created"] = ("Erstellt", (q, d) => d ? q.OrderByDescending(l => l.CreateDate) : q.OrderBy(l => l.CreateDate)),
                ["expires"] = ("Läuft ab", (q, d) => d ? q.OrderByDescending(l => l.ExpiresDate) : q.OrderBy(l => l.ExpiresDate)),
                ["views"] = ("Aufrufe", (q, d) => d ? q.OrderByDescending(l => l.ViewCount) : q.OrderBy(l => l.ViewCount)),
            },
            DefaultSort = "created",
            DefaultDescending = true,
        };

        var result = await ListBuilder.RunAsync(db.ShareLink.AsNoTracking(), Request, spec, HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        var names = await users.NamesAsync(result.Items.Where(l => l.CreateUserId is not null).Select(l => l.CreateUserId!.Value));
        var labels = shares.Types().ToDictionary(t => t.ResourceType, t => t.Label);
        Table = TableModel.Of("share-table", "Freigaben", result.Items,
        [
            (new TableColumn("Titel"), l => Ui.NameWithSub(l.Title, null, labels.GetValueOrDefault(l.ResourceType, l.ResourceType) + (l.PasswordHash is null ? "" : " · mit Passwort"))),
            (new TableColumn("Erstellt von", HideOnPhone: true), l => Ui.Person(l.CreateUserId is { } id ? names.GetValueOrDefault(id) : null)),
            (new TableColumn("Läuft ab", HideOnPhone: true), l => Ui.Text(Fmt.Date(l.ExpiresDate))),
            (new TableColumn("Aufrufe", Numeric: true), l => Ui.Text(Fmt.Integer(l.ViewCount))),
            (new TableColumn("Status"), l => l.RevokedDate is not null ? Ui.Pill("widerrufen", "plain") : l.IsActive(now) ? Ui.Pill("aktiv", "ok") : Ui.Pill("abgelaufen", "warn")),
        ]);
        Table = Table with { EmptyTitle = "Keine Freigaben", EmptyText = "Freigaben entstehen an einem Datensatz, z. B. einem Kunden (Teilen).", EmptyIcon = "share" };
        Active = [.. result.Items.Where(l => l.IsActive(now))];
    }

    public string LinkOf(ShareLink link) => shares.LinkOf(link);

    public async Task<IActionResult> OnPostRevokeAsync(long id)
    {
        await shares.RevokeAsync(id);
        await audit.WriteAsync("share.revoked", "ShareLink", id);
        Flash("Der Link ist widerrufen.");
        return RedirectToPage();
    }
}
