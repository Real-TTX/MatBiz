using System.Data;
using System.IO.Compression;
using MatBiz.Web.Configuration;
using Npgsql;

namespace MatBiz.Web.Services.Backup;

/// <summary>A table in a backup: its schema (the module), its columns (the order of the data), how many rows, and where its data is in the archive.</summary>
public sealed record TableInfo(string Schema, string Name, string[] Columns, long Rows, string Entry)
{
    public string Qualified => DatabaseArchive.Quote(Schema) + "." + DatabaseArchive.Quote(Name);

    public string Key => Schema + "." + Name;
}

/// <summary>
/// The database as a set of files in a zip: for every table of every schema (the platform and each module) the raw binary COPY of Postgres (fast, exact,
/// keeps every type), read in one repeatable-read transaction so that all tables are from the same moment. Restoring replaces the content of all tables
/// in one transaction: either everything is back, or nothing changed. No pg_dump is needed in the image, and the format does not depend on the server version.
/// </summary>
public sealed class DatabaseArchive(ConfigStore config)
{
    private const string History = "__EFMigrationsHistory";

    private const string UserSchemas = "t.table_schema NOT IN ('pg_catalog', 'information_schema') AND t.table_schema NOT LIKE 'pg_%'";

    public static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    public async Task<List<TableInfo>> ExportAsync(ZipArchive zip, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(config.ConnectionString());
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var result = new List<TableInfo>();
        foreach (var (schema, name, columns) in await ListTablesAsync(conn, tx, ct))
        {
            var qualified = Quote(schema) + "." + Quote(name);
            var list = string.Join(", ", columns.Select(Quote));
            long rows;
            await using (var count = new NpgsqlCommand($"SELECT count(*) FROM {qualified}", conn, tx))
            {
                rows = (long)(await count.ExecuteScalarAsync(ct))!;
            }

            var order = columns.Contains("Id", StringComparer.Ordinal) ? $" ORDER BY {Quote("Id")}" : string.Empty;
            var entryName = $"database/{schema}/{name}.bin";
            var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            await using (var target = entry.Open())
            await using (var copy = await conn.BeginRawBinaryCopyAsync($"COPY (SELECT {list} FROM {qualified}{order}) TO STDOUT (FORMAT BINARY)", ct))
            {
                await copy.CopyToAsync(target, ct);
            }

            result.Add(new TableInfo(schema, name, columns, rows, entryName));
        }

        await tx.CommitAsync(ct);
        return result;
    }

    /// <summary>The newest migration of every schema, for the check that a backup is not from a newer version than the application.</summary>
    public async Task<Dictionary<string, string>> LatestMigrationsAsync(CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(config.ConnectionString());
        await conn.OpenAsync(ct);
        var schemas = new List<string>();
        await using (var cmd = new NpgsqlCommand($"SELECT t.table_schema FROM information_schema.tables t WHERE t.table_name = '{History}' AND {UserSchemas}", conn))
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                schemas.Add(reader.GetString(0));
            }
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var schema in schemas)
        {
            await using var max = new NpgsqlCommand($"SELECT max(\"MigrationId\") FROM {Quote(schema)}.{Quote(History)}", conn);
            if (await max.ExecuteScalarAsync(ct) is string id)
            {
                result[schema] = id;
            }
        }

        return result;
    }

    /// <summary>Replaces the content of every table with the content of the backup. Throws without changing anything if it does not fit.</summary>
    public async Task RestoreAsync(ZipArchive zip, IReadOnlyList<TableInfo> tables, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(config.ConnectionString());
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var current = (await ListTablesAsync(conn, tx, ct)).ToDictionary(t => t.Schema + "." + t.Name, t => t.Columns, StringComparer.Ordinal);

        foreach (var table in tables)
        {
            if (!current.TryGetValue(table.Key, out var columns))
            {
                continue;
            }

            var missing = table.Columns.Where(c => !columns.Contains(c, StringComparer.Ordinal)).ToList();
            if (missing.Count > 0)
            {
                throw new InvalidOperationException($"In der Sicherung hat die Tabelle {table.Key} die Spalte {missing[0]}, die es in dieser Version nicht mehr gibt.");
            }
        }

        var replica = await TryReplicaRoleAsync(conn, tx, ct);
        var all = current.Keys.Select(k => k.Split('.', 2)).Select(p => Quote(p[0]) + "." + Quote(p[1]));
        await Exec(conn, tx, "TRUNCATE TABLE " + string.Join(", ", all) + " RESTART IDENTITY CASCADE", ct);

        var present = tables.Where(t => current.ContainsKey(t.Key)).ToList();
        var ordered = replica ? present : await InDependencyOrderAsync(conn, tx, present, ct);
        foreach (var table in ordered)
        {
            var entry = zip.GetEntry(table.Entry) ?? throw new InvalidOperationException($"Die Sicherung ist unvollständig: {table.Entry} fehlt.");
            if (table.Rows == 0)
            {
                continue;
            }

            await using var source = entry.Open();
            await using (var copy = await conn.BeginRawBinaryCopyAsync($"COPY {table.Qualified} ({string.Join(", ", table.Columns.Select(Quote))}) FROM STDIN (FORMAT BINARY)", ct))
            {
                await source.CopyToAsync(copy, ct);
            }
        }

        foreach (var table in present.Where(t => t.Columns.Contains("Id")))
        {
            var literal = table.Qualified.Replace("'", "''", StringComparison.Ordinal);
            await Exec(conn, tx,
                $"SELECT setval(pg_get_serial_sequence('{literal}', 'Id'), COALESCE((SELECT max(\"Id\") FROM {table.Qualified}), 1), (SELECT max(\"Id\") IS NOT NULL FROM {table.Qualified})) " +
                $"WHERE pg_get_serial_sequence('{literal}', 'Id') IS NOT NULL", ct);
        }

        await tx.CommitAsync(ct);
    }

    private static async Task<List<(string Schema, string Name, string[] Columns)>> ListTablesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, CancellationToken ct)
    {
        var sql = $"""
            SELECT t.table_schema, t.table_name, c.column_name
            FROM information_schema.tables t
            JOIN information_schema.columns c ON c.table_schema = t.table_schema AND c.table_name = t.table_name
            WHERE {UserSchemas} AND t.table_type = 'BASE TABLE' AND t.table_name <> '{History}'
              AND c.is_generated = 'NEVER'
            ORDER BY t.table_schema, t.table_name, c.ordinal_position
            """;
        var map = new SortedDictionary<(string, string), List<string>>();
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var key = (reader.GetString(0), reader.GetString(1));
            if (!map.TryGetValue(key, out var list))
            {
                map[key] = list = [];
            }

            list.Add(reader.GetString(2));
        }

        return [.. map.Select(p => (p.Key.Item1, p.Key.Item2, p.Value.ToArray()))];
    }

    /// <summary>With the replica role Postgres does not check the foreign keys while loading (needs a privileged user); without it the tables are loaded parents first.</summary>
    private static async Task<bool> TryReplicaRoleAsync(NpgsqlConnection conn, NpgsqlTransaction tx, CancellationToken ct)
    {
        await Exec(conn, tx, "SAVEPOINT mb_replica", ct);
        try
        {
            await Exec(conn, tx, "SET LOCAL session_replication_role = replica", ct);
            await Exec(conn, tx, "RELEASE SAVEPOINT mb_replica", ct);
            return true;
        }
        catch (PostgresException)
        {
            await Exec(conn, tx, "ROLLBACK TO SAVEPOINT mb_replica", ct);
            return false;
        }
    }

    private static async Task<List<TableInfo>> InDependencyOrderAsync(NpgsqlConnection conn, NpgsqlTransaction tx, IReadOnlyList<TableInfo> tables, CancellationToken ct)
    {
        const string sql = """
            SELECT cn.nspname || '.' || child.relname, pn.nspname || '.' || parent.relname
            FROM pg_constraint c
            JOIN pg_class child ON child.oid = c.conrelid
            JOIN pg_namespace cn ON cn.oid = child.relnamespace
            JOIN pg_class parent ON parent.oid = c.confrelid
            JOIN pg_namespace pn ON pn.oid = parent.relnamespace
            WHERE c.contype = 'f' AND c.conrelid <> c.confrelid
            """;
        var parents = tables.ToDictionary(t => t.Key, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        await using (var cmd = new NpgsqlCommand(sql, conn, tx))
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                if (parents.TryGetValue(reader.GetString(0), out var set) && parents.ContainsKey(reader.GetString(1)))
                {
                    set.Add(reader.GetString(1));
                }
            }
        }

        var done = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<TableInfo>();
        var rest = tables.ToList();
        while (rest.Count > 0)
        {
            var ready = rest.Where(t => parents[t.Key].All(done.Contains)).ToList();
            if (ready.Count == 0)
            {
                throw new InvalidOperationException("Die Tabellen verweisen im Kreis aufeinander. Zum Wiederherstellen braucht der Datenbankbenutzer erweiterte Rechte (session_replication_role).");
            }

            foreach (var t in ready)
            {
                ordered.Add(t);
                done.Add(t.Key);
                rest.Remove(t);
            }
        }

        return ordered;
    }

    private static async Task Exec(NpgsqlConnection conn, NpgsqlTransaction tx, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
