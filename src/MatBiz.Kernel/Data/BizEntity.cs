namespace MatBiz.Kernel.Data;

/// <summary>State of a record that can be deleted "softly": the row stays, the application no longer sees it. Stored as <c>smallint</c>.</summary>
public enum UpdateState : short
{
    Deleted = 0,
    Created = 1,
    Updated = 2,
}

/// <summary>What happened to a record, as the change log (<c>kernel.ChangeLog</c>) writes it: <c>created</c>, <c>updated</c>, <c>deleted</c>.</summary>
public enum ChangeKind
{
    Created = 1,
    Updated = 2,
    Deleted = 3,
}

/// <summary>
/// Every table of MatBiz (ARCHITECTURE 5.1): a bigint <see cref="Id"/> inside the database, the <see cref="AppId"/> outside it, the
/// <see cref="Revision"/> and the four audit columns. <see cref="BizDbContext"/> fills all of them on save; nobody sets them by hand.
/// A table without a company (the companies themselves, accounts) derives from this; everything else from <see cref="CompanyEntity"/>.
/// </summary>
public abstract class BizEntity
{
    /// <summary>The key inside the database; never leaves the server.</summary>
    public long Id { get; set; }

    /// <summary>The id outside the database (pages, API, events, change log): made on insert (a version 7 uuid) when empty, then fixed.</summary>
    public Guid AppId { get; set; }

    /// <summary>1 on insert, +1 on every change and on the delete; the concurrency token of the row.</summary>
    public long Revision { get; set; }

    /// <summary>When the record was created (UTC).</summary>
    public DateTime CreateDate { get; set; }

    /// <summary>The person who created it; null for the system.</summary>
    public long? CreateUserId { get; set; }

    /// <summary>When the record last changed (UTC).</summary>
    public DateTime UpdateDate { get; set; }

    /// <summary>The person who last changed it; null for the system.</summary>
    public long? UpdateUserId { get; set; }

    /// <summary>
    /// The company the change log files a change of this record under: none for a record without a company. A record that is a company
    /// itself (K-02) names its own id. Not a column.
    /// </summary>
    protected internal virtual long? ChangeLogCompanyId => null;
}

/// <summary>A record that belongs to one company: <see cref="BizDbContext"/> fills <see cref="CompanyId"/> on insert, hides the rows of other companies and never changes them.</summary>
public interface ICompanyOwned
{
    /// <summary>The company of the record.</summary>
    long CompanyId { get; set; }
}

/// <summary>A record with <see cref="UpdateState"/>: a delete through the context only sets the state; the query filter <c>SoftDelete</c> hides deleted rows.</summary>
public interface ISoftDeletable
{
    /// <summary>The state of the record.</summary>
    UpdateState UpdateState { get; set; }
}

/// <summary>The usual business record: owned by a company, soft-deletable, audited, in the change log.</summary>
public abstract class CompanyEntity : BizEntity, ICompanyOwned, ISoftDeletable
{
    /// <summary>The company of the record.</summary>
    public long CompanyId { get; set; }

    /// <summary>The state of the record.</summary>
    public UpdateState UpdateState { get; set; } = UpdateState.Created;

    protected internal override long? ChangeLogCompanyId => CompanyId;
}

/// <summary>A record whose changes go to no audit log (the log itself, sessions, deliveries): it would only be noise or a loop.</summary>
public interface INotAudited;

/// <summary>A record whose changes go to no change log: clients never sync it (notifications, sessions, deliveries).</summary>
public interface INotInChangeLog;

/// <summary>A row of a log of the kernel (<c>kernel.AuditLog</c>): a context adds it, but refuses to change or delete it.</summary>
internal interface IAppendOnly;

/// <summary>
/// A property whose value never reaches the audit log (a secret, a hash, a large text, a health datum). A row written before the property was
/// marked never shows it either.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class NoAuditAttribute : Attribute;

/// <summary>
/// A property whose values stand in the audit log, but show only to an actor with <see cref="Right"/> (the purchase price of an item): the
/// history of the record and the log leave the field out for everyone else.
/// </summary>
/// <param name="right">The right that reads the property itself (<c>items.purchase_prices</c>).</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AuditRightAttribute(string right) : Attribute
{
    /// <summary>The right that reads the property.</summary>
    public string Right { get; } = right;
}

/// <summary>
/// The name of a kind of record outside the database, when it is not the default (schema, a dot, the class name with a small first letter:
/// <c>sample.note</c>). The same name stands in the change log, in attachments, in the search and in events.
/// </summary>
/// <param name="name">The name, <c>&lt;schema&gt;.&lt;name&gt;</c>.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class RecordTypeAttribute(string name) : Attribute
{
    /// <summary>The name.</summary>
    public string Name { get; } = name;
}
