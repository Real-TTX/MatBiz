using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;

namespace MatBiz.Documents.Models;

/// <summary>
/// A filed document of a company (table <c>documents.Document</c>, record type <c>documents.document</c>): what it is (title, kind, tags,
/// description, custom fields) and the facts of its current file; every upload of a new file is a <see cref="DocumentVersion"/> of its own.
/// </summary>
internal sealed class Document : CompanyEntity, IHasCustomValues
{
    /// <summary>The longest title.</summary>
    public const int TitleLength = 200;

    /// <summary>The longest key of a kind.</summary>
    public const int KindLength = 60;

    /// <summary>The longest description.</summary>
    public const int DescriptionLength = 4000;

    /// <summary>The longest file name.</summary>
    public const int FileNameLength = 255;

    /// <summary>The longest content type.</summary>
    public const int ContentTypeLength = 150;

    /// <summary>The most tags of a document.</summary>
    public const int MaxTags = 20;

    /// <summary>The longest tag.</summary>
    public const int TagLength = 60;

    public string Title { get; set; } = string.Empty;

    /// <summary>The key of the kind in the value list <c>documents.kind</c>.</summary>
    public string KindKey { get; set; } = DocumentKinds.Other;

    public string? Description { get; set; }

    public List<string> Tags { get; set; } = [];

    public string? CustomValues { get; set; }

    /// <summary>The number of the current version (1, 2, …).</summary>
    public int CurrentVersion { get; set; }

    /// <summary>The file name of the current version (for lists and the search).</summary>
    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = "application/octet-stream";

    /// <summary>The size of the current version in bytes.</summary>
    public long Size { get; set; }

    public List<DocumentVersion> Versions { get; set; } = [];
}

/// <summary>
/// One file of a document (table <c>documents.DocumentVersion</c>). The bytes lie in the kernel's file store under <see cref="FileId"/>
/// (K-15), never under a name a person chose. Its changes show in the history of its document; clients get it with the document (no change
/// log line of its own).
/// </summary>
internal sealed class DocumentVersion : CompanyEntity, IAuditChild, INotInChangeLog
{
    /// <summary>The longest comment.</summary>
    public const int CommentLength = 300;

    /// <summary>The longest name of the person who uploaded it.</summary>
    public const int CreatedByLength = 200;

    public long DocumentId { get; set; }

    public Document Document { get; set; } = null!;

    public int Number { get; set; }

    /// <summary>The id of the stored file of the kernel (<c>IFiles</c>).</summary>
    public Guid FileId { get; set; }

    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = "application/octet-stream";

    public long Size { get; set; }

    /// <summary>SHA-256 of the content (lower case hex): proves the file is unchanged and finds an upload of the same file again.</summary>
    public string Sha256 { get; set; } = string.Empty;

    public string? Comment { get; set; }

    /// <summary>The name of the person who uploaded it, as it was then; null for the system.</summary>
    public string? CreatedByName { get; set; }

    public RecordRef AuditRoot => new(DocumentKinds.RecordType, Document.AppId);
}

/// <summary>The names the module's data shares with its business layer.</summary>
internal static class DocumentKinds
{
    /// <summary>The kind of record of a document.</summary>
    public const string RecordType = "documents.document";

    /// <summary>The kind "other": what a document is when nobody says.</summary>
    public const string Other = "other";
}
