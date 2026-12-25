using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Banking;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;

namespace MatBiz.Bank.Models;

/// <summary>A bank account whose movements are read (table <c>bank.BankAccount</c>). It is switched off, never deleted: its movements stay.</summary>
[RecordType(BankNames.AccountRecord)]
internal sealed class BankAccount : CompanyEntity
{
    /// <summary>The longest name.</summary>
    public const int NameLength = 200;

    /// <summary>The longest BIC.</summary>
    public const int BicLength = 11;

    public string Name { get; set; } = string.Empty;

    /// <summary>The IBAN without spaces, once per company; null until a person or a file names it.</summary>
    public string? Iban { get; set; }

    public string? Bic { get; set; }

    public string? BankName { get; set; }

    public string Currency { get; set; } = string.Empty;

    /// <summary>The closing balance of the newest file that named one.</summary>
    [NoAudit]
    public decimal? Balance { get; set; }

    [NoAudit]
    public DateOnly? BalanceDate { get; set; }

    /// <summary>The columns of the last CSV file with its headers (<c>jsonb</c>, a <c>KeptMapping</c>); null for none.</summary>
    [NoAudit]
    public string? CsvMapping { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>A statement file that was taken over (table <c>bank.BankImport</c>): a protocol, so it needs none of its own.</summary>
internal sealed class BankImport : CompanyEntity, INotAudited, INotInChangeLog
{
    public long BankAccountId { get; set; }

    public BankAccount BankAccount { get; set; } = null!;

    public BankStatementFormat Source { get; set; }

    public string? FileName { get; set; }

    /// <summary>The stored file; null when the installation does not take its kind.</summary>
    public Guid? FileId { get; set; }

    /// <summary>When it was taken over (UTC).</summary>
    public DateTime ImportDate { get; set; }

    public int Total { get; set; }

    public int Added { get; set; }

    public int Duplicates { get; set; }

    public int Matched { get; set; }
}

/// <summary>
/// A movement of an account (table <c>bank.BankTransaction</c>) as the bank wrote it: none of it is ever changed, and no movement is ever deleted. What changes is
/// where it stands: <see cref="State"/>, <see cref="Assigned"/>, how it was matched, and the note of one that is set aside.
/// </summary>
[RecordType(BankNames.TransactionRecord)]
internal sealed class BankTransaction : CompanyEntity
{
    /// <summary>The longest key against reading twice (<see cref="StatementDedup"/>).</summary>
    public const int ImportKeyLength = 200;

    /// <summary>The longest note.</summary>
    public const int NoteLength = 500;

    public long BankAccountId { get; set; }

    public BankAccount BankAccount { get; set; } = null!;

    public long BankImportId { get; set; }

    public BankImport BankImport { get; set; } = null!;

    public DateOnly BookingDate { get; set; }

    [NoAudit]
    public DateOnly? ValueDate { get; set; }

    /// <summary>Signed: money that came in is positive.</summary>
    public decimal Amount { get; set; }

    public string Currency { get; set; } = string.Empty;

    [NoAudit]
    public string? CounterpartyName { get; set; }

    [NoAudit]
    public string? CounterpartyIban { get; set; }

    [NoAudit]
    public string? Purpose { get; set; }

    [NoAudit]
    public string? EndToEndId { get; set; }

    /// <summary>What keeps it from being read twice; once per account.</summary>
    [NoAudit]
    public string ImportKey { get; set; } = string.Empty;

    /// <summary>The signed total of the batch it is a part of; null for a movement of its own. Another export may have only the total.</summary>
    [NoAudit]
    public decimal? BatchTotal { get; set; }

    /// <summary>
    /// When it was read, another import had a movement of the same day and amount, or the same batch in one sum or in its parts, which its file did not have: perhaps the same money,
    /// written differently. A person decides.
    /// </summary>
    [NoAudit]
    public bool MaybeTwice { get; set; }

    public BankTransactionState State { get; set; }

    /// <summary>What of it is assigned, without a sign: the sum of its allocations that stand.</summary>
    public decimal Assigned { get; set; }

    public bool MatchedAutomatically { get; set; }

    [NoAudit]
    public int? MatchScore { get; set; }

    public string? Note { get; set; }

    public List<BankAllocation> Allocations { get; } = [];
}

/// <summary>
/// What a movement paid (table <c>bank.BankAllocation</c>). Its <c>AppId</c> is the name under which the payment is booked, so the row is saved before the payment and
/// has everything needed to book it: without <see cref="PaymentId"/> the booking is under way, and whoever comes next repeats it under the same name.
/// </summary>
internal sealed class BankAllocation : CompanyEntity, IAuditChild, INotInChangeLog
{
    /// <summary>The longest number of a document.</summary>
    public const int NumberLength = 60;

    /// <summary>The longest reason.</summary>
    public const int ReasonLength = 300;

    public long BankTransactionId { get; set; }

    public BankTransaction BankTransaction { get; set; } = null!;

    public BankItemKind ItemKind { get; set; }

    /// <summary>The open item: of an invoice its item in <c>payments</c>, of a supplier invoice the document itself.</summary>
    [NoAudit]
    public Guid ItemId { get; set; }

    [NoAudit]
    public Guid DocumentId { get; set; }

    [NoAudit]
    public string? DocumentNumber { get; set; }

    /// <summary>The customer or supplier: who pays from this account is known next time.</summary>
    [NoAudit]
    public Guid? ContactId { get; set; }

    /// <summary>What of the movement went to the document.</summary>
    public decimal Amount { get; set; }

    /// <summary>The cash discount on top.</summary>
    public decimal Discount { get; set; }

    /// <summary>What of the movement stays as a credit of the customer at the payment.</summary>
    public decimal Credit { get; set; }

    /// <summary>The booking; null while it is under way.</summary>
    [NoAudit]
    public Guid? PaymentId { get; set; }

    /// <summary>It was taken back and counts no longer.</summary>
    public bool TakenBack { get; set; }

    /// <summary>Why it was taken back.</summary>
    public string? Reason { get; set; }

    public RecordRef AuditRoot => new(BankNames.TransactionRecord, BankTransaction.AppId);
}
