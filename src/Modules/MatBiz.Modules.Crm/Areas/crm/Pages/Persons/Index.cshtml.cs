using MatBiz.Modules.Crm.Data;
using MatBiz.Modules.Crm.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Crm.Pages.Persons;

/// <summary>Every person of the tenant with the companies it works for.</summary>
[RequirePermission(CrmModule.Permissions.Read)]
public sealed class IndexModel(PersonService persons, IPlatformContext platform) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(CrmModule.Permissions.Write);

    public async Task OnGetAsync()
    {
        Head("Personen", "Ansprechpartner und Kontakte – eine Person kann für mehrere Firmen arbeiten.", ("Vertrieb & Kunden", null), ("Personen", null));
        var spec = new ListSpec<Person>
        {
            Id = "persons",
            Action = "/crm/Persons",
            Label = "Personen",
            Noun = "Personen",
            SearchPlaceholder = "Name, E-Mail oder Firma …",
            Search = (q, text) =>
            {
                var like = SqlLike.Contains(text);
                return q.Where(p => EF.Functions.ILike(p.LastName, like) || EF.Functions.ILike(p.FirstName, like) || (p.Email != null && EF.Functions.ILike(p.Email, like))
                    || p.Links.Any(l => EF.Functions.ILike(l.Customer!.Name, like)) || (p.CustomText != null && EF.Functions.ILike(p.CustomText, like)));
            },
            Filters =
            [
                new FilterSpec<Person>("firma", "Firma", [new("mit", "Mit Firma"), new("ohne", "Ohne Firma"), new("haupt", "Hauptkontakt einer Firma")],
                    (q, v) => v switch
                    {
                        "ohne" => q.Where(p => !p.Links.Any()),
                        "haupt" => q.Where(p => p.Links.Any(l => l.IsPrimary)),
                        _ => q.Where(p => p.Links.Any()),
                    }),
            ],
            Sorts = new Dictionary<string, (string, Func<IQueryable<Person>, bool, IOrderedQueryable<Person>>)>
            {
                ["name"] = ("Nachname", (q, d) => d ? q.OrderByDescending(p => p.LastName).ThenBy(p => p.FirstName) : q.OrderBy(p => p.LastName).ThenBy(p => p.FirstName)),
                ["new"] = ("Neueste", (q, d) => d ? q.OrderBy(p => p.Id) : q.OrderByDescending(p => p.Id)),
            },
            DefaultSort = "name",
        };

        var result = await ListBuilder.RunAsync(persons.Query().Include(p => p.Links).ThenInclude(l => l.Customer), Request, spec, HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        Table = TableModel.Of("person-list", "Personen", result.Items,
        [
            (new TableColumn("Name"), p => Ui.NameWithSub(p.FullName, $"/crm/Persons/Details?id={p.Id}", p.Links.FirstOrDefault(l => l.IsPrimary)?.Position ?? p.Links.FirstOrDefault()?.Position)),
            (new TableColumn("Firmen"), p => p.Links.Count == 0 ? Ui.None
                : Ui.Text(string.Join(", ", p.Links.Where(l => l.Customer is not null).Select(l => l.Customer!.Name + (l.IsPrimary ? " (Hauptkontakt)" : ""))))),
            (new TableColumn("E-Mail", HideOnPhone: true), p => p.Email is null ? Ui.None : Ui.Link(p.Email, "mailto:" + p.Email)),
            (new TableColumn("Telefon", HideOnPhone: true), p => Ui.TextOrNone(p.Phone ?? p.Mobile)),
        ],
        p => CanWrite
            ? [new RowAction("eye", "Öffnen", $"/crm/Persons/Details?id={p.Id}"), new RowAction("edit", "Bearbeiten", $"/crm/Persons/Edit?id={p.Id}")]
            : [new RowAction("eye", "Öffnen", $"/crm/Persons/Details?id={p.Id}")]);
        Table = Table with { EmptyIcon = "user", EmptyText = "Noch keine Personen." };
    }
}
