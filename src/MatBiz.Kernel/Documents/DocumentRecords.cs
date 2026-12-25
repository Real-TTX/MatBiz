using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Records;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Numbers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Documents;

/// <summary>
/// A document of any type (quote, order, delivery note, invoice, credit note, purchase order, incoming invoice), table <c>kernel.Document</c>
/// (V-04, ARCHITECTURE 5.2). Contact, addresses and seller are snapshots (jsonb); contact and items are referred to by their <c>AppId</c>
/// without a foreign key. Once its <see cref="Phase"/> is <see cref="DocumentPhase.Issued"/> or <see cref="DocumentPhase.Cancelled"/>, only
/// the state fields change (<see cref="DocumentGuard"/>).
/// </summary>
[RecordType(DocumentRecord.Type)]
internal sealed class Document : CompanyEntity, IAuditSelective
{
    /// <summary>What the audit log does not name of a document whose type shows no prices, and of its lines: who reads its history reads no price there either.</summary>
    internal static readonly System.Collections.Frozen.FrozenSet<string> PriceFields = System.Collections.Frozen.FrozenSet.ToFrozenSet(
    [
        nameof(Currency), nameof(PriceMode), nameof(TaxCase), nameof(ExemptionReason), nameof(DiscountPercent), nameof(DiscountAmount), nameof(DiscountLabel),
        nameof(PaymentTermDays), nameof(CashDiscountPercent), nameof(CashDiscountDays), nameof(LinesTotal), nameof(DiscountTotal), nameof(NetTotal),
        nameof(TaxTotal), nameof(GrossTotal), nameof(TaxLines), nameof(DocumentLine.UnitPrice), nameof(DocumentLine.Amount), nameof(DocumentLine.TaxCaseOwn),
        nameof(DocumentLine.RateClass), nameof(DocumentLine.TaxPercent), nameof(DocumentLine.TaxCategory), nameof(DocumentLine.TaxExemptionCode),
        nameof(DocumentLine.TaxNoteKey), nameof(DocumentLine.TaxSelfAssessed), nameof(Stated), nameof(DocumentLine.StatedAmount),
    ], StringComparer.Ordinal);

    public const int KeyLength = 100;

    public const int TextLength = 200;

    public string TypeId { get; set; } = string.Empty;

    public DocumentKind Kind { get; set; } = DocumentKind.Regular;

    public DocumentPhase Phase { get; set; } = DocumentPhase.Draft;

    public string State { get; set; } = string.Empty;

    public DateTime? StateChangedAt { get; set; }

    public string? StateReason { get; set; }

    public string? Number { get; set; }

    public string? NumberRange { get; set; }

    /// <summary>The counter <see cref="Number"/> was made of (R-07); null without a number and for documents from before it was stored.</summary>
    [NoAudit]
    public long? NumberCounter { get; set; }

    /// <summary>The period of that counter (<c>2026</c>, <c>2026-10</c>, empty for one that never starts again); null like <see cref="NumberCounter"/>.</summary>
    [NoAudit]
    public string? NumberPeriod { get; set; }

    public DateOnly DocumentDate { get; set; }

    public DateOnly? SupplyDate { get; set; }

    public DateOnly? SupplyDateTo { get; set; }

    public DateOnly? DueDate { get; set; }

    public DateOnly? ValidUntil { get; set; }

    public Guid? ContactAppId { get; set; }

    /// <summary>The name of the partner from <see cref="Contact"/>, for lists and the search (jsonb cannot be searched).</summary>
    public string? ContactName { get; set; }

    /// <summary>The snapshot of the partner (<c>DocumentPartyDto</c> as JSON).</summary>
    public string? Contact { get; set; }

    public string? BillingAddress { get; set; }

    public string? ShippingAddress { get; set; }

    /// <summary>The snapshot of the company (<c>DocumentSellerDto</c>), from the issue on.</summary>
    public string? Seller { get; set; }

    public string Currency { get; set; } = "EUR";

    public PriceMode PriceMode { get; set; } = PriceMode.Net;

    public string? TaxCase { get; set; }

    public string? ExemptionReason { get; set; }

    /// <summary>The e-invoice written at the issue (V-08); only a type with <c>SupportsEInvoice</c> has another than <c>None</c>.</summary>
    public EInvoiceFormat EInvoiceFormat { get; set; } = EInvoiceFormat.None;

    /// <summary>The buyer reference of the e-invoice (Leitweg-ID): the contact's by default, changeable at the document (V-08).</summary>
    public string? BuyerReference { get; set; }

    public decimal? DiscountPercent { get; set; }

    public decimal? DiscountAmount { get; set; }

    public string? DiscountLabel { get; set; }

    public int PaymentTermDays { get; set; }

    public decimal CashDiscountPercent { get; set; }

    public int CashDiscountDays { get; set; }

    public string? Reference { get; set; }

    public string? Subject { get; set; }

    public string? IntroText { get; set; }

    public string? ClosingText { get; set; }

    public string Language { get; set; } = "de";

    /// <summary>The fields of the document type (JSON object).</summary>
    public string? Fields { get; set; }

    /// <summary>The number the partner gave its own paper, from the field its type names (<see cref="DocumentTypeDefinition.PartnerNumberField"/>), for lists and the search.</summary>
    [NoAudit]
    public string? PartnerNumber { get; set; }

    /// <summary>The amounts the partner stated on its own paper (<c>StatedTotals</c> as JSON, W-04); null when the totals are worked out.</summary>
    public string? Stated { get; set; }

    /// <summary>
    /// The tax notes as the document was issued with them (<see cref="StoredTaxNote"/>s as JSON array, R-07); a counter document has those of its original from the start. Null for none, for other
    /// drafts and for documents from before they were stored.
    /// </summary>
    [NoAudit]
    public string? TaxNotes { get; set; }

    public decimal LinesTotal { get; set; }

    public decimal DiscountTotal { get; set; }

    public decimal NetTotal { get; set; }

    public decimal TaxTotal { get; set; }

    public decimal GrossTotal { get; set; }

    /// <summary>The tax lines (<c>TaxLine</c>s as JSON array).</summary>
    public string TaxLines { get; set; } = "[]";

    public Guid? CounterOfAppId { get; set; }

    public DateTime? IssuedAt { get; set; }

    public long? IssuedBy { get; set; }

    public string? ContentHash { get; set; }

    public DateOnly? FirstSentDate { get; set; }

    public DateOnly? LastSentDate { get; set; }

    public List<DocumentLine> Lines { get; set; } = [];

    /// <summary>Whether the document is fixed: issued or cancelled.</summary>
    public bool IsFixed => Phase != DocumentPhase.Draft;

    /// <summary>Whether the audit log names no prices of its type (<see cref="DocumentTypeDefinition.PricesAudited"/>); no column, the service says it when it makes or loads the document.</summary>
    internal bool WithoutPrices { get; set; }

    /// <summary>It went to the customer on <paramref name="day"/>: the first and the last day of it, state fields that are not in the hash.</summary>
    internal void SetSent(DateOnly day)
    {
        FirstSentDate = FirstSentDate is { } first && first < day ? first : day;
        LastSentDate = LastSentDate is { } last && last > day ? last : day;
    }

    public bool IsAudited(string field) => !WithoutPrices || !PriceFields.Contains(field);
}

/// <summary>A tax note as it stands in <see cref="Document.TaxNotes"/>.</summary>
/// <param name="Key">The key of the note, the one the lines have.</param>
/// <param name="Language">The language of the document.</param>
/// <param name="Text">The wording.</param>
internal sealed record StoredTaxNote(string Key, string Language, string Text);

/// <summary>A line of a document, table <c>kernel.DocumentLine</c>: the tax decision is stored as a snapshot. Its changes show in the history of the document.</summary>
internal sealed class DocumentLine : CompanyEntity, IAuditChild, IAuditSelective, INotInChangeLog
{
    public long DocumentId { get; set; }

    public Document? Document { get; set; }

    public int Position { get; set; }

    public DocumentLineKind Kind { get; set; } = DocumentLineKind.Item;

    public Guid? ItemAppId { get; set; }

    public string? ItemNumber { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public decimal Quantity { get; set; }

    public string? Unit { get; set; }

    public decimal UnitPrice { get; set; }

    public decimal DiscountPercent { get; set; }

    /// <summary>The tax case of the decision (the line's own or the document's).</summary>
    public string? TaxCase { get; set; }

    /// <summary>Whether <see cref="TaxCase"/> was set at the line itself (else it follows the document).</summary>
    public bool TaxCaseOwn { get; set; }

    public string? RateClass { get; set; }

    public decimal TaxPercent { get; set; }

    public TaxCategory? TaxCategory { get; set; }

    public string? TaxExemptionCode { get; set; }

    public string? TaxNoteKey { get; set; }

    public bool TaxSelfAssessed { get; set; }

    public decimal Amount { get; set; }

    /// <summary>The amount the partner wrote for the line (W-04); null when it is worked out.</summary>
    public decimal? StatedAmount { get; set; }

    /// <summary>The line it was made from; a key, so the history does not show it.</summary>
    [NoAudit]
    public Guid? SourceLineAppId { get; set; }

    public string? Fields { get; set; }

    public string? Extensions { get; set; }

    public RecordRef AuditRoot => new(DocumentRecord.Type, Document?.AppId ?? Guid.Empty);

    public bool IsAudited(string field) => Document?.IsAudited(field) != false;

    /// <summary>The stored tax decision; null for a line of text or a line the engine could not decide.</summary>
    public TaxDecision? Decision =>
        Kind == DocumentLineKind.Item && TaxCase is not null && TaxCategory is { } category
            ? new TaxDecision(TaxCase, RateClass, TaxPercent, category, TaxExemptionCode, TaxNoteKey, TaxSelfAssessed)
            : null;
}

/// <summary>A link between two documents, table <c>kernel.DocumentLink</c>: a successor or a counter document. Deleted for real with a draft.</summary>
internal sealed class DocumentLink : BizEntity, ICompanyOwned, INotInChangeLog, INotAudited
{
    public long CompanyId { get; set; }

    public long FromDocumentId { get; set; }

    public long ToDocumentId { get; set; }

    public DocumentLinkKind Kind { get; set; }

    protected internal override long? ChangeLogCompanyId => CompanyId;
}

/// <summary>A payment term of a company, table <c>kernel.PaymentTerm</c>.</summary>
[RecordType(PaymentTermRecord.Type)]
internal sealed class PaymentTerm : CompanyEntity
{
    public const int NameLength = 100;

    public string Name { get; set; } = string.Empty;

    public int NetDays { get; set; }

    public decimal CashDiscountPercent { get; set; }

    public int CashDiscountDays { get; set; }

    public bool IsDefault { get; set; }

    public int SortOrder { get; set; }
}

/// <summary>The name of a document outside the database (change log, audit, attachments).</summary>
public static class DocumentRecord
{
    /// <summary><c>kernel.document</c>.</summary>
    public const string Type = "kernel.document";
}

/// <summary>The name of a payment term outside the database.</summary>
public static class PaymentTermRecord
{
    /// <summary><c>kernel.paymentTerm</c>.</summary>
    public const string Type = "kernel.paymentTerm";
}

internal sealed class DocumentConfiguration : IEntityTypeConfiguration<Document>
{
    public void Configure(EntityTypeBuilder<Document> builder)
    {
        builder.Property(x => x.TypeId).HasMaxLength(Document.KeyLength);
        builder.Property(x => x.State).HasMaxLength(Document.KeyLength);
        builder.Property(x => x.StateReason).HasMaxLength(1000);
        builder.Property(x => x.Number).HasMaxLength(Document.KeyLength);
        builder.Property(x => x.NumberRange).HasMaxLength(Document.KeyLength);
        builder.Property(x => x.NumberPeriod).HasMaxLength(NumberSequence.PeriodLength);
        builder.Property(x => x.TaxNotes).HasColumnType("jsonb");
        builder.Property(x => x.ContactName).HasMaxLength(Document.TextLength);
        builder.Property(x => x.Contact).HasColumnType("jsonb");
        builder.Property(x => x.BillingAddress).HasColumnType("jsonb");
        builder.Property(x => x.ShippingAddress).HasColumnType("jsonb");
        builder.Property(x => x.Seller).HasColumnType("jsonb");
        builder.Property(x => x.Currency).HasMaxLength(3);
        builder.Property(x => x.TaxCase).HasMaxLength(Document.KeyLength);
        builder.Property(x => x.ExemptionReason).HasMaxLength(1000);
        builder.Property(x => x.BuyerReference).HasMaxLength(EInvoiceFormats.BuyerReferenceLength);
        builder.Property(x => x.DiscountPercent).HasColumnType("numeric(5,2)");
        builder.Property(x => x.DiscountLabel).HasMaxLength(Document.TextLength);
        builder.Property(x => x.CashDiscountPercent).HasColumnType("numeric(5,2)");
        builder.Property(x => x.Reference).HasMaxLength(Document.TextLength);
        builder.Property(x => x.Subject).HasMaxLength(Document.TextLength);
        builder.Property(x => x.Language).HasMaxLength(10);
        builder.Property(x => x.Fields).HasColumnType("jsonb");
        builder.Property(x => x.PartnerNumber).HasMaxLength(Document.TextLength);
        builder.Property(x => x.Stated).HasColumnType("jsonb");
        builder.Property(x => x.TaxLines).HasColumnType("jsonb");
        builder.Property(x => x.ContentHash).HasMaxLength(64);

        // a number once per range and company, wherever it is set (a deleted draft keeps its number: it is never given again)
        builder.HasIndex(x => new { x.CompanyId, x.NumberRange, x.Number }).IsUnique().HasFilter("\"Number\" IS NOT NULL");
        builder.HasIndex(x => new { x.CompanyId, x.TypeId, x.State, x.DocumentDate });
        builder.HasIndex(x => new { x.CompanyId, x.ContactAppId });
        builder.HasIndex(x => x.CounterOfAppId);
        builder.Ignore(x => x.WithoutPrices);
        builder.HasMany(x => x.Lines).WithOne(x => x.Document).HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.ClientCascade);
    }
}

internal sealed class DocumentLineConfiguration : IEntityTypeConfiguration<DocumentLine>
{
    public void Configure(EntityTypeBuilder<DocumentLine> builder)
    {
        builder.Ignore(x => x.AuditRoot);
        builder.Ignore(x => x.Decision);
        builder.Property(x => x.ItemNumber).HasMaxLength(Document.KeyLength);
        builder.Property(x => x.Name).HasMaxLength(1000);
        builder.Property(x => x.Unit).HasMaxLength(40);
        builder.Property(x => x.Quantity).HasColumnType("numeric(14,3)");
        builder.Property(x => x.UnitPrice).HasColumnType("numeric(18,4)");
        builder.Property(x => x.DiscountPercent).HasColumnType("numeric(5,2)");
        builder.Property(x => x.TaxCase).HasMaxLength(Document.KeyLength);
        builder.Property(x => x.RateClass).HasMaxLength(Document.KeyLength);
        builder.Property(x => x.TaxPercent).HasColumnType("numeric(5,2)");
        builder.Property(x => x.TaxExemptionCode).HasMaxLength(Document.KeyLength);
        builder.Property(x => x.TaxNoteKey).HasMaxLength(Document.KeyLength);
        builder.Property(x => x.Fields).HasColumnType("jsonb");
        builder.Property(x => x.Extensions).HasColumnType("jsonb");
        builder.HasIndex(x => new { x.DocumentId, x.Position });
        builder.HasIndex(x => x.SourceLineAppId);
    }
}

internal sealed class DocumentLinkConfiguration : IEntityTypeConfiguration<DocumentLink>
{
    public void Configure(EntityTypeBuilder<DocumentLink> builder)
    {
        builder.HasIndex(x => new { x.FromDocumentId, x.ToDocumentId, x.Kind }).IsUnique();
        builder.HasIndex(x => x.ToDocumentId);
        builder.HasOne<Document>().WithMany().HasForeignKey(x => x.FromDocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Document>().WithMany().HasForeignKey(x => x.ToDocumentId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PaymentTermConfiguration : IEntityTypeConfiguration<PaymentTerm>
{
    public void Configure(EntityTypeBuilder<PaymentTerm> builder)
    {
        builder.Property(x => x.Name).HasMaxLength(PaymentTerm.NameLength);
        builder.Property(x => x.CashDiscountPercent).HasColumnType("numeric(5,2)");
    }
}
