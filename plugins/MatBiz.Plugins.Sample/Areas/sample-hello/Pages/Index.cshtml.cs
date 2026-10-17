using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Plugins.Sample.Pages;

/// <summary>The page of the plugin: the greetings, newest first. It uses the layout and the controls of the platform like every module.</summary>
[RequirePermission(HelloModule.ViewPermission)]
public sealed class IndexModel(HelloDbContext db) : PageModelBase
{
    public TableModel Table { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        Head("Begrüßungen", "Jeder neue Kunde bekommt eine – vom Hallo-Plugin.", ("Erweiterungen", null), ("Begrüßungen", null));
        var greetings = await db.Greeting.AsNoTracking().OrderByDescending(g => g.Id).Take(50).ToListAsync();
        Table = TableModel.Of("greeting-table", "Begrüßungen", greetings,
        [
            (new TableColumn("Kunde"), g => Ui.Link(g.CustomerName, $"/crm/Customers/Details?id={g.CustomerId}")),
            (new TableColumn("Begrüßung"), g => Ui.Text(g.Text)),
            (new TableColumn("Wann", HideOnPhone: true), g => Ui.Text(Fmt.Moment(g.CreateDate))),
        ]);
        Table = Table with { EmptyTitle = "Noch niemand begrüßt", EmptyText = "Lege einen Kunden an: Sekunden später steht er hier.", EmptyIcon = "sparkles" };
    }
}
