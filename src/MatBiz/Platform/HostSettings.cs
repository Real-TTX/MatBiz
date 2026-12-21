using MatBiz.Kernel.Hosting;

namespace MatBiz.Host.Platform;

/// <summary>Where the standalone MatBiz keeps its files and finds its database, read once at the start.</summary>
/// <param name="DataDirectory">The full path of the data folder (<c>MATBIZ_DATA</c>, default <c>/data</c>).</param>
/// <param name="Database">The section <c>Database</c> of the configuration.</param>
public sealed record HostSettings(string DataDirectory, DatabaseOptions Database)
{
    /// <summary>The variable of the data folder.</summary>
    public const string DataVariable = "MATBIZ_DATA";

    /// <summary>The variable of the port.</summary>
    public const string PortVariable = "MATBIZ_PORT";

    /// <summary>The port when <see cref="PortVariable"/> is not set.</summary>
    public const int DefaultPort = 2501;

    /// <summary>The port MatBiz listens on: <c>MATBIZ_PORT</c>, else 2501.</summary>
    public static int Port => int.TryParse(Environment.GetEnvironmentVariable(PortVariable), out var port) && port is > 0 and < 65536 ? port : DefaultPort;

    /// <summary>The full path of <c>MATBIZ_DATA</c> (relative to the working folder), else <c>/data</c>.</summary>
    public static string ResolveDataDirectory() =>
        Path.GetFullPath(Environment.GetEnvironmentVariable(DataVariable) is { Length: > 0 } data ? data : "/data");
}
