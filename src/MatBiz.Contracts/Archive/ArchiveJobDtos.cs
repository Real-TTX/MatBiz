using System.Text.Json.Serialization;

namespace MatBiz.Contracts.Archive;

/// <summary>Which file of a document a job files (C-07).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArchiveArtifact>))]
public enum ArchiveArtifact
{
    /// <summary>The PDF; with ZUGFeRD it carries the XML.</summary>
    Pdf = 0,

    /// <summary>The XML of an XRechnung.</summary>
    Xml = 1,
}

/// <summary>Where a job stands.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArchiveJobStatus>))]
public enum ArchiveJobStatus
{
    /// <summary>Waits for its next attempt.</summary>
    Pending = 0,

    /// <summary>The file is in MatPaper.</summary>
    Done = 1,

    /// <summary>It is not tried any more by itself.</summary>
    Failed = 2,
}

/// <summary>A file of an issued document on its way to MatPaper.</summary>
public sealed record ArchiveJobDto
{
    public required Guid Id { get; init; }

    /// <summary>The document.</summary>
    public required Guid DocumentId { get; init; }

    /// <summary>Its type (<c>invoicing.invoice</c>).</summary>
    public required string DocumentType { get; init; }

    /// <summary>The type in the language of the reader.</summary>
    public required string DocumentTypeName { get; init; }

    public string? Number { get; init; }

    /// <summary>The page of the document inside MatBiz; null when the reader may not open it.</summary>
    public string? Href { get; init; }

    public ArchiveArtifact Artifact { get; init; }

    public ArchiveJobStatus Status { get; init; }

    /// <summary>How often it was tried.</summary>
    public int Attempts { get; init; }

    /// <summary>When it is tried next; null when it is not.</summary>
    public DateTime? NextAttempt { get; init; }

    /// <summary>The number of the document in MatPaper; null while it is not there.</summary>
    public long? RemoteId { get; init; }

    /// <summary>What MatPaper said (<c>created</c>, <c>duplicate</c>); null for nothing.</summary>
    public string? RemoteStatus { get; init; }

    /// <summary>What went wrong last, in the language of the reader; null for nothing.</summary>
    public string? Error { get; init; }

    public DateTime Created { get; init; }

    public DateTime Changed { get; init; }
}

/// <summary>What the events of filing and fetching are called.</summary>
public static class ArchiveEvents
{
    /// <summary>A file of a document lies in MatPaper (payload <see cref="ArchiveFiledEvent"/>).</summary>
    public const string Filed = "kernel.archive.filed";

    /// <summary>A receipt marked in MatPaper was fetched (payload <see cref="ArchiveReceiptEvent"/>).</summary>
    public const string ReceiptReceived = "kernel.archive.receipt.received";

    /// <summary>The version of the payloads.</summary>
    public const int Version = 1;
}

/// <summary>A file of a document lies in MatPaper.</summary>
/// <param name="AppId">The job.</param>
/// <param name="DocumentId">The document.</param>
/// <param name="DocumentType">Its type.</param>
/// <param name="Number">Its number.</param>
/// <param name="Artifact">Which file.</param>
/// <param name="RemoteId">The number in MatPaper; null when it named none.</param>
/// <param name="AlreadyThere">Whether MatPaper had the file already.</param>
public sealed record ArchiveFiledEvent(Guid AppId, Guid DocumentId, string DocumentType, string? Number, ArchiveArtifact Artifact, long? RemoteId, bool AlreadyThere);

/// <summary>A receipt marked in MatPaper was fetched.</summary>
/// <param name="AppId">The receipt.</param>
/// <param name="FileId">Its file in MatBiz.</param>
/// <param name="RemoteId">Its number in MatPaper.</param>
/// <param name="Title">Its title over there.</param>
/// <param name="Facts">What MatPaper knows of it.</param>
public sealed record ArchiveReceiptEvent(Guid AppId, Guid FileId, long RemoteId, string Title, ReceiptFactsDto Facts);
