using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatBiz.Kernel.Audit;

/// <summary>A line for <c>kernel.AuditLog</c> before it is written.</summary>
internal sealed record AuditLine(
    long? CompanyId,
    string Source,
    string Action,
    RecordRef? Record,
    RecordRef? Root,
    string? Summary,
    IReadOnlyList<AuditChange> Changes);

/// <summary>Writes lines of <c>kernel.AuditLog</c> with raw SQL: no module needs the kernel's context for it (like the change log of K-01).</summary>
internal static class AuditWriter
{
    private const int Batch = 500;

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    /// <summary>Inserts <paramref name="lines"/> as <paramref name="actor"/> at <paramref name="now"/> on <paramref name="connection"/> in <paramref name="transaction"/>.</summary>
    public static async Task WriteAsync(
        DbConnection connection,
        DbTransaction? transaction,
        string schemaPrefix,
        IReadOnlyList<AuditLine> lines,
        BizActor actor,
        DateTime now,
        CancellationToken ct)
    {
        var table = "\"" + (schemaPrefix + BizDbContext.KernelSchema).Replace("\"", "\"\"", StringComparison.Ordinal) + "\".\"AuditLog\"";
        var actorName = Cut(actor.DisplayName is { Length: > 0 } name ? name : null, AuditLog.ActorNameLength);
        var correlation = Cut(actor.CorrelationId is { Length: > 0 } id ? id : null, AuditLog.CorrelationLength);
        foreach (var batch in lines.Chunk(Batch))
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            var sql = new StringBuilder("INSERT INTO ").Append(table).Append(
                " (\"OccurredDate\", \"CompanyId\", \"ActorId\", \"ActorName\", \"Source\", \"Action\", \"RecordType\", \"RecordId\", \"RootType\", \"RootId\", \"Summary\", \"Changes\", \"CorrelationId\") VALUES ");
            for (var i = 0; i < batch.Length; i++)
            {
                var line = batch[i];
                var root = line.Root ?? line.Record;
                sql.Append(i == 0 ? "(" : ", (")
                    .Append(Parameter(command, "d", i, now, null)).Append(", ")
                    .Append(Parameter(command, "c", i, line.CompanyId, DbType.Int64)).Append(", ")
                    .Append(Parameter(command, "a", i, actor.PersonId, DbType.Int64)).Append(", ")
                    .Append(Parameter(command, "n", i, actorName, DbType.String)).Append(", ")
                    .Append(Parameter(command, "s", i, Cut(line.Source, AuditLog.SourceLength), DbType.String)).Append(", ")
                    .Append(Parameter(command, "x", i, Cut(line.Action, AuditLog.ActionLength), DbType.String)).Append(", ")
                    .Append(Parameter(command, "t", i, Cut(line.Record?.Type, AuditLog.TypeLength), DbType.String)).Append(", ")
                    .Append(Parameter(command, "r", i, line.Record?.Id, DbType.Guid)).Append(", ")
                    .Append(Parameter(command, "u", i, Cut(root?.Type, AuditLog.TypeLength), DbType.String)).Append(", ")
                    .Append(Parameter(command, "o", i, root?.Id, DbType.Guid)).Append(", ")
                    .Append(Parameter(command, "m", i, Cut(line.Summary, AuditLog.SummaryLength), DbType.String)).Append(", ")
                    .Append(JsonParameter(command, i, line.Changes)).Append(", ")
                    .Append(Parameter(command, "k", i, correlation, DbType.String)).Append(')');
            }

            command.CommandText = sql.ToString();
            await command.ExecuteNonQueryAsync(ct);
        }
    }

    /// <summary>The changes as stored: <c>[{"field": …, "old": …, "new": …}]</c>.</summary>
    public static string? Serialize(IReadOnlyList<AuditChange> changes) =>
        changes.Count == 0 ? null : JsonSerializer.Serialize(changes.Select(c => new StoredChange(c.Field, c.Old, c.New)), Json);

    /// <summary>The changes as read back; none for an empty or broken value.</summary>
    public static IReadOnlyList<AuditChange> Deserialize(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return [];
        }

        try
        {
            return [.. (JsonSerializer.Deserialize<List<StoredChange>>(json, Json) ?? []).Select(c => new AuditChange(c.Field, c.Old, c.New))];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string JsonParameter(DbCommand command, int index, IReadOnlyList<AuditChange> changes)
    {
        var name = "j" + index.ToString(CultureInfo.InvariantCulture);
        var value = Serialize(changes);
        if (command is NpgsqlCommand npgsql)
        {
            npgsql.Parameters.Add(new NpgsqlParameter(name, NpgsqlTypes.NpgsqlDbType.Jsonb) { Value = (object?)value ?? DBNull.Value });
            return "@" + name;
        }

        return Parameter(command, "j", index, value, DbType.String) + "::jsonb";
    }

    private static string Parameter(DbCommand command, string prefix, int index, object? value, DbType? type)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = prefix + index.ToString(CultureInfo.InvariantCulture);
        parameter.Value = value ?? DBNull.Value;
        if (type is { } dbType)
        {
            parameter.DbType = dbType;
        }

        command.Parameters.Add(parameter);
        return "@" + parameter.ParameterName;
    }

    private static string? Cut(string? value, int length) => value is { } v && v.Length > length ? v[..length] : value;

    private sealed record StoredChange(
        [property: JsonPropertyName("field")] string Field,
        [property: JsonPropertyName("old")] string? Old,
        [property: JsonPropertyName("new")] string? New);
}

/// <summary>The kernel's audit sink: writes the records of a save to <c>kernel.AuditLog</c> in the transaction of the save.</summary>
internal sealed class AuditLogSink(IBizHost host, BizDataOptions data) : IAuditSink
{
    public Task WriteAsync(DbConnection connection, DbTransaction transaction, string source, IReadOnlyList<AuditRecord> records, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(records);
        var actor = host.Actor;
        var lines = records
            .Select(r => new AuditLine(r.CompanyId, source, r.Action, new RecordRef(r.EntityType, r.RecordId), r.Root, null, r.Changes))
            .ToList();
        return AuditWriter.WriteAsync(connection, transaction, data.SchemaPrefix, lines, actor, host.Clock.GetUtcNow().UtcDateTime, ct);
    }
}

/// <summary>
/// The audit log for what is no change of data (<see cref="IAuditLog"/>): a connection of its own, and a failure only goes to the log, it never
/// fails the caller.
/// </summary>
internal sealed partial class AuditLogWriter(IBizHost host, BizDataOptions data, ILogger<AuditLogWriter> logger) : IAuditLog
{
    public async Task WriteAsync(string action, RecordRef? record = null, string? summary = null, CancellationToken ct = default)
    {
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(action);
            var actor = host.Actor;
            // the module of the record (sales.invoice → sales), else the kernel
            var dot = record?.Type.IndexOf('.', StringComparison.Ordinal) ?? -1;
            var source = dot > 0 ? record!.Type[..dot] : BizDbContext.KernelSchema;
            var line = new AuditLine(actor.CompanyId, source, action, record, record, summary, []);
            await using var connection = new NpgsqlConnection(host.ConnectionString);
            await connection.OpenAsync(ct);
            await AuditWriter.WriteAsync(connection, null, data.SchemaPrefix, [line], actor, host.Clock.GetUtcNow().UtcDateTime, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // what happened stays done; a lost line of the log must not turn it into an error for the person
            LogFailed(logger, ex, action);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Writing the audit entry {Action} failed")]
    private static partial void LogFailed(ILogger logger, Exception exception, string action);
}
