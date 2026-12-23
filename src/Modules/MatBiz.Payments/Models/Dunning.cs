using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Payments.Business;

namespace MatBiz.Payments.Models;

/// <summary>A dunning level of the company (table <c>payments.DunningLevel</c>).</summary>
internal sealed class DunningLevel : CompanyEntity
{
    /// <summary>The longest name.</summary>
    public const int NameLength = 60;

    /// <summary>The longest text of a letter.</summary>
    public const int TextLength = 2000;

    /// <summary>Its place, from 1; once per company.</summary>
    public int Level { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>The days after the due date (first level) or after the letter before.</summary>
    public int DaysAfter { get; set; }

    public decimal Fee { get; set; }

    public bool ChargeInterest { get; set; }

    /// <summary>The days to pay its letter gives.</summary>
    public int PaymentDays { get; set; }

    /// <summary>The key of the mail template.</summary>
    public string MailTemplate { get; set; } = string.Empty;

    /// <summary>The text of the letter; null for the text of MatBiz.</summary>
    public string? Text { get; set; }
}

/// <summary>
/// A dunning letter (table <c>payments.DunningNotice</c>): one per contact and run, final with its number. Only what happens to its PDF and its mail is written
/// later.
/// </summary>
internal sealed class DunningNotice : CompanyEntity
{
    /// <summary>The longest number.</summary>
    public const int NumberLength = 60;

    public string Number { get; set; } = string.Empty;

    [NoAudit]
    public Guid? ContactAppId { get; set; }

    [AuditRight(PaymentScope.ReadContacts)]
    public string? ContactNumber { get; set; }

    [AuditRight(PaymentScope.ReadContacts)]
    public string? ContactName { get; set; }

    public DateOnly NoticeDate { get; set; }

    public int Level { get; set; }

    public string LevelName { get; set; } = string.Empty;

    public string Currency { get; set; } = string.Empty;

    /// <summary>What it asks for of the invoices.</summary>
    [AuditRight(PaymentScope.ReadInvoices)]
    public decimal Open { get; set; }

    /// <summary>The credit of the contact that was taken off.</summary>
    [AuditRight(PaymentScope.ReadInvoices)]
    public decimal Credit { get; set; }

    public decimal Fee { get; set; }

    [AuditRight(PaymentScope.ReadInvoices)]
    public decimal Interest { get; set; }

    [AuditRight(PaymentScope.ReadInvoices)]
    public decimal Total { get; set; }

    public DateOnly PayUntil { get; set; }

    /// <summary>What the PDF is made from, as it was when the number was given (<c>jsonb</c>): the same letter when it has to be made again.</summary>
    [NoAudit]
    public string Letter { get; set; } = "{}";

    /// <summary>The PDF in the file service; null until it is stored.</summary>
    [NoAudit]
    public Guid? FileAppId { get; set; }

    /// <summary>The key of the mail template of its level.</summary>
    [NoAudit]
    public string MailTemplate { get; set; } = string.Empty;

    /// <summary>The mail that carries it; null for none.</summary>
    [NoAudit]
    public Guid? MailAppId { get; set; }

    /// <summary>Where the mail stands.</summary>
    public DunningMailState MailState { get; set; }

    /// <summary>The address the mail goes to.</summary>
    [AuditRight(PaymentScope.ReadContacts)]
    public string? MailTo { get; set; }

    /// <summary>How often a mail was asked for: the key of the next one, so no click sends the same twice.</summary>
    [NoAudit]
    public int MailCount { get; set; }

    public List<DunningNoticeItem> Items { get; } = [];
}

/// <summary>An invoice in a dunning letter (table <c>payments.DunningNoticeItem</c>).</summary>
internal sealed class DunningNoticeItem : CompanyEntity, IAuditChild, INotInChangeLog
{
    public long DunningNoticeId { get; set; }

    public DunningNotice DunningNotice { get; set; } = null!;

    public long OpenItemId { get; set; }

    public OpenItem OpenItem { get; set; } = null!;

    /// <summary>The level the item got.</summary>
    public int Level { get; set; }

    public string LevelName { get; set; } = string.Empty;

    /// <summary>What was asked for of it.</summary>
    [AuditRight(PaymentScope.ReadInvoices)]
    public decimal Open { get; set; }

    [AuditRight(PaymentScope.ReadInvoices)]
    public decimal Interest { get; set; }

    public RecordRef AuditRoot => new(PaymentsNames.NoticeRecord, DunningNotice.AppId);
}

/// <summary>A dunning block (table <c>payments.DunningBlock</c>): of a contact or of one item. Lifting it deletes the row.</summary>
internal sealed class DunningBlock : CompanyEntity
{
    /// <summary>The longest reason.</summary>
    public const int ReasonLength = 300;

    /// <summary>The contact; null for a block of an item.</summary>
    public Guid? ContactAppId { get; set; }

    /// <summary>The item; null for a block of a contact.</summary>
    public long? OpenItemId { get; set; }

    public OpenItem? OpenItem { get; set; }

    /// <summary>The last day it holds; null until it is lifted.</summary>
    public DateOnly? Until { get; set; }

    public string Reason { get; set; } = string.Empty;
}
