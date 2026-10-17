using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Labels = MatBiz.Web.Layout.Labels;

namespace MatBiz.Web.Pages.Admin.Users;

/// <summary>Everybody who can sign in: administrators and users, with their tenants.</summary>
public sealed class IndexModel(PlatformDbContext db, IPlatformContext current) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        Head("Benutzer", "Wer sich anmelden kann, mit welcher Rolle, in welchen Mandanten.", ("Administration", null), ("Benutzer", null));
        var tenants = await db.Tenant.AsNoTracking().OrderBy(t => t.Name).Select(t => new FilterOption(t.Id.ToString(), t.Name)).ToListAsync();

        var spec = new ListSpec<User>
        {
            Id = "users",
            Action = "/Admin/Users",
            Label = "Benutzer",
            Noun = "Benutzer",
            SearchPlaceholder = "Name oder E-Mail-Adresse …",
            Search = (q, text) =>
            {
                var like = SqlLike.Contains(text);
                return q.Where(u => EF.Functions.ILike(u.DisplayName, like) || EF.Functions.ILike(u.Email, like));
            },
            Filters =
            [
                new FilterSpec<User>("rolle", "Rolle", ListBuilder.EnumOptions<PlatformRole>(Labels.Of).Where(o => o.Value != nameof(PlatformRole.Anonymous)).ToList(),
                    (q, v) => q.Where(u => u.Role == Enum.Parse<PlatformRole>(v))),
                new FilterSpec<User>("status", "Status", [new("aktiv", "Aktiv"), new("gesperrt", "Gesperrt")], (q, v) => v == "gesperrt" ? q.Where(u => !u.IsActive) : q.Where(u => u.IsActive)),
                new FilterSpec<User>("mandant", "Mandant", tenants, (q, v) => q.Where(u => u.Memberships.Any(m => m.TenantId == long.Parse(v)))),
            ],
            Sorts = new Dictionary<string, (string, Func<IQueryable<User>, bool, IOrderedQueryable<User>>)>
            {
                ["name"] = ("Name", (q, d) => d ? q.OrderByDescending(u => u.DisplayName) : q.OrderBy(u => u.DisplayName)),
                ["email"] = ("E-Mail", (q, d) => d ? q.OrderByDescending(u => u.Email) : q.OrderBy(u => u.Email)),
                ["role"] = ("Rolle", (q, d) => d ? q.OrderByDescending(u => u.Role).ThenBy(u => u.DisplayName) : q.OrderBy(u => u.Role).ThenBy(u => u.DisplayName)),
                ["login"] = ("Letzte Anmeldung", (q, d) => d ? q.OrderByDescending(u => u.LastLoginDate) : q.OrderBy(u => u.LastLoginDate)),
            },
            DefaultSort = "name",
        };

        var result = await ListBuilder.RunAsync(db.User.AsNoTracking().Include(u => u.Totp).Include(u => u.Memberships).ThenInclude(m => m.Tenant), Request, spec, HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        var me = current.UserId;
        Table = TableModel.Of("user-table", "Benutzer", result.Items,
        [
            (new TableColumn("Name"), u => Ui.NameWithSub(u.DisplayName, $"/Admin/Users/Edit?id={u.Id}", u.Id == me ? "das bist du" : null)),
            (new TableColumn("E-Mail", HideOnPhone: true), u => Ui.Text(u.Email)),
            (new TableColumn("Rolle"), u => Ui.Text(Labels.Of(u.Role))),
            (new TableColumn("Mandanten", HideOnPhone: true), u => Ui.TextOrNone(string.Join(", ", u.Memberships.Where(m => m.Tenant != null).Select(m => m.Tenant!.Name).Order()))),
            (new TableColumn("Zweiter Faktor", HideOnPhone: true), u => u.Totp is { IsConfirmed: true } ? Ui.Pill("an", "ok") : Ui.Pill("aus", "plain")),
            (new TableColumn("Letzte Anmeldung", HideOnPhone: true), u => Ui.Text(u.LastLoginDate is null ? "noch nie" : Fmt.Moment(u.LastLoginDate))),
            (new TableColumn("Status"), u => u.IsActive ? Ui.Pill("aktiv", "ok") : Ui.Pill("gesperrt", "error")),
        ],
        u => [new RowAction("edit", "Bearbeiten", $"/Admin/Users/Edit?id={u.Id}")]);
        Table = Table with { EmptyTitle = "Nichts gefunden", EmptyText = "Ändere die Suche oder den Filter.", EmptyIcon = "users" };
    }
}
