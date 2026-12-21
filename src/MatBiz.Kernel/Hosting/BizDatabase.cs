using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatBiz.Kernel.Hosting;

/// <summary>
/// What the host does with PostgreSQL before the modules touch it: wait for it, create the database when it is missing (after
/// <c>DatabaseInitializer.EnsureDatabaseAsync</c> of generation 2), and ask whether it answers. The release compose file therefore needs no
/// setup script: one app, one database, two volumes.
/// </summary>
public static class BizDatabase
{
    /// <summary>How long the start waits for PostgreSQL when nobody says otherwise.</summary>
    public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(90);

    /// <summary>Waits for PostgreSQL (at most <paramref name="wait"/>) and creates the database of <paramref name="options"/> when it is missing.</summary>
    /// <exception cref="InvalidOperationException">PostgreSQL did not answer in time.</exception>
    public static async Task EnsureDatabaseAsync(DatabaseOptions options, ILogger logger, TimeSpan? wait = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        var target = options.Database;
        var deadline = DateTime.UtcNow + (wait ?? DefaultWait);
        Exception? last = null;

        while (DateTime.UtcNow < deadline)
        {
            try
            {
                await using var connection = new NpgsqlConnection(options.ConnectionString("postgres"));
                await connection.OpenAsync(ct);
                await using var exists = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection);
                exists.Parameters.AddWithValue("name", target);
                if (await exists.ExecuteScalarAsync(ct) is null)
                {
                    logger.LogInformation("Creating the database {Database}.", target);
                    await using var create = new NpgsqlCommand($"CREATE DATABASE \"{target.Replace("\"", "\"\"", StringComparison.Ordinal)}\"", connection);
                    await create.ExecuteNonQueryAsync(ct);
                }

                return;
            }
            catch (Exception ex) when (ex is NpgsqlException or System.Net.Sockets.SocketException or TimeoutException)
            {
                last = ex;
                logger.LogInformation("Waiting for PostgreSQL ({Message}) ...", ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }

        throw new InvalidOperationException("PostgreSQL did not become available.", last);
    }

    /// <summary>Whether the database of <paramref name="connectionString"/> answers a query within a few seconds.</summary>
    public static async Task<bool> CanConnectAsync(string connectionString, CancellationToken ct = default)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { Timeout = 3, CommandTimeout = 3 };
        try
        {
            await using var connection = new NpgsqlConnection(builder.ConnectionString);
            await connection.OpenAsync(ct);
            await using var ping = new NpgsqlCommand("SELECT 1", connection);
            await ping.ExecuteScalarAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is NpgsqlException or System.Net.Sockets.SocketException or TimeoutException or InvalidOperationException)
        {
            return false;
        }
    }
}
