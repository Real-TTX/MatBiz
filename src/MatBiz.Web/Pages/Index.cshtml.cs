using MatBiz.Contracts.Home;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatUi.Razor;

namespace MatBiz.Web.Pages;

/// <summary>
/// "Heute" (<c>/</c>, K-18): the greeting with the date and the due points, the switch of the period (<c>?period=week|month|quarter|year</c>;
/// without it the person's last choice, an unknown value is the month), the tiles of the modules in the grid of four and the card "Zu
/// erledigen"; without a tile and a point the empty state. Everything comes from <see cref="IHome"/>, the same the API answers.
/// </summary>
public sealed class IndexModel(IHome home, IBizHost host) : UiPageModel
{
    /// <summary>"Heute" for the one who looks.</summary>
    public HomeDto Home { get; private set; } = null!;

    /// <summary>The empty state links to the page "Module" for one who may switch modules.</summary>
    public bool MayManageModules { get; private set; }

    /// <summary>Whether the one who looks works in a company.</summary>
    public bool HasCompany { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        var raw = Request.Query["period"].ToString();
        HomePeriod? wanted = string.IsNullOrWhiteSpace(raw) ? null : HomePeriods.Parse(raw) ?? HomePeriods.Default;
        Home = await home.LoadAsync(wanted, ct);
        HasCompany = host.Actor.CompanyId is not null;
        MayManageModules = HasCompany && host.Actor.Has(KernelRights.ModulesManage);
    }

    /// <summary>The address of the page for <paramref name="period"/>.</summary>
    public static string HrefOf(HomePeriod period) => "/?period=" + HomePeriods.NameOf(period);
}
