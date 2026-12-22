using System.Text.Json;

namespace MatBiz.Contracts.Filing;

// The module "Dokumente" (id documents, V-13): files that belong to no single record (contracts, policies, certificates, letters), with their
// versions. Its types are called "filed documents" and live apart from MatBiz.Contracts.Documents, which is the document core (quotes, orders,
// invoices; V-04): two DocumentDto in one API would clash in the contract.

/// <summary>A filed document as pages and the API see it, with its versions (newest first).</summary>
/// <param name="Id">The id of the document (its <c>AppId</c>).</param>
/// <param name="Title">The title.</param>
/// <param name="Kind">The key of its kind in the value list <c>documents.kind</c> (<c>contract</c>, <c>certificate</c> …).</param>
/// <param name="KindLabel">The name of the kind in the company's list.</param>
/// <param name="Description">The description; null for none.</param>
/// <param name="Tags">The tags.</param>
/// <param name="CurrentVersion">The number of the current version (1, 2, …).</param>
/// <param name="FileName">The file name of the current version.</param>
/// <param name="ContentType">The content type of the current version, made out from its bytes.</param>
/// <param name="Size">The size of the current version in bytes.</param>
/// <param name="Revision">The revision: give it back when changing or deleting, a newer one in the meantime is a conflict.</param>
public sealed record FiledDocumentDto(
    Guid Id,
    string Title,
    string Kind,
    string KindLabel,
    string? Description,
    IReadOnlyList<string> Tags,
    int CurrentVersion,
    string FileName,
    string ContentType,
    long Size,
    long Revision)
{
    /// <summary>When the document was uploaded (UTC).</summary>
    public DateTime Created { get; init; }

    /// <summary>When the document last changed (UTC): a new version changes it too.</summary>
    public DateTime Updated { get; init; }

    /// <summary>The custom fields of the kind <c>documents.document</c> (<c>{"key": value}</c>); null without values.</summary>
    public JsonElement? CustomFields { get; init; }

    /// <summary>The versions, newest first.</summary>
    public IReadOnlyList<FiledDocumentVersionDto> Versions { get; init; } = [];
}

/// <summary>A filed document in a list: what the table shows.</summary>
/// <param name="Id">The id of the document.</param>
/// <param name="Title">The title.</param>
/// <param name="Kind">The key of its kind.</param>
/// <param name="KindLabel">The name of its kind.</param>
/// <param name="FileName">The file name of the current version.</param>
/// <param name="ContentType">The content type of the current version.</param>
/// <param name="Size">The size of the current version in bytes.</param>
/// <param name="CurrentVersion">The number of the current version.</param>
/// <param name="Tags">The tags.</param>
/// <param name="Revision">The revision.</param>
public sealed record FiledDocumentListItemDto(
    Guid Id,
    string Title,
    string Kind,
    string KindLabel,
    string FileName,
    string ContentType,
    long Size,
    int CurrentVersion,
    IReadOnlyList<string> Tags,
    long Revision)
{
    /// <summary>When the document was uploaded (UTC).</summary>
    public DateTime Created { get; init; }

    /// <summary>When the document last changed (UTC).</summary>
    public DateTime Updated { get; init; }
}

/// <summary>One version of a filed document: one uploaded file. The file itself lies in the file store of the kernel (K-15).</summary>
/// <param name="Number">The number of the version (1, 2, …).</param>
/// <param name="FileName">The file name, cleaned.</param>
/// <param name="ContentType">The content type, made out from the bytes.</param>
/// <param name="Size">The size in bytes.</param>
/// <param name="Sha256">The SHA-256 of the content, lower case hex: proves the file is unchanged.</param>
/// <param name="Comment">What is new in this version; null for nothing.</param>
/// <param name="Created">When it was uploaded (UTC).</param>
/// <param name="CreatedBy">The name of the person who uploaded it, as it was then; null for the system.</param>
public sealed record FiledDocumentVersionDto(
    int Number,
    string FileName,
    string ContentType,
    long Size,
    string Sha256,
    string? Comment,
    DateTime Created,
    string? CreatedBy);

/// <summary>What describes a filed document (the file comes separately): to upload one, to change one, and the revision to delete one.</summary>
public sealed record FiledDocumentInput
{
    /// <summary>The id a client chose for a new document (a uuid); null lets the server choose. Ignored when changing.</summary>
    public Guid? Id { get; init; }

    /// <summary>The title, at most 200 characters; when uploading, empty means the file name without its ending.</summary>
    public string? Title { get; init; }

    /// <summary>The key of the kind (value list <c>documents.kind</c>); empty means <c>other</c>.</summary>
    public string? Kind { get; init; }

    /// <summary>The description.</summary>
    public string? Description { get; init; }

    /// <summary>The tags (at most 20, each at most 60 characters; doubles count once).</summary>
    public IReadOnlyList<string>? Tags { get; init; }

    /// <summary>The custom fields (<c>{"key": value}</c>); a field that is left out keeps its value.</summary>
    public JsonElement? CustomFields { get; init; }

    /// <summary>The revision the client saw (<c>PUT</c> and <c>DELETE</c>).</summary>
    public long? Revision { get; init; }
}

/// <summary>The payload of the events of a filed document (version 1): what it is, never its content or where its file lies.</summary>
/// <param name="Id">The id of the document.</param>
/// <param name="Title">Its title.</param>
/// <param name="Kind">The key of its kind.</param>
/// <param name="FileName">The file name of the current version.</param>
/// <param name="ContentType">The content type of the current version.</param>
/// <param name="Size">The size of the current version in bytes.</param>
/// <param name="Version">The number of the current version.</param>
public sealed record FiledDocumentEvent(Guid Id, string Title, string Kind, string FileName, string ContentType, long Size, int Version);
