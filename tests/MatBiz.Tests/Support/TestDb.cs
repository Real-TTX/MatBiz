using System.Globalization;
using Npgsql;

namespace MatBiz.Tests.Support;

/// <summary>
/// A database of its own for a test, on the PostgreSQL of <c>MATBIZ_TEST_DB</c> (a connection string such as
/// <c>Host=ve-docker-2;Port=15432;Username=postgres;Password=…</c>; never Docker Desktop on the development PC). The database is called
/// <c>mbz_&lt;random&gt;</c> and is dropped with <c>DROP DATABASE … WITH (FORCE)</c> when the test disposes it.
/// </summary>
public sealed class TestDb : IAsyncDisposable
{
    /// <summary>The variable with the connection string of the test server.</summary>
    public const string Variable = "MATBIZ_TEST_DB";

    private TestDb(NpgsqlConnectionStringBuilder server, string name)
    {
        Server = server;
        Name = name;
    }

    /// <summary>Whether a test server is configured.</summary>
    public static bool Available => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable));

    /// <summary>The name of the database.</summary>
    public string Name { get; }

    /// <summary>The connection to the server (database <c>postgres</c>).</summary>
    public NpgsqlConnectionStringBuilder Server { get; }

    /// <summary>The connection string to this database.</summary>
    public string ConnectionString => new NpgsqlConnectionStringBuilder(Server.ConnectionString) { Database = Name }.ConnectionString;

    /// <summary>The variables that point the app at this database (<c>MATBIZ__Database__*</c>).</summary>
    public IReadOnlyDictionary<string, string?> AppVariables => new Dictionary<string, string?>
    {
        ["MATBIZ__Database__Host"] = Server.Host,
        ["MATBIZ__Database__Port"] = Server.Port.ToString(CultureInfo.InvariantCulture),
        ["MATBIZ__Database__Database"] = Name,
        ["MATBIZ__Database__Username"] = Server.Username,
        ["MATBIZ__Database__Password"] = Server.Password,
        ["MATBIZ__Database__EnsureOnStart"] = "true",
    };

    /// <summary>Creates a new, empty database.</summary>
    public static async Task<TestDb> CreateAsync()
    {
        var db = Reserve();
        await db.ExecuteAsync($"CREATE DATABASE \"{db.Name}\"");
        return db;
    }

    /// <summary>A name for a database that does not exist yet (the app is to create it); dropped all the same at the end.</summary>
    public static TestDb Reserve()
    {
        var value = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"{Variable} is not set: no PostgreSQL to test against.");
        }

        var server = new NpgsqlConnectionStringBuilder(value) { Database = "postgres", Pooling = false };
        return new TestDb(server, "mbz_" + Guid.NewGuid().ToString("N")[..12]);
    }

    /// <summary>Whether the database exists on the server.</summary>
    public async Task<bool> ExistsAsync()
    {
        await using var connection = new NpgsqlConnection(Server.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection);
        command.Parameters.AddWithValue("name", Name);
        return await command.ExecuteScalarAsync() is not null;
    }

    public async ValueTask DisposeAsync()
    {
        // pooled connections of the app would keep the database open: FORCE ends them
        NpgsqlConnection.ClearAllPools();
        await ExecuteAsync($"DROP DATABASE IF EXISTS \"{Name}\" WITH (FORCE)");
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(Server.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
