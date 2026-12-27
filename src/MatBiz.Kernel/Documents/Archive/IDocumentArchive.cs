using MatBiz.Contracts.Documents;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;

namespace MatBiz.Kernel.Documents.Archive;

/// <summary>
/// What was issued, for keeping it and proving it (S-03): the closing of a month, the check of its numbers and hashes, the export for an auditor. It answers for every document type, also of a module
/// that is off by now, for switching a module off takes nothing out of a closed month. It reads in portions and never holds a period in memory. It knows no rights of single types: only MatBiz itself
/// may ask (<see cref="Hosting.BizActor.System"/>), and the module that asks checks its own right before.
/// </summary>
public interface IDocumentArchive
{
    /// <summary>
    /// Every document issued with a booking day in the period (<see cref="ArchivedDocument.BookingDay"/>), both days included, in the order of the issue. A cancelled one is among them: it stays.
    /// </summary>
    /// <param name="from">The first day.</param>
    /// <param name="to">The last day.</param>
    /// <param name="parts">What is read beside head, lines and hash.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>: somebody else than MatBiz asks.</exception>
    IAsyncEnumerable<ArchivedDocument> IssuedAsync(DateOnly from, DateOnly to, ArchiveParts parts = ArchiveParts.None, CancellationToken ct = default);

    /// <summary>How many documents <see cref="IssuedAsync"/> would give.</summary>
    Task<int> CountAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>The numbers that are missing before a document of the period, or were given in another order than the documents were issued.</summary>
    Task<IReadOnlyList<NumberFinding>> NumbersAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>How many drafts of papers that book are dated in the period, and the first <paramref name="most"/> of them.</summary>
    Task<(int Count, IReadOnlyList<ArchivedDraft> Drafts)> DraftsAsync(DateOnly from, DateOnly to, int most, CancellationToken ct = default);

    /// <summary>The bytes of a stored paper (<see cref="ArchivedPaper.Id"/>); null when there is none.</summary>
    Task<byte[]?> PaperAsync(long paperId, CancellationToken ct = default);

    /// <summary>The issued documents per year of their booking day and direction.</summary>
    Task<IReadOnlyList<ArchivedYear>> YearsAsync(CancellationToken ct = default);

    /// <summary>The tax cases issued documents were decided with, with their rates.</summary>
    Task<IReadOnlyList<ArchivedCase>> CasesAsync(CancellationToken ct = default);

    /// <summary>
    /// The issued document with the first booking day; null while there is none. Days before 2000 are slips of the keyboard from before the core refused them: they do not count.
    /// </summary>
    Task<ArchivedFirst?> FirstAsync(CancellationToken ct = default);

    /// <summary>One issued document; null for a draft and for none.</summary>
    Task<ArchivedDocument?> FindAsync(Guid documentId, ArchiveParts parts = ArchiveParts.None, CancellationToken ct = default);

    /// <summary>When an issued document was booked; null for a draft and for none.</summary>
    Task<ArchivedMoment?> MomentAsync(Guid documentId, CancellationToken ct = default);
}

/// <summary>What <see cref="IDocumentArchive.IssuedAsync"/> reads beside the document itself.</summary>
[Flags]
public enum ArchiveParts
{
    /// <summary>Head, lines and hash.</summary>
    None = 0,

    /// <summary>The stored papers and whether their bytes still have their hash.</summary>
    Papers = 1,

    /// <summary>The documents it was made from.</summary>
    Sources = 2,

    /// <summary>What the audit log says about it.</summary>
    History = 4,

    /// <summary>What somebody attached to a paper of a partner.</summary>
    Attachments = 8,

    /// <summary>Everything.</summary>
    All = Papers | Sources | History | Attachments,
}

/// <summary>An issued document as it stands in the archive.</summary>
public sealed record ArchivedDocument
{
    public required Guid Id { get; init; }

    public required string TypeId { get; init; }

    /// <summary>The text key of the name of its type; the id of the type when no installed module knows it any more.</summary>
    public required string TypeKey { get; init; }

    /// <summary>The direction of its tax; null for a type nobody knows any more.</summary>
    public TaxDirection? Direction { get; init; }

    /// <summary>Whether its type shows prices.</summary>
    public bool ShowPrices { get; init; }

    /// <summary>Whether it bills something and is numbered at the issue: an invoice, a credit note, a receipt of the till.</summary>
    public bool Bills { get; init; }

    /// <summary>Whether it is the paper of a partner.</summary>
    public bool IsReceived { get; init; }

    public DocumentKind Kind { get; init; }

    public string? Number { get; init; }

    public string? NumberRange { get; init; }

    public long? NumberCounter { get; init; }

    /// <summary>The number the partner gave its paper.</summary>
    public string? PartnerNumber { get; init; }

    public DocumentPhase Phase { get; init; }

    public string State { get; init; } = string.Empty;

    public DateTime? StateChangedAt { get; init; }

    public string? StateReason { get; init; }

    public DateOnly DocumentDate { get; init; }

    /// <summary>The day it is booked: the day a paper of a partner came in, the one of its approval when that month was closed by then, else its date. It says the month.</summary>
    public DateOnly BookingDay { get; init; }

    public DateOnly? SupplyDate { get; init; }

    public DateOnly? SupplyDateTo { get; init; }

    public DateOnly? DueDate { get; init; }

    public Guid? ContactId { get; init; }

    public string? ContactNumber { get; init; }

    public string? ContactName { get; init; }

    public string? ContactCountry { get; init; }

    public string? ContactVatId { get; init; }

    public string Currency { get; init; } = string.Empty;

    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Gross { get; init; }

    public IReadOnlyList<TaxLine> TaxLines { get; init; } = [];

    public IReadOnlyList<ArchivedLine> Lines { get; init; } = [];

    /// <summary>The document it takes back.</summary>
    public Guid? CounterOf { get; init; }

    public string? Reference { get; init; }

    public DateTime IssuedAt { get; init; }

    /// <summary>The name of the one who issued it; null for MatBiz itself and for somebody who is no member any more (the audit log still names them).</summary>
    public string? IssuedBy { get; init; }

    /// <summary>The hash stored at the issue.</summary>
    public string? Hash { get; init; }

    /// <summary>The hash of what stands there now.</summary>
    public required string ComputedHash { get; init; }

    /// <summary>Whether nobody changed it since the issue.</summary>
    public bool IsIntact => string.Equals(Hash, ComputedHash, StringComparison.Ordinal);

    /// <summary>The format of its e-invoice.</summary>
    public EInvoiceFormat EInvoice { get; init; }

    /// <summary>The stored papers (<see cref="ArchiveParts.Papers"/>).</summary>
    public IReadOnlyList<ArchivedPaper> Papers { get; init; } = [];

    /// <summary>What hangs on the paper of a partner, a scan for instance (<see cref="ArchiveParts.Attachments"/>); empty for every other document.</summary>
    public IReadOnlyList<ArchivedAttachment> Attachments { get; init; } = [];

    /// <summary>The documents it was made from (<see cref="ArchiveParts.Sources"/>).</summary>
    public IReadOnlyList<Guid> Sources { get; init; } = [];

    /// <summary>What the audit log says about it (<see cref="ArchiveParts.History"/>).</summary>
    public IReadOnlyList<ArchivedEntry> History { get; init; } = [];

    /// <summary>The fields of its type as JSON.</summary>
    public string? Fields { get; init; }
}

/// <summary>A line of an <see cref="ArchivedDocument"/>.</summary>
public sealed record ArchivedLine
{
    public int Position { get; init; }

    public DocumentLineKind Kind { get; init; }

    public string? ItemNumber { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? Description { get; init; }

    public decimal Quantity { get; init; }

    public string? Unit { get; init; }

    public decimal UnitPrice { get; init; }

    public decimal DiscountPercent { get; init; }

    public decimal Amount { get; init; }

    /// <summary>The tax case it was decided with; null for a line of text, and for an item nobody decided.</summary>
    public string? TaxCase { get; init; }

    public decimal TaxPercent { get; init; }
}

/// <summary>A stored paper of an <see cref="ArchivedDocument"/>.</summary>
/// <param name="Id">What <see cref="IDocumentArchive.PaperAsync"/> takes.</param>
/// <param name="Kind">What it is.</param>
/// <param name="FileName">Its name.</param>
/// <param name="Length">Its size in bytes.</param>
/// <param name="Sha256">The SHA-256 stored with it.</param>
/// <param name="IsIntact">Whether its bytes still have it.</param>
public sealed record ArchivedPaper(long Id, DocumentArtifactKind Kind, string FileName, long Length, string Sha256, bool IsIntact);

/// <summary>A file attached to the paper of a partner.</summary>
/// <param name="FileId">The file (<see cref="Files.IFiles"/>).</param>
/// <param name="Sha256">The SHA-256 noted when it was stored.</param>
public sealed record ArchivedAttachment(Guid FileId, string Sha256);

/// <summary>The issued document with the first booking day.</summary>
/// <param name="Day">That day.</param>
/// <param name="Id">The document.</param>
/// <param name="TypeId">Its type.</param>
/// <param name="Number">Its number.</param>
public sealed record ArchivedFirst(DateOnly Day, Guid Id, string TypeId, string? Number);

/// <summary>An entry of the audit log about an <see cref="ArchivedDocument"/>.</summary>
/// <param name="At">When (UTC).</param>
/// <param name="By">Who, as they were called then; null for MatBiz itself.</param>
/// <param name="Action">What was done.</param>
/// <param name="Summary">The same as a sentence.</param>
/// <param name="Changes">The changed fields as JSON.</param>
public sealed record ArchivedEntry(DateTime At, string? By, string Action, string? Summary, string? Changes);

/// <summary>A draft dated in a period.</summary>
/// <param name="Id">Its id.</param>
/// <param name="TypeId">Its type.</param>
/// <param name="Day">The day it would be booked.</param>
/// <param name="ContactName">The name of the partner.</param>
public sealed record ArchivedDraft(Guid Id, string TypeId, DateOnly Day, string? ContactName);

/// <summary>What is wrong with a number.</summary>
public enum NumberFlaw
{
    /// <summary>Numbers are missing before it.</summary>
    Gap,

    /// <summary>It was given before a smaller one.</summary>
    Order,
}

/// <summary>Something wrong in a number range.</summary>
/// <param name="Flaw">What.</param>
/// <param name="First">The first missing number, or the number itself.</param>
/// <param name="Last">The last missing one, or the number itself.</param>
/// <param name="Count">How many are missing; 1 for the order.</param>
/// <param name="Before">The number of the document it was found at.</param>
/// <param name="TypeId">The type of that document.</param>
/// <param name="DocumentId">The document.</param>
public sealed record NumberFinding(NumberFlaw Flaw, string First, string Last, long Count, string Before, string TypeId, Guid DocumentId)
{
    /// <summary>The number range.</summary>
    public string? Range { get; init; }

    /// <summary>The period of its counter; null for numbers from before it was stored.</summary>
    public string? Period { get; init; }

    /// <summary>The counters of <see cref="First"/> and <see cref="Last"/>, which stay when the pattern of the range changes; null for numbers from before they were stored.</summary>
    public long? FirstCounter { get; init; }

    public long? LastCounter { get; init; }

    /// <summary>The booking day of the document.</summary>
    public DateOnly Day { get; init; }
}

/// <summary>A tax case with a rate, as issued documents have it.</summary>
/// <param name="TaxCase">The key of the case.</param>
/// <param name="Percent">The rate.</param>
/// <param name="Lines">How many lines have it.</param>
public sealed record ArchivedCase(string TaxCase, decimal Percent, int Lines);

/// <summary>When an issued document was booked.</summary>
/// <param name="Day">Its booking day.</param>
/// <param name="IsBilling">Whether it is a voucher; else a letter of trade.</param>
public sealed record ArchivedMoment(DateOnly Day, bool IsBilling);

/// <summary>How many documents a year has.</summary>
/// <param name="Year">The year of the booking day.</param>
/// <param name="IsBilling">Whether they are vouchers (bills and receipts, ours and those of partners); else letters of trade (quotes, orders, delivery notes).</param>
/// <param name="Count">How many.</param>
public sealed record ArchivedYear(int Year, bool IsBilling, int Count);
