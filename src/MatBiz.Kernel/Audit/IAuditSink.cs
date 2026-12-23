using System.Data.Common;
using MatBiz.Contracts.Records;

namespace MatBiz.Kernel.Audit;

/// <summary>A change of a record, as a <see cref="Data.BizDbContext"/> hands it to the audit log.</summary>
/// <param name="Action"><c>created</c>, <c>updated</c> or <c>deleted</c>.</param>
/// <param name="EntityType">The kind of record (<c>sample.note</c>).</param>
/// <param name="RecordId">The id of the record (its <c>AppId</c>).</param>
/// <param name="Root">The main record the record belongs to (<see cref="IAuditChild"/>); the record itself when it belongs to none.</param>
/// <param name="Changes">
/// The fields with their old and new values, invariant and cut to 500 characters: every set field when created, the changed ones when updated,
/// none when deleted; never a field with <see cref="Data.NoAuditAttribute"/> and never the columns every table has.
/// </param>
public sealed record AuditRecord(string Action, string EntityType, Guid RecordId, RecordRef Root, IReadOnlyList<AuditChange> Changes)
{
    /// <summary>The company the change belongs to (the record's, or the company itself for a company); null for a record of the whole installation.</summary>
    public long? CompanyId { get; init; }

    /// <summary>The value of <paramref name="field"/> after the change; null when it is not among <see cref="Changes"/> or empty.</summary>
    public string? NewValue(string field) => Changes.FirstOrDefault(c => c.Field == field)?.New;
}

/// <summary>One changed field of an <see cref="AuditRecord"/>.</summary>
/// <param name="Field">The name of the property.</param>
/// <param name="Old">The value before (null when created or when it was empty).</param>
/// <param name="New">The value after (null when it was cleared).</param>
public sealed record AuditChange(string Field, string? Old, string? New);

/// <summary>
/// A record that belongs to another one (the address of a contact, the line of a document): its changes show in the history of
/// <see cref="AuditRoot"/>. A record without it is its own main record.
/// </summary>
public interface IAuditChild
{
    /// <summary>The main record: its kind (<c>contacts.contact</c>) and its <c>AppId</c>.</summary>
    RecordRef AuditRoot { get; }
}

/// <summary>
/// A record that decides for itself which of its fields the audit log names (<see cref="Data.NoAuditAttribute"/> decides for all records of a kind): a
/// delivery note keeps the prices of its order, but its history shows none (W-02).
/// </summary>
public interface IAuditSelective
{
    /// <summary>Whether changes of <paramref name="field"/> (the name of the property) go into the log.</summary>
    bool IsAudited(string field);
}

/// <summary>
/// Where a <see cref="Data.BizDbContext"/> sends what changed: in the transaction of the change, on its connection, so a change that is rolled
/// back leaves no entry. The kernel's one writes <c>kernel.AuditLog</c>.
/// </summary>
public interface IAuditSink
{
    /// <summary>Writes <paramref name="records"/> of <paramref name="source"/> (the schema of the context) on <paramref name="connection"/> inside <paramref name="transaction"/>.</summary>
    Task WriteAsync(DbConnection connection, DbTransaction transaction, string source, IReadOnlyList<AuditRecord> records, CancellationToken ct);
}

/// <summary>The sink of <c>dotnet ef</c>: keeps nothing.</summary>
internal sealed class NoAuditSink : IAuditSink
{
    public static NoAuditSink Instance { get; } = new();

    public Task WriteAsync(DbConnection connection, DbTransaction transaction, string source, IReadOnlyList<AuditRecord> records, CancellationToken ct) =>
        Task.CompletedTask;
}
