namespace MatBiz.Kernel.Hosting;

/// <summary>How the one who acts reaches MatBiz.</summary>
public enum BizChannel
{
    /// <summary>A page in a browser.</summary>
    Browser = 0,

    /// <summary>A device (the desktop client, an app) through the client API.</summary>
    Device = 1,

    /// <summary>An API key of another system.</summary>
    Key = 2,

    /// <summary>MatBiz itself: background work, start-up, migrations.</summary>
    System = 3,
}

/// <summary>
/// Who acts: MatBiz's own picture of the person (or the system) behind a call, made by the host at its edge. The business layer only ever
/// sees this, never a request, a cookie or a <c>HttpContext</c> (ARCHITECTURE section 3).
/// </summary>
/// <param name="PersonId">The id of the person; null for nobody and for the system.</param>
/// <param name="DisplayName">The name of the person (empty for nobody).</param>
/// <param name="CompanyId">The company the call works in; null before one is chosen.</param>
/// <param name="Rights">The rights of the person in that company (<c>module.right</c>).</param>
/// <param name="IsAdmin">An administrator: has every right.</param>
/// <param name="Language">The language of the interface: <c>de</c> or <c>en</c>.</param>
/// <param name="TimeZone">The IANA zone the person sees times in. What a company counts by the day goes by the company's (<see cref="Companies.ICompanyClock"/>).</param>
/// <param name="Channel">How the call came in.</param>
/// <param name="CorrelationId">The id that ties the log lines, events and audit entries of one call together.</param>
public sealed record BizActor(
    long? PersonId,
    string DisplayName,
    long? CompanyId,
    IReadOnlySet<string> Rights,
    bool IsAdmin,
    string Language,
    string TimeZone,
    BizChannel Channel,
    string CorrelationId)
{
    /// <summary>The language when nobody says otherwise.</summary>
    public const string DefaultLanguage = "de";

    /// <summary>The time zone when nobody says otherwise.</summary>
    public const string DefaultTimeZone = "Europe/Berlin";

    private static readonly IReadOnlySet<string> NoRights = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Nobody: no person, no company, no rights (a browser before the sign-in).</summary>
    public static BizActor Nobody { get; } = new(null, string.Empty, null, NoRights, false, DefaultLanguage, DefaultTimeZone, BizChannel.Browser, string.Empty);

    /// <summary>MatBiz itself, working in one company (background work): an administrator without a person.</summary>
    /// <param name="companyId">The company the work is done in; null for work across the installation.</param>
    public static BizActor System(long? companyId) =>
        new(null, "System", companyId, NoRights, true, DefaultLanguage, DefaultTimeZone, BizChannel.System, Guid.NewGuid().ToString("N"));

    /// <summary>Whether the actor may do what <paramref name="right"/> names: always for an administrator, else when it is in <see cref="Rights"/>.</summary>
    public bool Has(string right) => IsAdmin || Rights.Contains(right);

    /// <summary>Stops a service when the actor may not do what <paramref name="right"/> names (K-04): the one check of every writing service.</summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>.</exception>
    public void Demand(string right)
    {
        if (!Has(right))
        {
            throw new Contracts.BizException(ForbiddenCode, "kernel.Error.Forbidden");
        }
    }

    /// <summary>The code of <see cref="Demand"/>'s answer.</summary>
    public const string ForbiddenCode = "forbidden";
}

/// <summary>
/// The seam between MatBiz and the one who hosts it: the standalone MatBiz (<c>src/MatBiz</c>, <c>StandaloneBizHost</c>) and later MatCloud
/// implement it once, as a scoped service. Services take <see cref="IBizHost"/>, never <c>IHttpContextAccessor</c>.
/// </summary>
public interface IBizHost
{
    /// <summary>Who acts in this call: the person of the request, the actor of <see cref="RunAs"/>, or <see cref="BizActor.Nobody"/>.</summary>
    BizActor Actor { get; }

    /// <summary>The host's clock.</summary>
    TimeProvider Clock { get; }

    /// <summary>The connection to the host's PostgreSQL.</summary>
    string ConnectionString { get; }

    /// <summary>The folder MatBiz keeps its files in (<c>MATBIZ_DATA</c>, <c>/data</c> in the container).</summary>
    string DataDirectory { get; }

    /// <summary>The address MatBiz's pages live under: <c>/</c> in the standalone MatBiz.</summary>
    string BasePath { get; }

    /// <summary>The layout of the host that MatBiz's pages are drawn in.</summary>
    string Layout { get; }

    /// <summary>
    /// The host's layout for a page somebody without an account reads (V-11, a shared document): no menu, no installable app, nothing of the person who is signed in.
    /// The page says its language in <c>ViewData["Language"]</c>.
    /// </summary>
    string PublicLayout => "_LayoutPublic";

    /// <summary>Acts as <paramref name="actor"/> until the result is disposed (background work, tests); scopes nest.</summary>
    IDisposable RunAs(BizActor actor);
}
