using MatBiz.Kernel.Data;

namespace MatBiz.Reports.Models;

/// <summary>
/// Whether everything the other modules have is among the single values of the company (table <c>reports.ReadMark</c>): one row, opened before everything is read and closed when that is
/// through. Without a row, or while <see cref="DoneDate"/> is empty, something is still to be read: the pages say so and <c>ReadJob</c> reads it.
/// </summary>
internal sealed class ReadMark : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public long CompanyId { get; set; }

    /// <summary>Goes up with every read that begins, and when one that is at work is not enough: only the one that began last closes the mark.</summary>
    public int Round { get; set; }

    /// <summary>When everything was read (UTC); null while it is not.</summary>
    public DateTime? DoneDate { get; set; }
}
