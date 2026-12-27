using MatBiz.Contracts.Connections;

namespace MatBiz.Contracts.Archive;

/// <summary>A storage location of MatPaper to choose from.</summary>
/// <param name="Id">Its id over there.</param>
/// <param name="Name">Its name.</param>
public sealed record PaperLocationDto(long Id, string Name);

/// <summary>The connection of a company with MatPaper for its page (C-07); never the key.</summary>
/// <param name="Connected">Whether there is one: an address and a key that can be read.</param>
/// <param name="Address">The address as it was entered.</param>
/// <param name="HasKey">Whether a key is kept.</param>
/// <param name="Revision">For <see cref="PaperConnectionInput.Revision"/>.</param>
public sealed record PaperConnectionDto(bool Connected, string? Address, bool HasKey, long Revision)
{
    /// <summary>The person of MatPaper the key belongs to, as the last check read it; null for unknown.</summary>
    public string? Person { get; init; }

    /// <summary>The name of the key over there; null for unknown.</summary>
    public string? KeyName { get; init; }

    /// <summary>Whether the key may write; null as long as nobody checked.</summary>
    public bool? CanWrite { get; init; }

    /// <summary>Whether issued invoices are to be filed.</summary>
    public bool Files { get; init; }

    /// <summary>The document type a filed document gets.</summary>
    public string? Type { get; init; }

    /// <summary>Whether MatPaper does not have <see cref="Type"/> and the person of the key may not make it: every filing would be refused.</summary>
    public bool TypeMissing { get; init; }

    /// <summary>The tag a filed document gets.</summary>
    public string? Tag { get; init; }

    /// <summary>The id of the storage location; null for the one MatPaper chooses.</summary>
    public long? StorageLocation { get; init; }

    /// <summary>The storage locations the last check read.</summary>
    public IReadOnlyList<PaperLocationDto> Locations { get; init; } = [];

    /// <summary>Whether everybody in MatPaper sees the filed documents.</summary>
    public bool Common { get; init; }

    /// <summary>The tag of the documents to fetch; null for none, then nothing is fetched.</summary>
    public string? PullTag { get; init; }

    /// <summary>Only documents of this type; null for all.</summary>
    public string? PullType { get; init; }

    /// <summary>Every how many hours they are fetched; 0 by the button only.</summary>
    public int PullHours { get; init; }

    /// <summary>The last check; null for none since the connection was entered.</summary>
    public ConnectionCheckDto? LastCheck { get; init; }

    /// <summary>Whether an invoice issued now is filed: connected, switched on, and the key may write as far as MatBiz knows.</summary>
    public bool IsFiling => Connected && Files && CanWrite != false;
}

/// <summary>What is entered on the page of the connection with MatPaper.</summary>
/// <param name="Address">The address of MatPaper.</param>
/// <param name="Key">The personal key; empty keeps the stored one while the address stays the same.</param>
/// <param name="Revision">The revision the form was made with.</param>
public sealed record PaperConnectionInput(string? Address, string? Key, long? Revision = null)
{
    /// <summary>Whether issued invoices are filed.</summary>
    public bool Files { get; init; } = true;

    /// <summary>The document type a filed document gets; empty for none.</summary>
    public string? Type { get; init; }

    /// <summary>The tag a filed document gets; empty for none.</summary>
    public string? Tag { get; init; }

    /// <summary>The id of the storage location; null for the one MatPaper chooses.</summary>
    public long? StorageLocation { get; init; }

    /// <summary>Whether everybody in MatPaper sees the filed documents.</summary>
    public bool Common { get; init; }

    /// <summary>The tag of the documents to fetch; empty for none.</summary>
    public string? PullTag { get; init; }

    /// <summary>Only documents of this type; empty for all.</summary>
    public string? PullType { get; init; }

    /// <summary>Every how many hours they are fetched; 0 by the button only.</summary>
    public int PullHours { get; init; }

    /// <summary>Keeps the key out of logs.</summary>
    public override string ToString() => nameof(PaperConnectionInput);
}

/// <summary>How the connection with MatPaper stands for a client (<c>GET archive/status</c>); never the key, never the address.</summary>
/// <param name="Connected">Whether the company is connected.</param>
/// <param name="Files">Whether an invoice issued now is filed.</param>
/// <param name="Pending">How many files wait to be filed.</param>
/// <param name="Failed">How many could not be filed.</param>
/// <param name="NewReceipts">How many fetched receipts nobody has looked at, or have changed since.</param>
public sealed record ArchiveStatusDto(bool Connected, bool Files, int Pending, int Failed, int NewReceipts)
{
    /// <summary>The person of MatPaper the key belongs to; null for unknown.</summary>
    public string? Person { get; init; }

    /// <summary>Whether the key may write; null as long as nobody checked.</summary>
    public bool? CanWrite { get; init; }

    /// <summary>What the last fetching did; null for none yet.</summary>
    public PullResultDto? LastPull { get; init; }
}

/// <summary>The codes of the errors of the connection with MatPaper (<see cref="BizException.Code"/>).</summary>
public static class ArchiveErrors
{
    /// <summary>The company is not connected with MatPaper (409).</summary>
    public const string NotConnected = "archive_not_connected";

    /// <summary>MatPaper did not answer, or refused: the text says what.</summary>
    public const string Failed = "archive_failed";

    /// <summary>No module takes the receipt (409).</summary>
    public const string NoTaker = "archive_no_taker";
}
