using MatBiz.Kernel.Data;

namespace MatBiz.Sample.Models;

/// <summary>A note of the sample module (table <c>sample.Note</c>, record type <c>sample.note</c>). Internal like every entity: pages and the API see <c>SampleNoteDto</c>.</summary>
internal sealed class Note : CompanyEntity
{
    /// <summary>The longest title.</summary>
    public const int TitleLength = 200;

    public string Title { get; set; } = string.Empty;

    /// <summary>The text: a large text stays out of the audit log.</summary>
    [NoAudit]
    public string Body { get; set; } = string.Empty;
}
