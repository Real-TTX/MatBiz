using MatBiz.Contracts.Home;
using MatBiz.Kernel.Home;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// "Heute" in the client API (K-18), relative to the group <c>/api/apps/v1</c> that K-16 mounts: the same <see cref="IHome"/> as the page, so a
/// client (D-04) and later the phone (X-02) get exactly the tiles the web shows, in the same order.
/// </summary>
public static class HomeApi
{
    /// <summary>
    /// Maps <c>GET home?period=week|month|quarter|year</c> → <see cref="HomeDto"/>. Without <c>period</c> the person's last choice (the month
    /// when there is none); an unknown value is the month, as on the page.
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/home", (string? period, IHome home, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            HomePeriod? wanted = string.IsNullOrWhiteSpace(period) ? null : HomePeriods.Parse(period) ?? HomePeriods.Default;
            return Results.Ok(await home.LoadAsync(wanted, ct));
        }));

        return api;
    }
}
