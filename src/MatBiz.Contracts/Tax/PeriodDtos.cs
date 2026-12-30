using System.Text.Json.Serialization;

namespace MatBiz.Contracts.Tax;

/// <summary>A month that is closed for good (S-03). It never changes, and there is no way back.</summary>
public sealed record PeriodLockDto
{
    public required Guid Id { get; init; }

    public int Year { get; init; }

    public int Month { get; init; }

    /// <summary>How many documents were issued in it, of every type.</summary>
    public int Documents { get; init; }

    /// <summary>What the company billed in it (invoices, credit notes, receipts of the till), in <see cref="Currency"/>.</summary>
    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Gross { get; init; }

    public string Currency { get; init; } = string.Empty;

    /// <summary>How many bills in another currency are not in the sums; they are in the count and in the digest.</summary>
    public int OtherCurrency { get; init; }

    /// <summary>The digest over the hashes of all its documents and the digest of the month before (SHA-256, lower case hex).</summary>
    public required string Digest { get; init; }

    /// <summary>The digest of the month before; empty for the first one.</summary>
    public string PreviousDigest { get; init; } = string.Empty;

    public DateTime LockedAt { get; init; }

    /// <summary>The name of the one who closed it.</summary>
    public string? LockedBy { get; init; }
}

/// <summary>The month that would be closed next.</summary>
public sealed record NextPeriodDto
{
    public int Year { get; init; }

    public int Month { get; init; }

    /// <summary>Whether the month is over: before, nothing can be closed.</summary>
    public bool IsOver { get; init; }

    /// <summary>The last check of exactly this month; null when nobody checked it.</summary>
    public IntegrityDto? Check { get; init; }

    /// <summary>Whether documents were issued in the month after <see cref="Check"/>.</summary>
    public bool IsOutdated { get; init; }

    /// <summary>
    /// The document the first closing begins with when it lies more than two years back: a slip of the keyboard in its year is seen before anybody closes a hundred empty months. Null otherwise.
    /// </summary>
    public PeriodStartDto? Start { get; init; }
}

/// <summary>The document the first closing begins with.</summary>
/// <param name="Text">Its number.</param>
/// <param name="Day">The day it was booked.</param>
/// <param name="Href">Its page; null for somebody who may not read it.</param>
public sealed record PeriodStartDto(string Text, DateOnly Day, string? Href);

/// <summary>Which month to close: the one the person saw, so two who click at once close one month and not two.</summary>
/// <param name="Year">The year.</param>
/// <param name="Month">The month (1 to 12).</param>
public sealed record PeriodLockInput(int Year, int Month);

/// <summary>A closed month with missing or changed files.</summary>
/// <param name="Year">The year.</param>
/// <param name="Month">The month (1 to 12).</param>
/// <param name="Count">How many documents it is about.</param>
public sealed record LockFilesDto(int Year, int Month, int Count);

/// <summary>Whether the closed months still are what they were.</summary>
public sealed record LockVerificationDto
{
    public bool Passed { get; init; }

    /// <summary>How many months are closed.</summary>
    public int Months { get; init; }

    /// <summary>The first month that no longer fits; null when all do.</summary>
    public int? Year { get; init; }

    public int? Month { get; init; }

    /// <summary>How many documents the month had when it was closed, and how many it has now.</summary>
    public int Documents { get; init; }

    public int Found { get; init; }

    /// <summary>
    /// Whether the files of the documents are there and unchanged as well: a result of its own, for the digest is made of the contents of the documents. A missing file somebody confirmed counts as fine.
    /// </summary>
    public bool FilesPassed { get; init; } = true;

    /// <summary>The first month with a missing or changed file; null when there is none.</summary>
    public int? FilesYear { get; init; }

    public int? FilesMonth { get; init; }

    /// <summary>How many documents of that month it is about.</summary>
    public int FilesCount { get; init; }

    /// <summary>Every month with a missing or changed file this call read, the oldest first; the first one is <see cref="FilesYear"/> and <see cref="FilesMonth"/>.</summary>
    public IReadOnlyList<LockFilesDto> FilesMonths { get; init; } = [];

    /// <summary>The month to go on with when there was more to read than one call takes; null when all months were read.</summary>
    public int? NextYear { get; init; }

    public int? NextMonth { get; init; }
}

/// <summary>A run of the check of numbers and hashes (S-03).</summary>
public sealed record IntegrityDto
{
    public required Guid Id { get; init; }

    public DateOnly From { get; init; }

    public DateOnly To { get; init; }

    public DateTime RanAt { get; init; }

    public string? RanBy { get; init; }

    /// <summary>How many documents were checked.</summary>
    public int Documents { get; init; }

    /// <summary>Whether no point that holds back the closing has a finding.</summary>
    public bool Passed { get; init; }

    public IReadOnlyList<IntegrityFindingDto> Points { get; init; } = [];
}

/// <summary>A point of the check with what it found.</summary>
/// <param name="Code">What was checked (<see cref="IntegrityCodes"/>).</param>
/// <param name="Passed">Whether it is fine.</param>
/// <param name="Blocks">Whether a finding holds back the closing; a draft does not.</param>
/// <param name="Title">The result in one short sentence.</param>
/// <param name="Count">How many things were found, those somebody confirmed included.</param>
/// <param name="Items">The first of them: at most 20 that are open, then at most 20 that were confirmed.</param>
public sealed record IntegrityFindingDto(string Code, bool Passed, bool Blocks, string Title, int Count, IReadOnlyList<IntegrityItemDto> Items)
{
    /// <summary>How many of them somebody confirmed: they no longer hold back the closing.</summary>
    public int Confirmed { get; init; }

    /// <summary>
    /// How many files of partners are there but were not read, for there are too many for one check: only their presence is certain. Checking the closed months (<see cref="LockVerificationDto"/>) reads them all.
    /// </summary>
    public int Unread { get; init; }
}

/// <summary>Something the check found.</summary>
/// <param name="Text">What it is: a number, a gap, a document.</param>
/// <param name="Href">The page of the document; null for none, or for somebody who may not read it.</param>
public sealed record IntegrityItemDto(string Text, string? Href)
{
    /// <summary>What to send to confirm it (<see cref="IntegrityConfirmInput"/>); null for what nobody can confirm, and for what is confirmed.</summary>
    public IntegrityConfirmItem? Confirm { get; init; }

    /// <summary>Why it is as it is, as the one who confirmed it wrote; null while it is open.</summary>
    public string? Reason { get; init; }

    public string? ConfirmedBy { get; init; }

    public DateTime? ConfirmedAt { get; init; }
}

/// <summary>Exactly what is confirmed.</summary>
/// <param name="DocumentId">The document it was found at.</param>
/// <param name="Detail"><c>gap</c>, <c>order</c>, <c>no_pdf</c>, <c>no_xml</c>, <c>no_original</c> or <c>no_scan</c> (an attachment).</param>
/// <param name="First">The first missing number, or the number out of order; the id of the file for an attachment, null for every other file.</param>
/// <param name="Last">The last one.</param>
public sealed record IntegrityConfirmItem(Guid DocumentId, string Detail, string? First = null, string? Last = null);

/// <summary>Confirms findings nobody can heal any more: missing numbers and lost files. A document that was changed is never confirmed.</summary>
/// <param name="Items">What is confirmed (at most 40).</param>
/// <param name="Reason">Why it is so; the auditor reads it.</param>
public sealed record IntegrityConfirmInput(IReadOnlyList<IntegrityConfirmItem> Items, string? Reason);

/// <summary>A confirmed finding. It is kept and never changes; another gap needs another one.</summary>
public sealed record IntegrityConfirmationDto
{
    public required Guid Id { get; init; }

    /// <summary>The point (<see cref="IntegrityCodes"/>).</summary>
    public required string Code { get; init; }

    /// <summary>What was found, as in <see cref="IntegrityConfirmItem.Detail"/>.</summary>
    public required string Detail { get; init; }

    /// <summary>The document it was found at.</summary>
    public Guid DocumentId { get; init; }

    public string? DocumentNumber { get; init; }

    /// <summary>The day that document was booked.</summary>
    public DateOnly Day { get; init; }

    /// <summary>The number range and the period of its counter; null for a file.</summary>
    public string? NumberRange { get; init; }

    public string? NumberPeriod { get; init; }

    public string? First { get; init; }

    public string? Last { get; init; }

    /// <summary>How many numbers are missing; 1 for everything else.</summary>
    public long Count { get; init; }

    /// <summary>The file that is missing: <c>PDF</c>, <c>XML</c> or the id of the original; null for numbers.</summary>
    public string? File { get; init; }

    public required string Reason { get; init; }

    public DateTime ConfirmedAt { get; init; }

    public string? ConfirmedBy { get; init; }
}

/// <summary>The codes of <see cref="IntegrityFindingDto"/>.</summary>
public static class IntegrityCodes
{
    /// <summary>No number is missing, and they were given in the order of the issue.</summary>
    public const string Numbers = "numbers";

    /// <summary>Every issued document still has its hash.</summary>
    public const string Hashes = "hashes";

    /// <summary>Every document has its paper, every e-invoice its XML, and both are unchanged.</summary>
    public const string Papers = "papers";

    /// <summary>Every line of a document with prices has a tax case.</summary>
    public const string Cases = "cases";

    /// <summary>No draft is dated in the period.</summary>
    public const string Drafts = "drafts";
}

/// <summary>How long the documents of a year have to be kept.</summary>
public sealed record RetentionYearDto
{
    public int Year { get; init; }

    /// <summary>Vouchers: bills and receipts, ours and those of partners.</summary>
    public int Vouchers { get; init; }

    public DateOnly VouchersUntil { get; init; }

    /// <summary>Letters of trade: quotes, orders, delivery notes.</summary>
    public int Letters { get; init; }

    public DateOnly LettersUntil { get; init; }

    /// <summary>Books and what is needed to understand them: the closed months, the procedure documentation.</summary>
    public DateOnly BooksUntil { get; init; }
}

/// <summary>The periods of retention and what they mean for the documents there are.</summary>
/// <param name="Years">Year by year, the newest first.</param>
/// <param name="Rules">The rules the days come from.</param>
public sealed record RetentionDto(IReadOnlyList<RetentionYearDto> Years, IReadOnlyList<RetentionRuleDto> Rules);

/// <summary>A rule of retention.</summary>
/// <param name="Key"><c>vouchers</c>, <c>books</c> or <c>letters</c>.</param>
/// <param name="Label">What it is about.</param>
/// <param name="Years">How many years, as the company set them.</param>
/// <param name="LegalYears">How many years the law says, as MatBiz knows it.</param>
/// <param name="Source">Where that was read.</param>
/// <param name="ToCheck">No tax adviser has confirmed it yet.</param>
public sealed record RetentionRuleDto(string Key, string Label, int Years, int LegalYears, string Source, bool ToCheck);

/// <summary>A section of the procedure documentation.</summary>
public sealed record ProcedureSectionDto
{
    /// <summary>Its key (<c>company</c>, <c>modules</c> …).</summary>
    public required string Key { get; init; }

    public required string Title { get; init; }

    /// <summary>What MatBiz says about it, paragraph by paragraph.</summary>
    public IReadOnlyList<string> Paragraphs { get; init; } = [];

    public IReadOnlyList<ProcedureTableDto> Tables { get; init; } = [];

    /// <summary>What the company added; null for nothing.</summary>
    public string? OwnText { get; init; }

    /// <summary>What it has to say itself, for MatBiz cannot know it; null when nothing is missing.</summary>
    public string? Missing { get; init; }

    /// <summary>The revision of <see cref="OwnText"/>; 0 while there is none.</summary>
    public long Revision { get; init; }
}

/// <summary>A table of a section.</summary>
/// <param name="Columns">The headings.</param>
/// <param name="Rows">The rows, a value per column.</param>
public sealed record ProcedureTableDto(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>What the company adds to a section.</summary>
/// <param name="Text">The text; empty takes it away.</param>
/// <param name="Revision">The revision the person saw (<see cref="ProcedureSectionDto.Revision"/>).</param>
public sealed record ProcedureTextInput(string? Text, long Revision = 0);

/// <summary>From when on a new version of the documentation holds.</summary>
/// <param name="ValidFrom">The day; today when empty. Not before the one of the last version.</param>
/// <param name="After">The number of the last version the caller knows (0 for none): when there is a newer one, that one is the answer, so a call that comes twice makes one version. Null: always a new one.</param>
public sealed record ProcedureVersionInput(DateOnly? ValidFrom = null, int? After = null);

/// <summary>A version of the procedure documentation as it was made. It is kept and never changes.</summary>
public sealed record ProcedureVersionDto
{
    public required Guid Id { get; init; }

    public int Number { get; init; }

    /// <summary>The first day it holds; it holds until the day before the next one.</summary>
    public DateOnly ValidFrom { get; init; }

    public DateTime GeneratedAt { get; init; }

    public string? GeneratedBy { get; init; }

    public required string FileName { get; init; }

    public long Size { get; init; }

    public required string Sha256 { get; init; }
}

/// <summary>Where an export for an auditor stands.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AuditExportState>))]
public enum AuditExportState
{
    /// <summary>It is about to begin.</summary>
    Waiting,

    /// <summary>It is being written.</summary>
    Running,

    /// <summary>The file is there, whole.</summary>
    Done,

    /// <summary>It could not be made; there is no file.</summary>
    Failed,
}

/// <summary>What to export for an auditor.</summary>
/// <param name="From">The first day.</param>
/// <param name="To">The last day; at most a year after the first.</param>
/// <param name="Id">The id the export gets: the same call again gives the same export. Null: a new one.</param>
public sealed record AuditExportInput(DateOnly From, DateOnly To, Guid? Id = null);

/// <summary>An export for an auditor (S-03).</summary>
public sealed record AuditExportDto
{
    public required Guid Id { get; init; }

    public DateOnly From { get; init; }

    public DateOnly To { get; init; }

    public AuditExportState State { get; init; }

    public DateTime CreatedAt { get; init; }

    public string? CreatedBy { get; init; }

    public DateTime? FinishedAt { get; init; }

    /// <summary>How many documents it holds; while it runs, how many are written.</summary>
    public int Documents { get; init; }

    /// <summary>How many files are in the ZIP.</summary>
    public int Files { get; init; }

    public string? FileName { get; init; }

    public long Size { get; init; }

    /// <summary>The SHA-256 of the ZIP, lower case hex.</summary>
    public string? Sha256 { get; init; }

    /// <summary>Whether the check of the period found something; the export says what.</summary>
    public bool HasFindings { get; init; }

    /// <summary>Why it failed, as a sentence.</summary>
    public string? Error { get; init; }
}
