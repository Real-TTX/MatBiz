using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Data;

namespace MatBiz.Tax.Models;

/// <summary>A month that is closed (table <c>tax.PeriodLock</c>, S-03). Never changed, never deleted.</summary>
internal sealed class PeriodLock : CompanyEntity, INotInChangeLog, INotAudited
{
    public const int NameLength = 200;

    public int Year { get; set; }

    public int Month { get; set; }

    /// <summary>How many documents were issued in it.</summary>
    public int Documents { get; set; }

    public decimal Net { get; set; }

    public decimal Tax { get; set; }

    public decimal Gross { get; set; }

    public string Currency { get; set; } = string.Empty;

    /// <summary>Bills in another currency, which are not in the sums.</summary>
    public int OtherCurrency { get; set; }

    public string Digest { get; set; } = string.Empty;

    public string PreviousDigest { get; set; } = string.Empty;

    public DateTime LockedAt { get; set; }

    public long? LockedBy { get; set; }

    /// <summary>The name of that person, as it was then.</summary>
    public string? LockedByName { get; set; }
}

/// <summary>A run of the check of numbers and hashes (table <c>tax.IntegrityRun</c>, S-03). Never changed, never deleted.</summary>
internal sealed class IntegrityRun : CompanyEntity, INotInChangeLog, INotAudited
{
    public DateOnly From { get; set; }

    public DateOnly To { get; set; }

    public DateTime RanAt { get; set; }

    public long? RanBy { get; set; }

    public string? RanByName { get; set; }

    public int Documents { get; set; }

    public bool Passed { get; set; }

    /// <summary>The findings (<c>IntegrityFinding</c>s as JSON): numbers and codes, no sentences, so everybody reads them in their language.</summary>
    public string Findings { get; set; } = "[]";
}

/// <summary>A finding of the check somebody confirmed with a reason (table <c>tax.IntegrityConfirmation</c>, S-03). It says exactly what it is about. Never changed, never deleted.</summary>
internal sealed class IntegrityConfirmation : CompanyEntity, INotInChangeLog, INotAudited
{
    public const int CodeLength = 20;

    public const int TypeLength = 100;

    public const int NumberLength = 200;

    public const int ReasonLength = 1000;

    /// <summary><see cref="IntegrityCodes.Numbers"/> or <see cref="IntegrityCodes.Papers"/>.</summary>
    public string Code { get; set; } = string.Empty;

    public string Detail { get; set; } = string.Empty;

    /// <summary>The document it was found at.</summary>
    public Guid DocumentAppId { get; set; }

    public string TypeId { get; set; } = string.Empty;

    public string? DocumentNumber { get; set; }

    /// <summary>The day that document was booked.</summary>
    public DateOnly Day { get; set; }

    public string? NumberRange { get; set; }

    public string? NumberPeriod { get; set; }

    /// <summary>The counters of the numbers, which stay when the pattern of the range changes; null for numbers from before they were stored.</summary>
    public long? FirstCounter { get; set; }

    public long? LastCounter { get; set; }

    /// <summary>The numbers; empty for a file.</summary>
    public string First { get; set; } = string.Empty;

    public string Last { get; set; } = string.Empty;

    public long Count { get; set; }

    /// <summary>The missing file; null for numbers.</summary>
    public string? File { get; set; }

    public string Reason { get; set; } = string.Empty;

    public DateTime ConfirmedAt { get; set; }

    public long? ConfirmedBy { get; set; }

    /// <summary>The name of that person, as it was then.</summary>
    public string? ConfirmedByName { get; set; }
}

/// <summary>What the company adds to a section of its procedure documentation (table <c>tax.ProcedureText</c>, S-03).</summary>
[RecordType("tax.procedureText")]
internal sealed class ProcedureText : CompanyEntity, INotInChangeLog
{
    public const int SectionLength = 40;

    public const int TextLength = 10_000;

    public string Section { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;
}

/// <summary>A version of the procedure documentation (table <c>tax.ProcedureVersion</c>, S-03). Never changed, never deleted.</summary>
[RecordType("tax.procedureVersion")]
internal sealed class ProcedureVersion : CompanyEntity, INotInChangeLog
{
    public const int FileNameLength = 100;

    public int Number { get; set; }

    public DateOnly ValidFrom { get; set; }

    public DateTime GeneratedAt { get; set; }

    [NoAudit]
    public long? GeneratedBy { get; set; }

    public string? GeneratedByName { get; set; }

    [NoAudit]
    public Guid FileId { get; set; }

    public string FileName { get; set; } = string.Empty;

    public long Size { get; set; }

    public string Sha256 { get; set; } = string.Empty;
}

/// <summary>An export for an auditor (table <c>tax.AuditExport</c>, S-03). It changes until it is done or has failed, then never again.</summary>
internal sealed class AuditExport : CompanyEntity, INotInChangeLog, INotAudited
{
    public const int FileNameLength = 100;

    public DateOnly From { get; set; }

    public DateOnly To { get; set; }

    public AuditExportState State { get; set; }

    /// <summary>The language of the one who asked: the files are written in it.</summary>
    public string Language { get; set; } = "de";

    public DateTime CreatedAt { get; set; }

    public long? CreatedBy { get; set; }

    public string? CreatedByName { get; set; }

    /// <summary>Which run writes it now: a run that lost it to another one stops.</summary>
    public Guid? RunId { get; set; }

    /// <summary>How often somebody began to write it.</summary>
    public int Attempts { get; set; }

    /// <summary>The last sign of life of the run; an old one means that it is gone.</summary>
    public DateTime? AliveAt { get; set; }

    public DateTime? FinishedAt { get; set; }

    public int Documents { get; set; }

    public int Files { get; set; }

    public bool HasFindings { get; set; }

    public Guid? FileId { get; set; }

    public string? FileName { get; set; }

    public long Size { get; set; }

    public string? Sha256 { get; set; }
}
