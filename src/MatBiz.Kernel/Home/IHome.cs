using MatBiz.Contracts.Home;

namespace MatBiz.Kernel.Home;

/// <summary>
/// "Heute" for the one who acts (<c>IBizHost.Actor</c>, K-18): the greeting, the date, the due points, and the tiles of the modules that are on
/// in the company and whose right the person has, in the layout of the company, each loaded for the period. The page "Heute", the API
/// (<c>GET home</c>) and later the phone read the same.
/// </summary>
public interface IHome
{
    /// <summary>
    /// "Heute" for <paramref name="period"/>; null takes the period the person chose last (<c>month</c> when there is none). A period given is
    /// remembered for the person. A tile that fails or takes longer than two seconds is logged and shown as "could not be loaded"; without a
    /// company there are no tiles and no points.
    /// </summary>
    Task<HomeDto> LoadAsync(HomePeriod? period = null, CancellationToken ct = default);
}

/// <summary>
/// The layout of "Heute" of the actor's company (<c>kernel.HomeTile</c>): order and selection of the tiles, set by a person with
/// <c>kernel.settings.manage</c> or by an industry (section <c>home</c>). Without lines the tiles follow <see cref="ITile.Order"/>; tiles
/// without a line come after those with one.
/// </summary>
public interface IHomeLayout
{
    /// <summary>The lines of the company, by their place.</summary>
    /// <exception cref="Contracts.BizException"><c>no_company</c>.</exception>
    Task<IReadOnlyList<HomeTileSetting>> GetAsync(CancellationToken ct = default);

    /// <summary>Replaces the lines of the company with <paramref name="tiles"/> (an empty list: back to the order of the tiles).</summary>
    /// <exception cref="Contracts.BizException"><c>no_company</c>, <c>forbidden</c>, <c>invalid</c> (an empty or too long id, an id twice).</exception>
    Task SetAsync(IReadOnlyList<HomeTileSetting> tiles, CancellationToken ct = default);
}
