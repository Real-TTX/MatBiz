using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Connections;

/// <summary>
/// The page "Verbindungen" (<c>/Settings/Connections</c>, C-04): the cards of every connection a package registered (<see cref="IConnectionCard"/>) with
/// "3 von 6 verbunden" and "Alle prüfen", below them the Connections area of MatPlatform. Opening it asks nobody outside.
/// </summary>
public sealed class IndexModel(IBizHost host, ConnectionsService connections) : ConnectionPageModel(host)
{
    public ConnectionsOverviewDto Overview { get; private set; } = new([], 0, 0);

    public async Task OnGetAsync(CancellationToken ct) => Overview = await connections.ListAsync(ct);

    /// <summary>"Alle prüfen": every connection that has something to check.</summary>
    public async Task<IActionResult> OnPostCheckAsync(CancellationToken ct)
    {
        await connections.CheckAllAsync(ct);
        Flash(Text.T("connections.CheckedAll"));
        return Redirect("/Settings/Connections");
    }
}
