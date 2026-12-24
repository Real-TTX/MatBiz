using MatBiz.Kernel.Data;

namespace MatBiz.Reports.Models;

/// <summary>
/// A stored view (table <c>reports.View</c>): a figure, its rows, the period and how it is drawn. It belongs to the person who made it; shared it is there
/// for the whole company. It is the state of a page like a saved view of a list: no audit log, no change log.
/// </summary>
internal sealed class View : CompanyEntity, INotAudited, INotInChangeLog
{
    public const int NameLength = 100;

    public string Name { get; set; } = string.Empty;

    /// <summary>The person who made it.</summary>
    public long OwnerAccountId { get; set; }

    public bool Shared { get; set; }

    public int Position { get; set; }

    /// <summary>The <c>ViewDefinition</c> as JSON, <c>jsonb</c>.</summary>
    public string Definition { get; set; } = "{}";
}
