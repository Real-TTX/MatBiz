using Npgsql;

namespace MatBiz.Kernel.Hosting;

/// <summary>
/// The section <c>Database</c> of the configuration (environment: <c>MATBIZ__Database__Host</c> …). The defaults fit the compose files: a
/// service <c>db</c> with database, user and password <c>matbiz</c>.
/// </summary>
public sealed class DatabaseOptions
{
    /// <summary>The name of the section.</summary>
    public const string Section = "Database";

    public string Host { get; set; } = "db";

    public int Port { get; set; } = 5432;

    public string Database { get; set; } = "matbiz";

    public string Username { get; set; } = "matbiz";

    public string Password { get; set; } = "matbiz";

    /// <summary>
    /// Whether the start waits for PostgreSQL and creates the database when it is missing (default). Off only for a start without a
    /// database (tests of what the app answers then).
    /// </summary>
    public bool EnsureOnStart { get; set; } = true;

    /// <summary>The connection string to <see cref="Database"/>, or to <paramref name="database"/> (<c>postgres</c> to create it).</summary>
    public string ConnectionString(string? database = null) => new NpgsqlConnectionStringBuilder
    {
        Host = Host,
        Port = Port,
        Database = database ?? Database,
        Username = Username,
        Password = Password,
        Pooling = true,
        MaxPoolSize = 40,

        // no Kerberos: the container has no libgssapi, and Npgsql would try (and log) it on every connection
        GssEncryptionMode = GssEncryptionMode.Disable,
    }.ConnectionString;
}
