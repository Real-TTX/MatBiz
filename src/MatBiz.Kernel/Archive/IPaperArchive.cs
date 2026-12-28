using MatBiz.Contracts.Archive;

namespace MatBiz.Kernel.Archive;

/// <summary>What went wrong with a question to MatPaper.</summary>
public enum PaperProblem
{
    /// <summary>Nobody answered in time.</summary>
    Unreachable = 0,

    /// <summary>No valid certificate.</summary>
    Certificate = 1,

    /// <summary>The key is not known there (any more) (401).</summary>
    KeyRefused = 2,

    /// <summary>The key or its person may not do this (403).</summary>
    NotAllowed = 3,

    /// <summary>Too many questions (429).</summary>
    TooMany = 4,

    /// <summary>MatPaper has a problem of its own (5xx).</summary>
    Busy = 5,

    /// <summary>What answers is no MatPaper, or it sends elsewhere: a redirect is never followed.</summary>
    NoPaper = 6,

    /// <summary>MatPaper does not take it as it is (400).</summary>
    Invalid = 7,

    /// <summary>The file is too large, for MatPaper (413) or for MatBiz.</summary>
    TooLarge = 8,

    /// <summary>The document or its file is not there (404).</summary>
    NotThere = 9,

    /// <summary>The list changed while it was read.</summary>
    Moved = 10,

    /// <summary>MatPaper says the document is an XRechnung with its XML, and has no XML to give (404 with the field <c>xml</c>): the file is lost there or its storage is away.</summary>
    XmlMissing = 11,
}

/// <summary>A question to MatPaper that got no usable answer. <see cref="Exception.Message"/> has no words of the other side; they are in <see cref="Words"/>, cleaned.</summary>
public sealed class PaperException : Exception
{
    public PaperException(PaperProblem problem, string? words = null, string? field = null)
        : base("MatPaper: " + problem)
    {
        Problem = problem;
        Words = words;
        Field = field;
    }

    /// <summary>What went wrong.</summary>
    public PaperProblem Problem { get; }

    /// <summary>What MatPaper said about it; null for nothing.</summary>
    public string? Words { get; }

    /// <summary>The field MatPaper named (<c>tag</c>); null for none.</summary>
    public string? Field { get; }

    /// <summary>Whether the same question may work later without anybody changing the file.</summary>
    public bool MayPass => Problem is not (PaperProblem.NotAllowed or PaperProblem.Invalid or PaperProblem.TooLarge);
}

/// <summary>Whose key it is (<c>GET /api/v1/me</c>).</summary>
/// <param name="Person">The name of the person.</param>
/// <param name="KeyName">The name of the key.</param>
/// <param name="CanWrite">Whether the key may write.</param>
/// <param name="IsAdmin">Whether the person is an administrator there: only they make document types.</param>
public sealed record PaperMe(string? Person, string? KeyName, bool CanWrite, bool IsAdmin);

/// <summary>A file on its way to MatPaper (<c>POST /api/v1/documents</c>).</summary>
/// <param name="FileName">Its name.</param>
/// <param name="ContentType">Its type.</param>
/// <param name="Content">Its bytes.</param>
/// <param name="Title">The title.</param>
public sealed record PaperUpload(string FileName, string ContentType, byte[] Content, string Title)
{
    public string? Correspondent { get; init; }

    public string? Type { get; init; }

    public string? Tag { get; init; }

    public long? StorageLocation { get; init; }

    public bool Common { get; init; }
}

/// <summary>What MatPaper did with a file.</summary>
/// <param name="Status"><c>created</c>, <c>duplicate</c>, <c>blocked</c>, <c>nostorage</c>, or <c>failed</c> with <paramref name="Words"/>.</param>
/// <param name="Id">The document; null when it did not take it.</param>
/// <param name="Words">Why it failed, in MatPaper's words, cleaned.</param>
public sealed record PaperUploadResult(string Status, long? Id, string? Words = null)
{
    public const string Created = "created";
    public const string Duplicate = "duplicate";
    public const string Blocked = "blocked";
    public const string NoStorage = "nostorage";
    public const string Failed = "failed";
}

/// <summary>A document of MatPaper.</summary>
/// <param name="Id">Its number there.</param>
/// <param name="Title">Its title.</param>
/// <param name="Modified">When it last changed there (UTC).</param>
public sealed record PaperDocument(long Id, string Title, DateTime Modified)
{
    public string? FileName { get; init; }

    /// <summary>The hash of the file as it came in there: of the XML for an XRechnung, whose file is a picture of it.</summary>
    public string? ContentHash { get; init; }

    /// <summary>Whether the XML of an XRechnung lies beside the file: it is the invoice.</summary>
    public bool HasXml { get; init; }

    /// <summary>Whether MatPaper knows nothing of it yet and is about to read it: a file it found itself that somebody confirmed a moment ago.</summary>
    public bool IsUnread { get; init; }

    public ReceiptFactsDto Facts { get; init; } = new();
}

/// <summary>A file of MatPaper: untrusted, whatever its name says.</summary>
public sealed record PaperFile(string FileName, byte[] Content);

/// <summary>
/// The questions MatBiz asks MatPaper (C-07). Every answer is untrusted; a list is whole or an exception. The implementation is <see cref="PaperClient"/>; every call may
/// throw <see cref="PaperException"/>.
/// </summary>
public interface IPaperArchive
{
    Task<PaperMe> MeAsync(PaperTarget target, CancellationToken ct = default);

    /// <summary>The storage locations the person may use.</summary>
    Task<IReadOnlyList<PaperLocationDto>> LocationsAsync(PaperTarget target, CancellationToken ct = default);

    /// <summary>The names of the document types.</summary>
    Task<IReadOnlyList<string>> TypesAsync(PaperTarget target, CancellationToken ct = default);

    /// <summary>Files a document. MatPaper knows a file by its hash: the same one again is a <see cref="PaperUploadResult.Duplicate"/>.</summary>
    Task<PaperUploadResult> UploadAsync(PaperTarget target, PaperUpload upload, CancellationToken ct = default);

    /// <summary>Every confirmed document with the tag (and of the type), all pages.</summary>
    Task<IReadOnlyList<PaperDocument>> DocumentsAsync(PaperTarget target, string tag, string? type, CancellationToken ct = default);

    /// <summary>The file of a document, or with <paramref name="xml"/> the XML beside it; at most <paramref name="maxBytes"/>.</summary>
    Task<PaperFile> FileAsync(PaperTarget target, long id, bool xml, long maxBytes, CancellationToken ct = default);
}
