using MatBiz.Sdk.Ui;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Pages.Admin.Tenants;

/// <summary>The tenants of the installation: organisations with data of their own.</summary>
public sealed class IndexModel(PlatformDbContext db) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        Head("Mandanten", "Organisationen mit eigenen Daten. Jeder Datensatz eines Moduls gehört genau einem Mandanten.", ("Administration", null), ("Mandanten", null));
        var spec = new ListSpec<Tenant>
        {
            Id = "tenants",
            Action = "/Admin/Tenants",
            Label = "Mandanten",
            Noun = "Mandanten",
            SearchPlaceholder = "Name oder Kürzel …",
            Search = (q, text) =>
            {
                var like = SqlLike.Contains(text);
                return q.Where(t => EF.Functions.ILike(t.Name, like) || EF.Functions.ILike(t.Slug, like));
            },
            Filters =
            [
                new FilterSpec<Tenant>("status", "Status", [new("aktiv", "Aktiv"), new("inaktiv", "Inaktiv")], (q, v) => v == "inaktiv" ? q.Where(t => !t.IsActive) : q.Where(t => t.IsActive)),
            ],
            Sorts = new Dictionary<string, (string, Func<IQueryable<Tenant>, bool, IOrderedQueryable<Tenant>>)>
            {
                ["name"] = ("Name", (q, d) => d ? q.OrderByDescending(t => t.Name) : q.OrderBy(t => t.Name)),
                ["created"] = ("Angelegt", (q, d) => d ? q.OrderByDescending(t => t.CreateDate) : q.OrderBy(t => t.CreateDate)),
                ["members"] = ("Mitglieder", (q, d) => d ? q.OrderByDescending(t => t.Members.Count) : q.OrderBy(t => t.Members.Count)),
            },
            DefaultSort = "name",
        };

        var result = await ListBuilder.RunAsync(db.Tenant.AsNoTracking().Include(t => t.Members), Request, spec, HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        Table = TableModel.Of("tenant-table", "Mandanten", result.Items,
        [
            (new TableColumn("Name"), t => Ui.NameWithSub(t.Name, $"/Admin/Tenants/Edit?id={t.Id}", t.Description)),
            (new TableColumn("Kürzel", Mono: true), t => Ui.Text(t.Slug)),
            (new TableColumn("Mitglieder", Numeric: true), t => Ui.Text(Fmt.Integer(t.Members.Count))),
            (new TableColumn("Angelegt", HideOnPhone: true), t => Ui.Text(Fmt.Date(t.CreateDate))),
            (new TableColumn("Status"), t => t.IsActive ? Ui.Pill("aktiv", "ok") : Ui.Pill("inaktiv", "plain")),
        ],
        t => [new RowAction("edit", "Bearbeiten", $"/Admin/Tenants/Edit?id={t.Id}")]);
        Table = Table with { EmptyIcon = "building" };
    }
}
