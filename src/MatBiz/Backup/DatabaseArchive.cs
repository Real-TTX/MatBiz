using System.Data;
using System.IO.Compression;
using MatBiz.Contracts.Backup;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Npgsql;

namespace MatBiz.Host.Backup;

/// <summary>What a restore of the database did.</summary>
/// <param name="Tables">The tables that came back.</param>
/// <param name="Rows">Their rows.</param>
/// <param name="Notes">Tables of the backup that this installation does not have.</param>
internal sealed record DatabaseRestore(int Tables, long Rows, IReadOnlyList<string> Notes);

/// <summary>
/// The database as files in a zip (port of generation 2, now for every schema): for every table of every schema that is not PostgreSQL's own (the
/// kernel, the host, every module, also one that is off in every company) the raw binary <c>COPY</c> of PostgreSQL, read in one
/// <c>RepeatableRead</c> transaction so that all tables are from the same moment, the histories of the migrations included. No list of modules:
/// what lies in the database is backed up. With a prefix of the schemas (<see cref="BizDataOptions.SchemaPrefix"/>) only the schemas that
/// carry it belong to MatBiz; the archive names them without it. A restore replaces the content of every table in one transaction (the histories
/// stay as the running version has them): either everything is back, or nothing changed.
/// </summary>
internal sealed class DatabaseArchive(IBizHost host, BizDataOptions data)
{
    /// <summary>The table of the migrations in every schema.</summary>
    public const string History = "__EFMigrationsHistory";

    private const string ChangeLog = "ChangeLog";

    private string Prefix => data.SchemaPrefix ?? string.Empty;

    public static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    /// <summary>Writes every table to <paramref name="zip"/> (<c>db/&lt;schema&gt;.&lt;table&gt;.bin</c>) and returns the tables and the newest migration of every history.</summary>
    public async Task<(List<BackupTableDto> Tables, Dictionary<string, string> Migrations)> ExportAsync(ZipArchive zip, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(host.ConnectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var tables = new List<BackupTableDto>();
        foreach (var (schema, name, columns) in await ListTablesAsync(conn, tx, ct))
        {
            var qualified = Quote(schema) + "." + Quote(name);
            long rows;
            await using (var count = new NpgsqlCommand($"SELECT count(*) FROM {qualified}", conn, tx))
            {
                rows = (long)(await count.ExecuteScalarAsync(ct))!;
            }

            var logical = Logical(schema);
            var order = columns.Contains("Id", StringComparer.Ordinal) ? $" ORDER BY {Quote("Id")}" : string.Empty;
            var entryName = $"db/{logical}.{name}.bin";
            var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            await using (var target = entry.Open())
            await using (var copy = await conn.BeginRawBinaryCopyAsync($"COPY (SELECT {string.Join(", ", columns.Select(Quote))} FROM {qualified}{order}) TO STDOUT (FORMAT BINARY)", ct))
            {
                await copy.CopyToAsync(target, ct);
            }

            tables.Add(new BackupTableDto(logical, name, columns, rows, entryName));
        }

        var migrations = await LatestMigrationsAsync(conn, tx, ct);
        await tx.CommitAsync(ct);
        return (tables, migrations);
    }

    /// <summary>The newest migration of every history of this installation, by schema without the prefix.</summary>
    public async Task<Dictionary<string, string>> LatestMigrationsAsync(CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(host.ConnectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var result = await LatestMigrationsAsync(conn, tx, ct);
        await tx.CommitAsync(ct);
        return result;
    }

    /// <summary>
    /// Replaces the content of every table with the content of <paramref name="zip"/>: all tables are emptied, the tables of the backup are loaded,
    /// the counters of the id columns follow. The histories of the migrations stay. Throws <see cref="InvalidOperationException"/> (with the reason
    /// in words) or <see cref="NpgsqlException"/> without changing anything when the backup does not fit.
    /// </summary>
    public async Task<DatabaseRestore> RestoreAsync(ZipArchive zip, IReadOnlyList<BackupTableDto> tables, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(host.ConnectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var current = (await ListTablesAsync(conn, tx, ct))
            .Where(t => t.Name != History)
            .ToDictionary(t => Logical(t.Schema) + "." + t.Name, t => (t.Schema, t.Name, t.Columns), StringComparer.Ordinal);

        var notes = new List<string>();
        var present = new List<(BackupTableDto Table, string Qualified)>();
        foreach (var table in tables.Where(t => t.Name != History))
        {
            if (!current.TryGetValue(table.Schema + "." + table.Name, out var here))
            {
                notes.Add(Text.T("backup.Restore.TableMissing", table.Schema + "." + table.Name));
                continue;
            }

            var missing = table.Columns.FirstOrDefault(c => !here.Columns.Contains(c, StringComparer.Ordinal));
            if (missing is not null)
            {
                throw new InvalidOperationException(Text.T("backup.Restore.ColumnMissing", table.Schema + "." + table.Name, missing));
            }

            present.Add((table, Quote(here.Schema) + "." + Quote(here.Name)));
        }

        var replica = await TryReplicaRoleAsync(conn, tx, ct);
        if (current.Count > 0)
        {
            await Exec(conn, tx, "TRUNCATE TABLE " + string.Join(", ", current.Values.Select(t => Quote(t.Schema) + "." + Quote(t.Name))) + " RESTART IDENTITY CASCADE", ct);
        }

        var ordered = replica ? present : await InDependencyOrderAsync(conn, tx, present, ct);
        foreach (var (table, qualified) in ordered)
        {
            if (table.Rows == 0)
            {
                continue;
            }

            var entry = zip.GetEntry(table.Entry) ?? throw new InvalidOperationException(Text.T("backup.Restore.EntryMissing", table.Entry));
            await using var source = entry.Open();
            await using var copy = await conn.BeginRawBinaryCopyAsync($"COPY {qualified} ({string.Join(", ", table.Columns.Select(Quote))}) FROM STDIN (FORMAT BINARY)", ct);
            await source.CopyToAsync(copy, ct);
        }

        // the counters of every identity or serial column (Id, the Seq of the change log …) go on after the highest restored value
        foreach (var (_, qualified) in present)
        {
            await FollowSequencesAsync(conn, tx, qualified, ct);
        }

        // the lines of the change log carry the transactions of the server they were written on; here those numbers may still lie ahead, and the
        // stream would hold the lines back (ChangeLogReader). All of them are finished, so they get the oldest number there is
        if (present.Any(p => p.Table is { Schema: BizDbContext.KernelSchema, Name: ChangeLog }))
        {
            await Exec(conn, tx, $"UPDATE {Quote(Prefix + BizDbContext.KernelSchema)}.{Quote(ChangeLog)} SET \"Txid\" = '1'", ct);
        }

        await tx.CommitAsync(ct);
        return new DatabaseRestore(present.Count, present.Sum(t => t.Table.Rows), notes);
    }

    /// <summary>Sets every sequence owned by a column of <paramref name="qualified"/> (identity or serial) to the highest value of its column.</summary>
    private static async Task FollowSequencesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string qualified, CancellationToken ct)
    {
        const string sql = """
            SELECT quote_ident(a.attname), s.oid::regclass::text
            FROM pg_depend d
            JOIN pg_class s ON s.oid = d.objid AND s.relkind = 'S'
            JOIN pg_attribute a ON a.attrelid = d.refobjid AND a.attnum = d.refobjsubid
            WHERE d.classid = 'pg_class'::regclass AND d.refclassid = 'pg_class'::regclass AND d.deptype IN ('a', 'i')
              AND d.refobjid = @table::regclass
            """;
        var sequences = new List<(string Column, string Sequence)>();
        await using (var cmd = new NpgsqlCommand(sql, conn, tx))
        {
            cmd.Parameters.AddWithValue("table", qualified);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                sequences.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        foreach (var (column, sequence) in sequences)
        {
            await using var cmd = new NpgsqlCommand(
                $"SELECT setval(@sequence::regclass, COALESCE((SELECT max({column}) FROM {qualified}), 1), (SELECT max({column}) IS NOT NULL FROM {qualified}))", conn, tx);
            cmd.Parameters.AddWithValue("sequence", sequence);
            await cmd.ExecuteScalarAsync(ct);
        }
    }

    private string Logical(string schema) => schema[Prefix.Length..];

    /// <summary>The schemas that belong to MatBiz: every one that is not PostgreSQL's own, with a prefix only those that carry it.</summary>
    private string SchemaFilter(string column) =>
        $"{column} NOT IN ('pg_catalog', 'information_schema') AND {column} NOT LIKE 'pg\\_%'"
        + (Prefix.Length == 0 ? string.Empty : $" AND starts_with({column}, @prefix)");

    private async Task<List<(string Schema, string Name, string[] Columns)>> ListTablesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, CancellationToken ct)
    {
        var sql = $"""
            SELECT t.table_schema, t.table_name, c.column_name
            FROM information_schema.tables t
            JOIN information_schema.columns c ON c.table_schema = t.table_schema AND c.table_name = t.table_name
            WHERE {SchemaFilter("t.table_schema")} AND t.table_type = 'BASE TABLE' AND c.is_generated = 'NEVER'
            ORDER BY t.table_schema, t.table_name, c.ordinal_position
            """;
        var map = new SortedDictionary<(string, string), List<string>>();
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        AddPrefix(cmd);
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

    private async Task<Dictionary<string, string>> LatestMigrationsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, CancellationToken ct)
    {
        var schemas = new List<string>();
        await using (var cmd = new NpgsqlCommand($"SELECT t.table_schema FROM information_schema.tables t WHERE t.table_name = '{History}' AND {SchemaFilter("t.table_schema")}", conn, tx))
        {
            AddPrefix(cmd);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                schemas.Add(reader.GetString(0));
            }
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var schema in schemas)
        {
            await using var max = new NpgsqlCommand($"SELECT max(\"MigrationId\") FROM {Quote(schema)}.{Quote(History)}", conn, tx);
            if (await max.ExecuteScalarAsync(ct) is string id)
            {
                result[Logical(schema)] = id;
            }
        }

        return result;
    }

    private void AddPrefix(NpgsqlCommand cmd)
    {
        if (Prefix.Length > 0)
        {
            cmd.Parameters.AddWithValue("prefix", Prefix);
        }
    }

    /// <summary>With the replica role PostgreSQL does not check the foreign keys while loading (needs a privileged user); without it the tables are loaded parents first.</summary>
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

    private static async Task<List<(BackupTableDto Table, string Qualified)>> InDependencyOrderAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, IReadOnlyList<(BackupTableDto Table, string Qualified)> tables, CancellationToken ct)
    {
        const string sql = """
            SELECT quote_ident(cn.nspname) || '.' || quote_ident(child.relname), quote_ident(pn.nspname) || '.' || quote_ident(parent.relname)
            FROM pg_constraint c
            JOIN pg_class child ON child.oid = c.conrelid
            JOIN pg_namespace cn ON cn.oid = child.relnamespace
            JOIN pg_class parent ON parent.oid = c.confrelid
            JOIN pg_namespace pn ON pn.oid = parent.relnamespace
            WHERE c.contype = 'f' AND c.conrelid <> c.confrelid
            """;

        // quote_ident leaves simple lower-case names bare: every table is named the same way before they are compared
        var byKey = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (_, qualified) in tables)
        {
            var bare = await IdentAsync(conn, tx, qualified, ct);
            names[qualified] = bare;
            byKey[bare] = new HashSet<string>(StringComparer.Ordinal);
        }

        await using (var cmd = new NpgsqlCommand(sql, conn, tx))
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                if (byKey.TryGetValue(reader.GetString(0), out var set) && byKey.ContainsKey(reader.GetString(1)))
                {
                    set.Add(reader.GetString(1));
                }
            }
        }

        var done = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<(BackupTableDto Table, string Qualified)>();
        var rest = tables.ToList();
        while (rest.Count > 0)
        {
            var ready = rest.Where(t => byKey[names[t.Qualified]].All(done.Contains)).ToList();
            if (ready.Count == 0)
            {
                throw new InvalidOperationException(Text.T("backup.Restore.Circle"));
            }

            foreach (var t in ready)
            {
                ordered.Add(t);
                done.Add(names[t.Qualified]);
                rest.Remove(t);
            }
        }

        return ordered;
    }

    /// <summary>A quoted name as <c>quote_ident</c> writes it (bare when it needs no quotes).</summary>
    private static async Task<string> IdentAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string qualified, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT quote_ident(n.nspname) || '.' || quote_ident(c.relname) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE c.oid = @name::regclass", conn, tx);
        cmd.Parameters.AddWithValue("name", qualified);
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private static async Task Exec(NpgsqlConnection conn, NpgsqlTransaction tx, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
