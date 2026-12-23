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

    /// <summary>"Alle prüfen": every connection that has something to check; the message names the ones with a problem.</summary>
    public async Task<IActionResult> OnPostCheckAsync(CancellationToken ct)
    {
        var problems = (await connections.CheckAllAsync(ct)).Cards.Where(c => c.State == ConnectionState.Problem).Select(c => Text.T(c.TitleKey)).ToList();
        if (problems.Count > 0)
        {
            FlashError(Text.T("connections.CheckedProblems", string.Join(", ", problems)));
        }
        else
        {
            Flash(Text.T("connections.CheckedAll"));
        }

        return Redirect("/Settings/Connections");
    }

    /// <summary>"Prüfen" on a card (C-10): that connection alone; what went wrong stands on the card and in the message.</summary>
    public async Task<IActionResult> OnPostCheckOneAsync(string? id, CancellationToken ct)
    {
        if (await connections.CheckAsync(id, ct) is not { } card)
        {
            return NotFound();
        }

        if (card.State == ConnectionState.Problem)
        {
            FlashError(card.Hint ?? card.StateText);
        }
        else
        {
            Flash(Text.T("connections.CheckedOne", Text.T(card.TitleKey)));
        }

        return Redirect("/Settings/Connections");
    }
}
