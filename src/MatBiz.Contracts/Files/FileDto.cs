using MatBiz.Contracts.Records;

namespace MatBiz.Contracts.Files;

/// <summary>A stored file of the company (the bytes stay on the server; this is what is known about them).</summary>
/// <param name="Id">The id of the file outside the database.</param>
/// <param name="FileName">The name, cleaned: no folders, no characters that do not belong into a file name.</param>
/// <param name="ContentType">The content type made out from the bytes (never the one a browser sent).</param>
/// <param name="Size">The size in bytes.</param>
/// <param name="Sha256">The SHA-256 of the content, lower case hex.</param>
/// <param name="CreatedAt">When it was stored (UTC).</param>
/// <param name="CreatedBy">The name of the one who stored it, as it was then; null for the system.</param>
public sealed record FileDto(Guid Id, string FileName, string ContentType, long Size, string Sha256, DateTimeOffset CreatedAt, string? CreatedBy);

/// <summary>A file attached to a record (a contact, an article, a document).</summary>
/// <param name="Id">The id of the attachment (not of the file).</param>
/// <param name="File">The file.</param>
/// <param name="Note">A note on the attachment; null when there is none.</param>
/// <param name="SortOrder">The place in the list of the record.</param>
public sealed record AttachmentDto(Guid Id, FileDto File, string? Note, int SortOrder);

/// <summary>A file on its way in: the name the sender gave it, its length (as far as it is known) and its content, read once from the start.</summary>
/// <param name="FileName">The name the sender gave it (it is cleaned; it never becomes a path).</param>
/// <param name="Length">The length in bytes as the sender says; 0 for an empty file. The store counts again while it writes.</param>
/// <param name="Content">The content.</param>
public sealed record FileUpload(string FileName, long Length, Stream Content);

/// <summary>The content of a stored file for a download: the caller disposes <see cref="Content"/>.</summary>
/// <param name="Content">The bytes, to be read once.</param>
/// <param name="FileName">The cleaned name.</param>
/// <param name="ContentType">The content type made out from the bytes.</param>
public sealed record FileContent(Stream Content, string FileName, string ContentType);

/// <summary>The events of attachments (published in the outbox of the kernel).</summary>
public static class AttachmentEvents
{
    /// <summary>A file was attached to a record (payload <see cref="AttachmentEvent"/>).</summary>
    public const string Added = "kernel.attachment.added";

    /// <summary>An attachment was removed from a record (payload <see cref="AttachmentEvent"/>); the file itself stays.</summary>
    public const string Removed = "kernel.attachment.removed";

    /// <summary>The version of the payload.</summary>
    public const int Version = 1;
}

/// <summary>The payload of the events of an attachment: never the content, never where it is stored.</summary>
/// <param name="Attachment">The id of the attachment.</param>
/// <param name="Record">The record it hangs on.</param>
/// <param name="File">The id of the file.</param>
/// <param name="FileName">The name of the file.</param>
/// <param name="Size">The size of the file in bytes.</param>
public sealed record AttachmentEvent(Guid Attachment, RecordRef Record, Guid File, string FileName, long Size);
