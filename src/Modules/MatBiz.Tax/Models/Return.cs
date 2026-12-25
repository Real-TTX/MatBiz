using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Data;

namespace MatBiz.Tax.Models;

/// <summary>
/// A finalized VAT return (table <c>tax.Return</c>), once per year, period and sequence: 0 is the first one, every correction the next. Only <see cref="State"/>, <see cref="SubmittedDate"/> and
/// <see cref="Reference"/> ever change (<c>TaxDbContext</c> refuses the rest).
/// </summary>
internal sealed class Return : CompanyEntity
{
    public const int PeriodLength = 3;

    public const int ReferenceLength = 100;

    public int Year { get; set; }

    /// <summary><c>M01</c> to <c>M12</c>, <c>Q1</c> to <c>Q4</c>.</summary>
    public string Period { get; set; } = string.Empty;

    public int Sequence { get; set; }

    /// <summary><see cref="VatReturnState.Final"/> or <see cref="VatReturnState.Submitted"/>.</summary>
    public VatReturnState State { get; set; } = VatReturnState.Final;

    /// <summary>The country of the form.</summary>
    public string Country { get; set; } = string.Empty;

    /// <summary>The year of the form.</summary>
    public int FormYear { get; set; }

    public string Currency { get; set; } = string.Empty;

    /// <summary>
    /// Whether it was worked out for a company that takes no input tax off (a small business). The switch at the company has no date: what is worked out again for the period later goes by this value.
    /// </summary>
    public bool NoInputTax { get; set; }

    /// <summary>The figures of every field as JSON (a list of <c>VatFigure</c>), <c>jsonb</c>.</summary>
    [NoAudit]
    public string Figures { get; set; } = "[]";

    public decimal OutputTax { get; set; }

    public decimal InputTax { get; set; }

    public decimal Payable { get; set; }

    /// <summary>When it was finalized (UTC).</summary>
    public DateTime FinalizedAt { get; set; }

    /// <summary>The person who finalized it; null for the system (the demo).</summary>
    public long? FinalizedBy { get; set; }

    /// <summary>The day it went to the tax office.</summary>
    public DateOnly? SubmittedDate { get; set; }

    /// <summary>The reference of the tax office.</summary>
    public string? Reference { get; set; }

    public List<ReturnEntry> Entries { get; set; } = [];
}

/// <summary>What a document added to a field of a finalized return (table <c>tax.ReturnEntry</c>). Written with it, never changed: the entries of a field add up to its figure.</summary>
internal sealed class ReturnEntry : CompanyEntity, INotAudited, INotInChangeLog
{
    public const int TypeLength = 100;

    public const int NumberLength = 100;

    public const int PartnerLength = 300;

    public const int FieldLength = 10;

    public long ReturnId { get; set; }

    public Return? Return { get; set; }

    public Guid DocumentAppId { get; set; }

    public string? DocumentType { get; set; }

    public string? DocumentNumber { get; set; }

    public TaxEntrySource Source { get; set; }

    /// <summary>The day that put it into the period.</summary>
    public DateOnly EntryDate { get; set; }

    public string? Partner { get; set; }

    public string CaseKey { get; set; } = string.Empty;

    public decimal Percent { get; set; }

    public string Field { get; set; } = string.Empty;

    public decimal Base { get; set; }

    public decimal Tax { get; set; }
}
