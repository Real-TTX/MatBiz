namespace MatBiz.Contracts;

/// <summary>
/// A record changed since the caller read it: the caller named another revision than the one stored, or someone else saved first. It carries
/// the revision that is stored now (<see cref="CurrentRevision"/>), so a page can show the current state and a client can read again; the API
/// answers <c>409</c> with code <see cref="ConflictCode"/>. Background work counts on it and reads again instead of overwriting.
/// </summary>
public sealed class BizConflictException : BizException
{
    /// <summary>The code of a conflict.</summary>
    public const string ConflictCode = "conflict";

    /// <summary>The key of its text in the catalogue.</summary>
    public const string ConflictTextKey = "kernel.Error.Conflict";

    /// <summary>The record changed since the caller read it.</summary>
    /// <param name="currentRevision">The revision stored now; null when the record is gone.</param>
    public BizConflictException(long? currentRevision)
        : base(ConflictCode, ConflictTextKey)
    {
        CurrentRevision = currentRevision;
    }

    /// <summary>The revision stored now; null when the record is gone.</summary>
    public long? CurrentRevision { get; }
}
