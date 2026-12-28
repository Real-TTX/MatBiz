using System.Text.Json.Serialization;
using MatBiz.Contracts.Records;

namespace MatBiz.Contracts.Archive;

/// <summary>Where a receipt fetched from MatPaper stands (C-07).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PaperReceiptStatus>))]
public enum PaperReceiptStatus
{
    /// <summary>Fetched, nobody has decided.</summary>
    New = 0,

    /// <summary>A module made a draft of it.</summary>
    Taken = 1,

    /// <summary>Somebody closed it.</summary>
    Done = 2,

    /// <summary>Somebody put it off.</summary>
    Postponed = 3,

    /// <summary>What it says changed in MatPaper after somebody had dealt with it, or another document has its number there now.</summary>
    Changed = 4,

    /// <summary>It is not marked for MatBiz in MatPaper any more; its file stays here.</summary>
    Gone = 5,
}

/// <summary>What MatPaper knows of a receipt. It is a help, never the record: amounts and names come from its recognition or from a person there.</summary>
public sealed record ReceiptFactsDto
{
    /// <summary>The number the seller gave the invoice.</summary>
    public string? Number { get; init; }

    public DateOnly? Date { get; init; }

    public DateOnly? DueDate { get; init; }

    public decimal? Net { get; init; }

    public decimal? Tax { get; init; }

    /// <summary>What is to be paid; negative for a credit note.</summary>
    public decimal? Gross { get; init; }

    public string? Currency { get; init; }

    /// <summary>Whom it is from.</summary>
    public string? Correspondent { get; init; }

    public string? SellerVatId { get; init; }

    public string? SellerIban { get; init; }

    /// <summary>Whether the values come from an e-invoice.</summary>
    public bool IsEInvoice { get; init; }
}

/// <summary>A receipt fetched from MatPaper.</summary>
public sealed record PaperReceiptDto
{
    public required Guid Id { get; init; }

    /// <summary>Its number in MatPaper.</summary>
    public required long RemoteId { get; init; }

    public required string Title { get; init; }

    public string? Correspondent { get; init; }

    public DateOnly? DocumentDate { get; init; }

    public ReceiptFactsDto Facts { get; init; } = new();

    public PaperReceiptStatus Status { get; init; }

    /// <summary>Its file in MatBiz.</summary>
    public Guid FileId { get; init; }

    public string FileName { get; init; } = string.Empty;

    /// <summary>What was made of it; null for nothing.</summary>
    public RecordRef? TakenRecord { get; init; }

    /// <summary>The page of <see cref="TakenRecord"/> inside MatBiz; null for none the reader may open.</summary>
    public string? TakenHref { get; init; }

    /// <summary>When it was fetched.</summary>
    public DateTime Received { get; init; }

    public long Revision { get; init; }
}

/// <summary>The body of <c>PUT archive/receipts/{id}/status</c>.</summary>
/// <param name="Status"><see cref="PaperReceiptStatus.New"/>, <see cref="PaperReceiptStatus.Done"/> or <see cref="PaperReceiptStatus.Postponed"/>: the others are what happened, no choice.</param>
public sealed record PaperReceiptStatusInput(PaperReceiptStatus Status);

/// <summary>What fetching the marked documents did.</summary>
/// <param name="At">When.</param>
/// <param name="Found">How many documents are marked in MatPaper, without those MatBiz filed itself.</param>
/// <param name="Added">How many are new.</param>
/// <param name="Changed">How many were marked as changed.</param>
/// <param name="Gone">How many are not marked over there any more.</param>
public sealed record PullResultDto(DateTimeOffset At, int Found, int Added, int Changed, int Gone)
{
    /// <summary>
    /// Whether the run came to its end. False: the list could not be read, or the run stopped early because MatPaper does not answer or takes too long. Then nothing was marked
    /// as gone, and the next run goes on.
    /// </summary>
    public bool Complete { get; init; } = true;

    /// <summary>Whether the file of a document failed for the first time as if MatPaper or its storage were away: the next run by itself comes within the hour.</summary>
    public bool Again { get; init; }

    /// <summary>What went wrong, in the language of the one who fetched: the list, or single documents.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];
}
