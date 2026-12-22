using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json.Nodes;
using MatBiz.Contracts.Backup;
using MatBiz.Host.Backup;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatBiz.Tests.Backup;

/// <summary>What the tests of the backup share: acting as an administrator, targets and plans, backups as bytes, the database by SQL.</summary>
internal static class BackupKit
{
    /// <summary>A folder outside every data folder, for a local target.</summary>
    public static string NewFolder() => Path.Combine(Path.GetTempPath(), "mbz-bk-" + Guid.NewGuid().ToString("N")[..8]);

    /// <summary>Runs <paramref name="action"/> as an administrator of the installation.</summary>
    public static Task<T> AdminAsync<T>(this BizFactory app, Func<IServiceProvider, Task<T>> action) => app.AsAsync(TestActors.Administrator(), action);

    public static Task<BackupTargetDto> LocalTargetAsync(this BizFactory app, string folder, string name = "Ordner") =>
        app.AdminAsync(sp => sp.GetRequiredService<IBackupTargets>().SaveAsync(null, new BackupTargetInput { Name = name, Kind = BackupTargetKind.Local, Path = folder }, null));

    public static Task<BackupPlanDto> PlanAsync(this BizFactory app, BackupTargetDto target, BackupPlanInput? input = null) =>
        app.AdminAsync(sp => sp.GetRequiredService<IBackupPlans>().SaveAsync(null, (input ?? new BackupPlanInput { Name = "Nachts" }) with { TargetId = target.Id }, null));

    public static Task<BackupRunDto> RunAsync(this BizFactory app, BackupPlanDto plan) =>
        app.AdminAsync(sp => sp.GetRequiredService<IBackups>().RunNowAsync(plan.Id));

    /// <summary>A backup to download, as bytes.</summary>
    public static Task<byte[]> DownloadAsync(this BizFactory app, BackupScope scope = BackupScope.DatabaseAndFiles, string? passphrase = null) =>
        app.AdminAsync(async sp =>
        {
            await using var download = await sp.GetRequiredService<IBackups>().CreateDownloadAsync(scope, passphrase);
            using var memory = new MemoryStream();
            await download.Content.CopyToAsync(memory);
            return memory.ToArray();
        });

    public static Task<StagedBackupDto> StageAsync(this BizFactory app, byte[] backup, string? passphrase = null) =>
        app.AdminAsync(sp => sp.GetRequiredService<IBackups>().StageAsync(new MemoryStream(backup), passphrase));

    /// <summary>Stages and restores <paramref name="backup"/>.</summary>
    public static async Task<RestoreResultDto> RestoreAsync(this BizFactory app, byte[] backup, string? passphrase = null, RestoreOptions? options = null)
    {
        var staged = await app.StageAsync(backup, passphrase);
        return await app.AdminAsync(sp => sp.GetRequiredService<IBackups>().RestoreAsync(staged.Token, options ?? new RestoreOptions()));
    }

    /// <summary>The manifest of a plain backup.</summary>
    public static JsonObject Manifest(byte[] backup)
    {
        using var zip = new ZipArchive(new MemoryStream(backup), ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("manifest.json")!.Open());
        return (JsonObject)JsonNode.Parse(reader.ReadToEnd())!;
    }

    /// <summary>The backup with its manifest changed by <paramref name="change"/>.</summary>
    public static byte[] WithManifest(byte[] backup, Action<JsonObject> change)
    {
        var manifest = Manifest(backup);
        change(manifest);
        using var memory = new MemoryStream();
        memory.Write(backup);
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry("manifest.json")!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open());
            writer.Write(manifest.ToJsonString());
        }

        return memory.ToArray();
    }

    public static async Task<object?> ScalarAsync(this BizFactory app, string sql)
    {
        await using var connection = new NpgsqlConnection(app.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    public static async Task<long> CountAsync(this BizFactory app, string sql) => Convert.ToInt64(await app.ScalarAsync(sql), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>How many companies of this name there are.</summary>
    public static Task<long> CompaniesAsync(this BizFactory app, string name) =>
        app.CountAsync($"SELECT count(*) FROM kernel.\"Company\" WHERE \"Name\" = '{name.Replace("'", "''", StringComparison.Ordinal)}'");

    /// <summary>The tables of every schema that is not PostgreSQL's (schema, table).</summary>
    public static async Task<List<(string Schema, string Table)>> TablesAsync(this BizFactory app)
    {
        await using var connection = new NpgsqlConnection(app.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT table_schema, table_name FROM information_schema.tables WHERE table_type = 'BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema') AND table_schema NOT LIKE 'pg\\_%'",
            connection);
        await using var reader = await command.ExecuteReaderAsync();
        var tables = new List<(string, string)>();
        while (await reader.ReadAsync())
        {
            tables.Add((reader.GetString(0), reader.GetString(1)));
        }

        return tables;
    }

    /// <summary>The rows of every table, each as its text.</summary>
    public static async Task<List<string>> EveryRowAsync(this BizFactory app)
    {
        var rows = new List<string>();
        await using var connection = new NpgsqlConnection(app.Database.ConnectionString);
        await connection.OpenAsync();
        foreach (var (schema, table) in await app.TablesAsync())
        {
            await using var command = new NpgsqlCommand($"SELECT t::text FROM \"{schema}\".\"{table}\" t", connection);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                rows.Add($"{schema}.{table}: {reader.GetString(0)}");
            }
        }

        return rows;
    }
}

/// <summary>Every line any logger of the app wrote, with its exception.</summary>
public sealed class CapturedLog : ILoggerProvider
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(CapturedLog log, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            log.Lines.Enqueue($"{category} {logLevel}: {formatter(state, exception)} {exception}");
    }
}
