using MatBiz.Contracts.Records;

namespace MatBiz.Kernel.Audit;

/// <summary>
/// The audit log for what is no change of data: a sign-in, an export, the issue of a document, switching a module. Changes of records are
/// written by <see cref="Data.BizDbContext"/> itself. An entry is written as the actor of the call, in its company, on a connection of its
/// own; it never fails the caller (a failure goes to the log).
/// </summary>
public interface IAuditLog
{
    /// <summary>Writes an entry.</summary>
    /// <param name="action">What happened (<c>signin</c>, <c>export</c>, <c>issued</c>), lower case.</param>
    /// <param name="record">The record it is about: its module becomes the source and it shows in the record's history; null for none (the source is <c>kernel</c>).</param>
    /// <param name="summary">A sentence for people (cut to 1000 characters).</param>
    /// <param name="ct">The cancellation.</param>
    Task WriteAsync(string action, RecordRef? record = null, string? summary = null, CancellationToken ct = default);
}
