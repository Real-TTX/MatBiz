using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;

namespace MatBiz.Tests.Support;

/// <summary>
/// The app in memory with the variables a test gives it: on a <see cref="TestDb"/>, or without a database (the start does not wait for one,
/// and the address answers nobody). A data folder of its own, removed at the end. <c>Program</c> reads the environment while it starts, so
/// the variables are set for the start only and the tests of this assembly run one after the other. F-06 builds the full fixture on this.
/// </summary>
public sealed class TestApp : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _variables;

    /// <param name="db">The database; null for none.</param>
    /// <param name="sample">Whether the sample module is on (<c>Modules:Sample</c>).</param>
    public TestApp(TestDb? db, bool sample)
    {
        _variables = db is null
            ? new Dictionary<string, string?>
            {
                ["MATBIZ__Database__Host"] = "127.0.0.1",
                ["MATBIZ__Database__Port"] = "1",
                ["MATBIZ__Database__EnsureOnStart"] = "false",
            }
            : new Dictionary<string, string?>(db.AppVariables);
        _variables["MATBIZ__Modules__Sample"] = sample ? "true" : "false";
        _variables["MATBIZ_DATA"] = DataDirectory;
    }

    /// <summary>The data folder of this app.</summary>
    public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), "mbz-test-" + Guid.NewGuid().ToString("N")[..8]);

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var before = _variables.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        foreach (var (name, value) in _variables)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        try
        {
            return base.CreateHost(builder);
        }
        finally
        {
            foreach (var (name, value) in before)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        try
        {
            if (Directory.Exists(DataDirectory))
            {
                Directory.Delete(DataDirectory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a temporary folder that stays behind is not worth failing a test
        }
    }
}
