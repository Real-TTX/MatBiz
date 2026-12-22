using System.Data.Common;

namespace MatBiz.Kernel.Audit;

/// <summary>A change of a record, as a <see cref="Data.BizDbContext"/> hands it to the audit log.</summary>
/// <param name="Action"><c>created</c>, <c>updated</c> or <c>deleted</c>.</param>
/// <param name="EntityType">The kind of record (<c>sample.note</c>).</param>
/// <param name="RecordId">The id of the record (its <c>AppId</c>).</param>
/// <param name="Changes">
/// The fields and their new values, invariant and cut to 500 characters: every set field when created, the changed ones when updated, none
/// when deleted; never a field with <see cref="Data.NoAuditAttribute"/> and never the columns every table has.
/// </param>
public sealed record AuditRecord(string Action, string EntityType, Guid RecordId, IReadOnlyDictionary<string, string?> Changes);

/// <summary>
/// Where a <see cref="Data.BizDbContext"/> sends what changed: in the transaction of the change, on its connection, so a change that is rolled
/// back leaves no entry. The kernel registers one that keeps nothing; K-14 brings the audit log.
/// </summary>
public interface IAuditSink
{
    /// <summary>Writes <paramref name="records"/> of <paramref name="source"/> (the schema of the context) on <paramref name="connection"/> inside <paramref name="transaction"/>.</summary>
    Task WriteAsync(DbConnection connection, DbTransaction transaction, string source, IReadOnlyList<AuditRecord> records, CancellationToken ct);
}

/// <summary>The sink until K-14: keeps nothing.</summary>
internal sealed class NoAuditSink : IAuditSink
{
    public static NoAuditSink Instance { get; } = new();

    public Task WriteAsync(DbConnection connection, DbTransaction transaction, string source, IReadOnlyList<AuditRecord> records, CancellationToken ct) =>
        Task.CompletedTask;
}
