using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// The document types of what suppliers bill (W-04): the invoice and the credit note. Both are papers of somebody else: the amounts are those of the supplier,
/// its number is a field, our own number comes with the approval. Each takes the other back, so what is approved adds up to what was bought.
/// </summary>
public static class SupplierInvoiceTypes
{
    /// <summary>The pages of the invoices (the list has the credit notes too).</summary>
    public const string InvoicePages = "/purchasing/Invoices";

    /// <summary>The pages of a credit note.</summary>
    public const string CreditNotePages = "/purchasing/CreditNotes";

    /// <summary>The value list of what money is spent on (K-10).</summary>
    public const string CostCategories = "purchasing.costCategory";

    /// <summary>The value list of the ways to pay (K-10).</summary>
    public const string PaymentMethods = "purchasing.paymentMethod";

    /// <summary>The cost category of goods: the lines of items and of orders have it when nobody chose another one.</summary>
    public const string GoodsCategory = "goods";

    /// <summary>Both types.</summary>
    public static readonly IReadOnlyList<string> Ids = [PurchasingDocuments.Invoice, PurchasingDocuments.CreditNote];

    /// <summary>Whether <paramref name="typeId"/> is one of both.</summary>
    public static bool Is(string typeId) => typeId is PurchasingDocuments.Invoice or PurchasingDocuments.CreditNote;

    /// <summary>The pages of a type.</summary>
    public static string PagesOf(string typeId) => typeId == PurchasingDocuments.CreditNote ? CreditNotePages : InvoicePages;

    /// <summary>
    /// The document type of an invoice of a supplier: captured or read from its file, matched to orders and goods receipts, approved (numbered and fixed) and
    /// then paid. What is paid moves it on, never a person; a cancellation takes back what no credit note took back yet.
    /// </summary>
    public static DocumentTypeDefinition Invoice { get; } = Of(PurchasingDocuments.Invoice, PurchasingDocuments.CreditNote) with
    {
        ApiSegment = "invoices",
        NameKey = "purchasing.Invoice",
        TitleKey = "purchasing.Invoice",
        DefaultPattern = "ER-{YYYY}-{NNNN}",
        Predecessors = [PurchasingDocuments.Order, PurchasingDocuments.Receipt],
        PagePath = InvoicePages,
    };

    /// <summary>
    /// The document type of a credit note of a supplier: a paper of its own (its quantities are negative), or the document that takes an approved invoice back.
    /// </summary>
    public static DocumentTypeDefinition CreditNote { get; } = Of(PurchasingDocuments.CreditNote, PurchasingDocuments.Invoice) with
    {
        ApiSegment = "credit-notes",
        NameKey = "purchasing.CreditNote",
        TitleKey = "purchasing.CreditNote",
        DefaultPattern = "EG-{YYYY}-{NNNN}",
        TakesBack = true,
        Predecessors = [PurchasingDocuments.Order, PurchasingDocuments.Receipt],
        PagePath = CreditNotePages,
    };

    private static DocumentTypeDefinition Of(string id, string counter) => new()
    {
        Id = id,
        ApiSegment = "invoices",
        NameKey = string.Empty,
        TitleKey = string.Empty,
        DefaultPattern = string.Empty,
        ContactRole = "supplier",
        NumberRange = id,
        NumberAt = NumberAt.Issued,
        Direction = TaxDirection.Input,
        IsReceived = true,
        AllowOver = true,
        PartnerNumberField = PurchasingDocuments.ExternalNumber,
        BookingDateField = PurchasingDocuments.ReceivedDate,
        LateBookingField = PurchasingDocuments.BookedDate,
        CounterTypeId = counter,
        States =
        [
            new(PurchaseInvoiceStates.Draft, DocumentPhase.Draft, "purchasing.State.InReview"),
            new(PurchaseInvoiceStates.Approved, DocumentPhase.Issued, "purchasing.State.Approved", DocumentTone.Info),
            new(PurchaseInvoiceStates.PartiallyPaid, DocumentPhase.Issued, "purchasing.State.PartiallyPaid", DocumentTone.Warning),
            new(PurchaseInvoiceStates.Paid, DocumentPhase.Issued, "purchasing.State.Paid", DocumentTone.Success),
            new(PurchaseInvoiceStates.Rejected, DocumentPhase.Cancelled, "purchasing.State.Rejected", DocumentTone.Danger),
            new(PurchaseInvoiceStates.Cancelled, DocumentPhase.Cancelled, "purchasing.State.Cancelled", DocumentTone.Danger),
        ],
        Transitions =
        [
            new(PurchaseInvoiceActions.Approve, PurchaseInvoiceStates.Draft, PurchaseInvoiceStates.Approved, DocumentEffect.Issue, LabelKey: "purchasing.Action.Approve", OffersReason: true),
            new(PurchaseInvoiceActions.Reject, PurchaseInvoiceStates.Draft, PurchaseInvoiceStates.Rejected, DocumentEffect.Cancel, RequiresReason: true,
                Permission: PurchasingRights.InvoicesApprove, LabelKey: "purchasing.Action.Reject"),
            .. new[] { PurchaseInvoiceStates.Approved, PurchaseInvoiceStates.PartiallyPaid, PurchaseInvoiceStates.Paid }.Select(from =>
                new DocumentTransition(PurchaseInvoiceActions.Cancel, from, PurchaseInvoiceStates.Cancelled, DocumentEffect.Counter, RequiresReason: true, LabelKey: "purchasing.Action.TakeBack")),
        ],
        CancelledState = PurchaseInvoiceStates.Cancelled,
        Fields =
        [
            new(PurchasingDocuments.ExternalNumber, DocumentFieldType.Text, false, "purchasing.Field.ExternalNumber", OnlyThisDocument: true),
            new(PurchasingDocuments.ReceivedDate, DocumentFieldType.Date, false, "purchasing.Field.ReceivedDate", OnlyThisDocument: true),
            new(PurchasingDocuments.BookedDate, DocumentFieldType.Date, false, "purchasing.Field.BookedDate", OnlyThisDocument: true, Fixed: true),
            new(PurchasingDocuments.OrderReference, DocumentFieldType.Text, false, "purchasing.Field.OrderReference", OnlyThisDocument: true),
            new(PurchasingDocuments.InvoiceReference, DocumentFieldType.Text, false, "purchasing.Field.InvoiceReference", OnlyThisDocument: true),
            new(PurchasingDocuments.Iban, DocumentFieldType.Text, false, "purchasing.Field.Iban"),
            new(PurchasingDocuments.TermsFrom, DocumentFieldType.Text, false, "purchasing.Field.TermsFrom", Hidden: true),
            new(PurchasingDocuments.SourceFormat, DocumentFieldType.Text, false, "purchasing.Field.SourceFormat", OnlyThisDocument: true, Fixed: true),
            new(PurchasingDocuments.OriginalFileId, DocumentFieldType.Text, false, "purchasing.Field.OriginalFileId", OnlyThisDocument: true, Fixed: true),
            new(PurchasingDocuments.OriginalHash, DocumentFieldType.Text, false, "purchasing.Field.OriginalHash", OnlyThisDocument: true, Fixed: true),
        ],
        LineFields =
        [
            new(PurchasingDocuments.CostCategory, DocumentFieldType.Text, false, "purchasing.Column.CostCategory", Lookup: CostCategories),
            new(PurchasingDocuments.SupplierSku, DocumentFieldType.Text, false, "purchasing.Column.SupplierSku"),
        ],
        HasValidUntil = false,
        RecordType = id,
        ReadPermission = PurchasingRights.InvoicesRead,
        WritePermission = PurchasingRights.InvoicesWrite,
        IssuePermission = PurchasingRights.InvoicesApprove,
        DeletePermission = PurchasingRights.InvoicesWrite,
    };
}
