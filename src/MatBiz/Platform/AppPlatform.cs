using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatPlatform;

namespace MatBiz.Host.Platform;

/// <summary>
/// MatBiz as an app of the platform contract (MatDesign docs/PLATFORM.md, contract 2) on the copy of MatPlatform (the folder <c>MatPlatform/</c>): how a
/// consumer such as Mattiverse shows it (<see cref="Describe"/>) and its values. For now a small, fixed description (C-01 builds it from the modules that
/// are on). The state of the database comes from the kernel (<see cref="BizDatabase"/>), never from a DbContext here. The words are in the text catalogue
/// (<c>host.Platform.*</c>).
/// </summary>
public sealed class AppPlatform(IBizHost host) : IMatPlatformState, IMatPlatformHealth
{
    /// <summary>The id of MatBiz in the platform (and the default client id at MatIdentity), as in MatDesign's registry.</summary>
    public const string AppId = "matbiz";

    /// <summary>The accent of MatBiz (owner's decision 9 of the rebuild); <c>wwwroot/css/app.css</c> sets the same for the pages.</summary>
    public const string Accent = "#17b0a7";

    /// <summary>The MatApiDefinition of MatBiz (<c>GET /api</c>); <c>auth</c> and <c>endpoints</c> are set by MatPlatform. Called for each request.</summary>
    public static void Describe(MatPlatformBuilder o)
    {
        ArgumentNullException.ThrowIfNull(o);

        // the texts of the host, also when the definition is built without the app (tests)
        TextCatalog.AddSource(typeof(AppPlatform).Assembly);
        string T(string key) => o.T(Text.In("de", key), Text.In("en", key));

        o.App(AppId, "MatBiz", T("host.Platform.Description"), AppInfo.Version, "/favicon.svg", Accent);

        o.Page("overview", T("host.Platform.Overview"), "dashboard", MatSection.Tiles("version", "database"));
        o.Tile("version", T("host.Platform.Version"), "text", icon: "tag");
        o.Tile("database", T("host.Platform.Database"), "status", icon: "database");

        o.Role("admin", T("host.Platform.Admin"));
    }

    public async Task<IReadOnlyDictionary<string, MatStateValue>> GetStateAsync(MatPlatformCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        var up = await BizDatabase.CanConnectAsync(host.ConnectionString, ct);
        return new Dictionary<string, MatStateValue>
        {
            ["version"] = new(AppInfo.Version),
            ["database"] = up
                ? new MatStateValue("ok", "ok", Text.In(call.Language, "host.Platform.DatabaseUp"))
                : new MatStateValue("error", "error", Text.In(call.Language, "host.Platform.DatabaseDown")),
        };
    }

    public async Task<IReadOnlyList<MatHealthCheck>> CheckHealthAsync(MatPlatformCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        return await BizDatabase.CanConnectAsync(host.ConnectionString, ct)
            ? [new MatHealthCheck("database", "ok")]
            : [new MatHealthCheck("database", "down", Text.In(call.Language, "host.Platform.DatabaseDownMessage"))];
    }
}
