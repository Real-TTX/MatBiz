using System.Collections.Concurrent;
using MatBiz.Sdk.Security;
using MatBiz.Web.Configuration;
using MatBiz.Web.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBiz.Web.Services;

/// <summary>Absolute addresses for share links and remote plugins: the public address of the configuration, else the address of the request.</summary>
public sealed class PublicUrl(ConfigStore config, IHttpContextAccessor accessor)
{
    public string Absolute(string path)
    {
        var configured = config.Current.Server.PublicUrl;
        var baseUrl = !string.IsNullOrWhiteSpace(configured)
            ? configured.TrimEnd('/')
            : accessor.HttpContext is { } http ? $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}" : "http://localhost:2501";
        return baseUrl + (path.StartsWith('/') ? path : "/" + path);
    }
}

/// <summary>
/// Waits for PostgreSQL and creates the database when it is missing. The schemas (the platform's and each module's) are migrated afterwards by the
/// registry; the stack therefore needs no setup script: the release compose file is one app, one database and two volumes.
/// </summary>
public static class DatabaseInitializer
{
    public static async Task EnsureDatabaseAsync(ConfigStore config, ILogger logger, CancellationToken ct = default)
    {
        var target = config.Current.Database.Database;
        var deadline = DateTime.UtcNow.AddSeconds(90);
        Exception? last = null;

        while (DateTime.UtcNow < deadline)
        {
            try
            {
                await using var connection = new NpgsqlConnection(config.ConnectionString("postgres"));
                await connection.OpenAsync(ct);
                await using var exists = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection);
                exists.Parameters.AddWithValue("name", target);
                if (await exists.ExecuteScalarAsync(ct) is null)
                {
                    logger.LogInformation("Creating the database {Database}.", target);
                    await using var create = new NpgsqlCommand($"CREATE DATABASE \"{target.Replace("\"", "\"\"")}\"", connection);
                    await create.ExecuteNonQueryAsync(ct);
                }

                return;
            }
            catch (Exception ex) when (ex is NpgsqlException or System.Net.Sockets.SocketException or TimeoutException)
            {
                last = ex;
                logger.LogInformation("Waiting for PostgreSQL ({Message}) ...", ex.Message);
                await Task.Delay(2000, ct);
            }
        }

        throw new InvalidOperationException("PostgreSQL did not become available.", last);
    }

    public static async Task MigratePlatformAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await db.Database.MigrateAsync(ct);
    }
}

/// <summary>Whether the first administrator exists: the question is asked on every request until the answer is yes, then never again.</summary>
public sealed class SetupState
{
    private volatile bool _done;

    public async Task<bool> HasAdminAsync(IServiceProvider services)
    {
        if (_done)
        {
            return true;
        }

        var db = services.GetRequiredService<PlatformDbContext>();
        _done = await db.User.AnyAsync(u => u.Role == PlatformRole.Admin);
        return _done;
    }

    public void MarkDone() => _done = true;
}

/// <summary>A log line the system page shows.</summary>
public sealed record LogLine(DateTime Utc, LogLevel Level, string Category, string Message, string? CorrelationId);

/// <summary>
/// Keeps the last warnings and errors in memory for the system page (an administrator sees what went wrong without a shell on the server). The real log
/// goes to the console (JSON in production) as usual; this is only a window on it.
/// </summary>
public sealed class RecentLogs : ILoggerProvider, ISupportExternalScope
{
    private const int Capacity = 200;

    private readonly ConcurrentQueue<LogLine> _lines = new();

    private IExternalScopeProvider? _scopes;

    public IReadOnlyList<LogLine> Lines => [.. _lines.Reverse()];

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public void Dispose()
    {
    }

    private void Add(LogLine line)
    {
        _lines.Enqueue(line);
        while (_lines.Count > Capacity && _lines.TryDequeue(out _))
        {
        }
    }

    private sealed class Logger(RecentLogs owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => owner._scopes?.Push(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            string? correlation = null;
            owner._scopes?.ForEachScope((scope, _) =>
            {
                if (scope is IEnumerable<KeyValuePair<string, object>> pairs)
                {
                    foreach (var pair in pairs.Where(p => p.Key == "CorrelationId"))
                    {
                        correlation = pair.Value?.ToString();
                    }
                }
            }, (object?)null);

            var message = formatter(state, exception) + (exception is null ? string.Empty : " — " + exception.GetType().Name + ": " + exception.Message);
            owner.Add(new LogLine(DateTime.UtcNow, logLevel, category, message.Length > 2000 ? message[..2000] : message, correlation));
        }
    }
}

/// <summary>What the database says about itself: server version and size.</summary>
public sealed record DatabaseInfo(string? Version, long Bytes);

/// <summary>What the system page shows about the database.</summary>
public sealed class SystemService(PlatformDbContext db)
{
    public async Task<DatabaseInfo> GetDatabaseAsync(CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        await connection.OpenAsync(ct);
        try
        {
            await using var version = connection.CreateCommand();
            version.CommandText = "SELECT version()";
            var text = System.Text.RegularExpressions.Regex.Match((string?)await version.ExecuteScalarAsync(ct) ?? "", @"^PostgreSQL [\d.]+").Value;
            await using var size = connection.CreateCommand();
            size.CommandText = "SELECT pg_database_size(current_database())";
            return new DatabaseInfo(text, Convert.ToInt64(await size.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture));
        }
        finally
        {
            await connection.CloseAsync();
        }
    }
}
