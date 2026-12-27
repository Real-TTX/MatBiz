namespace MatBiz.Contracts.Purchasing;

/// <summary>The document types of the module <c>purchasing</c> (W-03, W-04) and the keys of their fields.</summary>
public static class PurchasingDocuments
{
    /// <summary>A purchase order: numbered and fixed when it is placed.</summary>
    public const string Order = "purchasing.order";

    /// <summary>A goods receipt: made from one purchase order, without prices for everybody.</summary>
    public const string Receipt = "purchasing.receipt";

    /// <summary>An invoice of a supplier (W-04): numbered and fixed when it is approved.</summary>
    public const string Invoice = "purchasing.invoice";

    /// <summary>
    /// A credit note of a supplier: a paper of its own, or the document that takes an approved invoice back. Its amounts and quantities are negative.
    /// </summary>
    public const string CreditNote = "purchasing.creditNote";

    /// <summary>The field of an order: the day the goods are expected (<c>yyyy-MM-dd</c>).</summary>
    public const string ExpectedDate = "expectedDate";

    /// <summary>The field of an order: the supplier's own number for it.</summary>
    public const string SupplierReference = "supplierReference";

    /// <summary>The field of an order: our customer number at the supplier (<see cref="SupplierProfileDto.CustomerAccount"/>).</summary>
    public const string CustomerAccount = "customerAccount";

    /// <summary>The field of an order: where the supplier sends the goods.</summary>
    public const string DeliveryAddress = "deliveryAddress";

    /// <summary>The field of a line of an order: the number the supplier has for the item.</summary>
    public const string SupplierSku = "supplierSku";

    /// <summary>The field of a goods receipt: the number on the supplier's delivery note.</summary>
    public const string DeliveryNote = "deliveryNote";

    /// <summary>The field of a goods receipt: the location of the stock the goods go to (its id); empty for the default one.</summary>
    public const string Location = "location";

    /// <summary>The field of an invoice and a credit note: the number the supplier gave it.</summary>
    public const string ExternalNumber = "externalNumber";

    /// <summary>The field of an invoice and a credit note: the day it came in (<c>yyyy-MM-dd</c>).</summary>
    public const string ReceivedDate = "receivedDate";

    /// <summary>
    /// The field of an invoice and a credit note that was approved after the month it came in was closed (S-03): the day of the approval, on which it is booked. MatBiz writes it, nobody else;
    /// <see cref="ReceivedDate"/> stays as it was.
    /// </summary>
    public const string BookedDate = "bookedDate";

    /// <summary>The field of an invoice and a credit note: the number of our order as the supplier wrote it.</summary>
    public const string OrderReference = "orderReference";

    /// <summary>The field of a credit note: the number of the invoice it corrects, as the supplier wrote it.</summary>
    public const string InvoiceReference = "invoiceReference";

    /// <summary>The field of an invoice and a credit note: the account it asks to pay to (an IBAN).</summary>
    public const string Iban = "iban";

    /// <summary>The field of an invoice and a credit note: how it came in (<see cref="InvoiceSources"/>); empty when it was written by hand.</summary>
    public const string SourceFormat = "sourceFormat";

    /// <summary>The field of an invoice and a credit note: the file as it came in (its id); empty when there was none.</summary>
    public const string OriginalFileId = "originalFileId";

    /// <summary>The field of an invoice and a credit note: the SHA-256 of that file (64 hexadecimal digits, lower case).</summary>
    public const string OriginalHash = "originalHash";

    /// <summary>
    /// The field of an invoice and a credit note: whose its days to pay are. <c>paper</c>: they stand on the paper or were typed; a number: so many days were
    /// proposed from what is agreed with the supplier, another supplier replaces them; empty: nobody named any.
    /// </summary>
    public const string TermsFrom = "termsFrom";

    /// <summary>The field of a line of an invoice and a credit note: what the money was spent on, a key of the value list <c>purchasing.costCategory</c>.</summary>
    public const string CostCategory = "costCategory";
}

/// <summary>How an invoice of a supplier came in (<see cref="PurchasingDocuments.SourceFormat"/>).</summary>
public static class InvoiceSources
{
    /// <summary>An e-invoice as an XML file (XRechnung).</summary>
    public const string Xml = "xml";

    /// <summary>A PDF that carries its e-invoice as XML (ZUGFeRD, Factur-X).</summary>
    public const string PdfXml = "pdf-xml";

    /// <summary>A PDF without XML: what was read of it is a guess.</summary>
    public const string Pdf = "pdf";

    /// <summary>A file a connected recogniser read (InvoiceMesh).</summary>
    public const string Recognized = "recognized";

    /// <summary>A file nothing could be read of.</summary>
    public const string File = "file";
}

/// <summary>The states of an invoice and a credit note of a supplier. What is paid moves an approved one on; nobody sets those.</summary>
public static class PurchaseInvoiceStates
{
    /// <summary>Being checked: it came in, nothing is fixed.</summary>
    public const string Draft = "draft";

    /// <summary>Approved: numbered, fixed and to be paid.</summary>
    public const string Approved = "approved";

    /// <summary>A part is paid.</summary>
    public const string PartiallyPaid = "partiallyPaid";

    /// <summary>Nothing is open.</summary>
    public const string Paid = "paid";

    /// <summary>Refused before the approval, with a reason. The data and the file stay.</summary>
    public const string Rejected = "rejected";

    /// <summary>Taken back completely by credit notes.</summary>
    public const string Cancelled = "cancelled";
}

/// <summary>The actions of an invoice and a credit note of a supplier (<c>POST invoices/{id}/actions/{action}</c>).</summary>
public static class PurchaseInvoiceActions
{
    /// <summary>Approves it: number and content are fixed. A deviation needs a reason.</summary>
    public const string Approve = "approve";

    /// <summary>Refuses a draft; needs a reason.</summary>
    public const string Reject = "reject";

    /// <summary>Takes an approved invoice back with a credit note over everything still open; needs a reason.</summary>
    public const string Cancel = "cancel";
}

/// <summary>The states of a purchase order. Its goods receipts move it between the last three; nobody sets them.</summary>
public static class PurchaseOrderStates
{
    /// <summary>Being written.</summary>
    public const string Draft = "draft";

    /// <summary>Placed with the supplier; nothing came yet.</summary>
    public const string Ordered = "ordered";

    /// <summary>A part of the goods came.</summary>
    public const string PartiallyReceived = "partiallyReceived";

    /// <summary>Everything came.</summary>
    public const string Received = "received";

    /// <summary>Cancelled: nothing more is expected. What came stays.</summary>
    public const string Cancelled = "cancelled";
}

/// <summary>The actions of a purchase order (<c>POST orders/{id}/actions/{action}</c>).</summary>
public static class PurchaseOrderActions
{
    /// <summary>Places the order: number and content are fixed.</summary>
    public const string Place = "place";

    /// <summary>Cancels the order, or what is still expected of it; needs a reason.</summary>
    public const string Cancel = "cancel";
}

/// <summary>The states of a goods receipt.</summary>
public static class ReceiptStates
{
    /// <summary>Being checked: nothing is booked yet.</summary>
    public const string Draft = "draft";

    /// <summary>Booked: the goods are here.</summary>
    public const string Booked = "booked";

    /// <summary>Taken back: the quantities are open on the order again.</summary>
    public const string Reversed = "reversed";
}

/// <summary>The actions of a goods receipt.</summary>
public static class ReceiptActions
{
    /// <summary>Books the goods in.</summary>
    public const string Book = "book";

    /// <summary>Takes a booked goods receipt back; needs a reason.</summary>
    public const string Reverse = "reverse";
}

/// <summary>The rights of the module <c>purchasing</c> other modules ask about.</summary>
public static class PurchasingRights
{
    /// <summary>Reading orders and conditions, purchase prices included.</summary>
    public const string Read = "purchasing.read";

    /// <summary>Booking and taking back goods receipts; it shows no price.</summary>
    public const string Receive = "purchasing.receive";

    /// <summary>Reading the invoices of suppliers and what is open of them.</summary>
    public const string InvoicesRead = "purchasing.invoices.read";

    /// <summary>Capturing the invoices of suppliers.</summary>
    public const string InvoicesWrite = "purchasing.invoices.write";

    /// <summary>Approving, refusing and cancelling the invoices of suppliers.</summary>
    public const string InvoicesApprove = "purchasing.invoices.approve";

    /// <summary>Booking what was paid to suppliers.</summary>
    public const string InvoicesPay = "purchasing.invoices.pay";
}
