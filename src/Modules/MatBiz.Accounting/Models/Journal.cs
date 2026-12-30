using MatBiz.Contracts.Accounting;
using MatBiz.Domain.Accounting;
using MatBiz.Kernel.Data;

namespace MatBiz.Accounting.Models;

/// <summary>A row that is written once: the context refuses to change or delete it.</summary>
internal interface IWrittenOnce;

/// <summary>
/// An entry of the journal (table <c>accounting.JournalEntry</c>). It is written once: whether it was undone says the entry that did it (<see cref="ReversesId"/>).
/// </summary>
[RecordType(AccountingNames.Entry)]
internal sealed class JournalEntry : CompanyEntity, IWrittenOnce, INotInChangeLog, INotAudited
{
    /// <summary>The longest number.</summary>
    public const int NumberLength = 60;

    /// <summary>The longest text.</summary>
    public const int TextLength = 300;

    /// <summary>The longest name of a record.</summary>
    public const int LabelLength = 120;

    /// <summary>The longest <see cref="SourceKey"/>.</summary>
    public const int KeyLength = 80;

    public string Number { get; set; } = string.Empty;

    public DateOnly EntryDate { get; set; }

    /// <summary>The day the tax counts (S-01): of an invoice the last day of supply, of everything else its own day.</summary>
    public DateOnly TaxDay { get; set; }

    public string Text { get; set; } = string.Empty;

    public EntrySource Source { get; set; }

    /// <summary>The kind of the record it was made of; null for one by hand.</summary>
    public string? ReferenceType { get; set; }

    public Guid? ReferenceId { get; set; }

    public string? ReferenceLabel { get; set; }

    /// <summary>The event that told of the record, when it was one: booked once at most.</summary>
    public Guid? EventId { get; set; }

    /// <summary>The entry this one undoes; once at most.</summary>
    public long? ReversesId { get; set; }

    public JournalEntry? Reverses { get; set; }

    /// <summary>What was booked: <c>invoice:&lt;id&gt;</c>. With <see cref="SourceRun"/> once per company, whoever books it and however often it is told; null for an entry by hand.</summary>
    public string? SourceKey { get; set; }

    /// <summary>1, and one more each time somebody undid the entry and had the record booked again.</summary>
    public int SourceRun { get; set; }

    /// <summary>The day of the record: its entry is later when that month was closed.</summary>
    public DateOnly? SourceDate { get; set; }

    /// <summary>The account of the customer or supplier it was booked on; what belongs to the record later follows it there.</summary>
    public string? Party { get; set; }

    /// <summary>The sum of either side.</summary>
    public decimal Total { get; set; }

    public List<JournalLine> Lines { get; } = [];
}

/// <summary>A line of an entry (table <c>accounting.JournalLine</c>): one side above zero, the other one zero.</summary>
internal sealed class JournalLine : CompanyEntity, IWrittenOnce, INotInChangeLog, INotAudited
{
    public long EntryId { get; set; }

    public JournalEntry Entry { get; set; } = null!;

    /// <summary>Its place in the entry, from 1.</summary>
    public int Position { get; set; }

    public long AccountId { get; set; }

    public Account Account { get; set; } = null!;

    public decimal Debit { get; set; }

    public decimal Credit { get; set; }

    /// <summary>The VAT of the amount as it was when it was booked: the account may say something else later.</summary>
    public LedgerTaxRole? TaxRole { get; set; }

    public string? TaxCase { get; set; }

    public decimal? TaxPercent { get; set; }
}

/// <summary>An entry by hand while it is written (table <c>accounting.EntryDraft</c>). It counts nowhere, and it is gone once it is booked: its id is the one of the entry.</summary>
internal sealed class EntryDraft : CompanyEntity, INotInChangeLog, INotAudited
{
    public DateOnly EntryDate { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>What of "not booked" it settles.</summary>
    public Guid? UnpostedId { get; set; }
}

/// <summary>A line of it (table <c>accounting.EntryDraftLine</c>).</summary>
internal sealed class EntryDraftLine : CompanyEntity, INotInChangeLog, INotAudited
{
    public long DraftId { get; set; }

    public EntryDraft Draft { get; set; } = null!;

    public long AccountId { get; set; }

    public Account Account { get; set; } = null!;

    public decimal Debit { get; set; }

    public decimal Credit { get; set; }
}

/// <summary>A month whose books are closed for good (table <c>accounting.Period</c>).</summary>
internal sealed class Period : CompanyEntity, IWrittenOnce, INotInChangeLog, INotAudited
{
    public int Year { get; set; }

    public int Month { get; set; }

    /// <summary>When (UTC).</summary>
    public DateTime ClosedAt { get; set; }

    public long? ClosedById { get; set; }
}

/// <summary>A record, or a part of it, that is not in the journal (table <c>accounting.Unposted</c>), once per company and part.</summary>
internal sealed class Unposted : CompanyEntity, INotInChangeLog, INotAudited
{
    /// <summary>The longest place that is missing.</summary>
    public const int PlaceLength = 200;

    /// <summary>The longest reason somebody gives.</summary>
    public const int NoteLength = 300;

    /// <summary>What was not booked, as <see cref="JournalEntry.SourceKey"/>.</summary>
    public string SourceKey { get; set; } = string.Empty;

    /// <summary>The event that told of it; null when nobody told and it was found.</summary>
    public Guid? EventId { get; set; }

    public string? EventType { get; set; }

    /// <summary>The day of the record: that is where it would be booked.</summary>
    public DateOnly Date { get; set; }

    /// <summary>The day its tax counts, as <see cref="JournalEntry.TaxDay"/>.</summary>
    public DateOnly TaxDay { get; set; }

    public string? ReferenceType { get; set; }

    public Guid? ReferenceId { get; set; }

    public string? ReferenceLabel { get; set; }

    public string Text { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    public string Currency { get; set; } = string.Empty;

    public LedgerGapCode Reason { get; set; }

    /// <summary>What is missing (<see cref="LedgerGap.Key"/>).</summary>
    public string? Place { get; set; }

    public UnpostedState State { get; set; }

    /// <summary>When it was settled (UTC).</summary>
    public DateTime? ResolvedAt { get; set; }

    public string? Note { get; set; }

    /// <summary>The entry that has it now.</summary>
    public long? EntryId { get; set; }

    public JournalEntry? Entry { get; set; }
}
