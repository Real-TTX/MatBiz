using MatBiz.Modules.Crm.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Crm.Pages.Contacts;

/// <summary>Every contact person of every customer of the tenant, for "who was that at …?".</summary>
[RequirePermission(CrmModule.Permissions.Read)]
public sealed class IndexModel(CrmDbContext db, IPlatformContext platform) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(CrmModule.Permissions.Write);

    public async Task OnGetAsync()
    {
        Head("Ansprechpartner", "Die Kontaktpersonen aller Kunden.", ("Vertrieb & Kunden", null), ("Ansprechpartner", null));
        var spec = new ListSpec<Contact>
        {
            Id = "contacts",
            Action = "/crm/Contacts",
            Label = "Ansprechpartner",
            Noun = "Ansprechpartner",
            SearchPlaceholder = "Name, E-Mail oder Kunde …",
            Search = (q, text) =>
            {
                var like = SqlLike.Contains(text);
                return q.Where(c => EF.Functions.ILike(c.LastName, like) || EF.Functions.ILike(c.FirstName, like)
                    || (c.Email != null && EF.Functions.ILike(c.Email, like)) || EF.Functions.ILike(c.Customer!.Name, like));
            },
            Filters =
            [
                new FilterSpec<Contact>("rolle", "Rolle", [new("haupt", "Hauptkontakte")], (q, _) => q.Where(c => c.IsPrimary)),
            ],
            Sorts = new Dictionary<string, (string, Func<IQueryable<Contact>, bool, IOrderedQueryable<Contact>>)>
            {
                ["name"] = ("Nachname", (q, d) => d ? q.OrderByDescending(c => c.LastName).ThenBy(c => c.FirstName) : q.OrderBy(c => c.LastName).ThenBy(c => c.FirstName)),
                ["customer"] = ("Kunde", (q, d) => d ? q.OrderByDescending(c => c.Customer!.Name) : q.OrderBy(c => c.Customer!.Name)),
            },
            DefaultSort = "name",
        };

        var result = await ListBuilder.RunAsync(db.Contact.AsNoTracking().Include(c => c.Customer), Request, spec, HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        Table = TableModel.Of("contact-list", "Ansprechpartner", result.Items,
        [
            (new TableColumn("Name"), c => Ui.NameWithSub(c.FullName, CanWrite ? $"/crm/Contacts/Edit?id={c.Id}" : null, c.Position)),
            (new TableColumn("Kunde"), c => c.Customer is null ? Ui.None : Ui.Link(c.Customer.Name, $"/crm/Customers/Details?id={c.CustomerId}&tab=contacts")),
            (new TableColumn("E-Mail", HideOnPhone: true), c => c.Email is null ? Ui.None : Ui.Link(c.Email, "mailto:" + c.Email)),
            (new TableColumn("Telefon", HideOnPhone: true), c => Ui.TextOrNone(c.Phone)),
            (new TableColumn("Hauptkontakt", HideOnPhone: true), c => c.IsPrimary ? Ui.Pill("ja", "accent") : Ui.None),
        ],
        c => CanWrite ? [new RowAction("edit", "Bearbeiten", $"/crm/Contacts/Edit?id={c.Id}")] : []);
        Table = Table with { EmptyIcon = "user", EmptyText = "Ansprechpartner legst du beim Kunden an." };
    }
}
