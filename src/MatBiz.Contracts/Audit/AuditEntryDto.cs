using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;

namespace MatBiz.Contracts.Audit;

/// <summary>One entry of the audit log: who did what to which record, when.</summary>
/// <param name="Id">The position in the log.</param>
/// <param name="OccurredUtc">When it happened (UTC).</param>
/// <param name="ActorName">The name of the person (or device, or the system) as it was then; null when nobody was signed in.</param>
/// <param name="Source">The module (<c>sample</c>) or <c>kernel</c>.</param>
/// <param name="Action"><c>created</c>, <c>updated</c>, <c>deleted</c>, or a name like <c>issued</c>, <c>signin</c>, <c>export</c>.</param>
/// <param name="Record">The record it is about; null for an entry about no record (a sign-in).</param>
/// <param name="Root">The main record the history of which shows the entry (the contact of an address); equal to <paramref name="Record"/> when it has none.</param>
/// <param name="Summary">A sentence for people; null for a change of data.</param>
/// <param name="Changes">The changed fields: every set field when created, the changed ones when updated, none when deleted.</param>
/// <param name="CorrelationId">The id that ties the entries, events and log lines of one call together; null when there was none.</param>
public sealed record AuditEntryDto(
    long Id,
    DateTimeOffset OccurredUtc,
    string? ActorName,
    string Source,
    string Action,
    RecordRef? Record,
    RecordRef? Root,
    string? Summary,
    IReadOnlyList<AuditChangeDto> Changes,
    string? CorrelationId);

/// <summary>One changed field of an entry.</summary>
/// <param name="Field">The name of the property (<c>Title</c>).</param>
/// <param name="Label">The name for people, from the text catalogue (<c>&lt;module&gt;.fields.&lt;kind&gt;.&lt;property&gt;</c>), else <paramref name="Field"/>.</param>
/// <param name="Old">The value before (invariant, at most 500 characters); null when created or when it was empty.</param>
/// <param name="New">The value after; null when it was cleared.</param>
public sealed record AuditChangeDto(string Field, string Label, string? Old, string? New);

/// <summary>What the audit log of the company is searched for; every part is optional.</summary>
/// <param name="Search">A part of the person, the action, the kind of record or the summary, a correlation id, or the id of a record.</param>
/// <param name="Source">Only entries of this module (<c>sample</c>, <c>kernel</c>).</param>
/// <param name="Kind">Only <c>created</c>, <c>updated</c>, <c>deleted</c>, or <see cref="OtherKind"/> for every other action.</param>
/// <param name="FromUtc">Only entries at or after this time.</param>
/// <param name="ToUtc">Only entries before this time.</param>
/// <param name="Page">Which page, newest entries first.</param>
public sealed record AuditQuery(
    string? Search = null,
    string? Source = null,
    string? Kind = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    PageQuery? Page = null)
{
    /// <summary>The <see cref="Kind"/> of every action that is no change of data (sign-in, export, issued …).</summary>
    public const string OtherKind = "other";
}
