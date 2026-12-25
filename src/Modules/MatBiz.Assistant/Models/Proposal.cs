using MatBiz.Contracts.Assistant;
using MatBiz.Kernel.Data;

namespace MatBiz.Assistant.Models;

/// <summary>
/// What the assistant suggested (table <c>assistant.Proposal</c>, C-06), the protocol of the module and so without one of its own. What went to the model is not
/// kept, only its hash and its length. Decided once, it does not change any more; after <c>assistant.keepDays</c> it is gone.
/// </summary>
internal sealed class Proposal : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    /// <summary>The longest name of a model.</summary>
    public const int ModelLength = 100;

    /// <summary>The longest kind of record.</summary>
    public const int TypeLength = 100;

    public long CompanyId { get; set; }

    public ProposalKind Kind { get; set; }

    public ProposalStatus Status { get; set; }

    /// <summary>The kind of record it was made for; null for none.</summary>
    public string? TargetType { get; set; }

    /// <summary>The record, which may not have been saved: no foreign key.</summary>
    public Guid? TargetId { get; set; }

    /// <summary>The person who asked; only this one decides.</summary>
    public long PersonId { get; set; }

    /// <summary>The day it was asked in the time zone of the company: the daily limit counts by it.</summary>
    public DateOnly Day { get; set; }

    public string Model { get; set; } = string.Empty;

    public int TokensIn { get; set; }

    public int TokensOut { get; set; }

    /// <summary>SHA-256 of what went to the model.</summary>
    public string InputHash { get; set; } = string.Empty;

    /// <summary>How many characters or, for a picture, bytes went to the model.</summary>
    public int InputLength { get; set; }

    /// <summary>The text; null for an invoice, and when the answer was of no use.</summary>
    public string? Text { get; set; }

    /// <summary>What was read in an invoice (<c>jsonb</c>, a <c>ReadInvoiceDto</c>); null for a text, and when the answer was of no use.</summary>
    public string? Result { get; set; }

    public DateTime? DecidedAt { get; set; }
}
