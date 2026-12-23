namespace MatBiz.Contracts.Invoicing;

/// <summary>
/// The document types of the module invoicing (V-09): their ids, states and actions by name, for other modules and clients that never reference
/// <c>MatBiz.Invoicing</c>. Both are read and written through <c>IDocuments</c> (or their API). A credit note is the counter document of an invoice and
/// never written on its own; its <c>DocumentKind</c> says whether it takes back all of it (<c>Cancellation</c>) or chosen quantities (<c>Correction</c>).
/// </summary>
public static class InvoicingDocuments
{
    /// <summary>The document type (and kind of record) of an invoice.</summary>
    public const string Invoice = "invoicing.invoice";

    /// <summary>The document type (and kind of record) of a credit note, also of the one that cancels an invoice.</summary>
    public const string CreditNote = "invoicing.creditNote";
}

/// <summary>The states of an invoice (a credit note has <see cref="Draft"/>, <see cref="Issued"/> and <see cref="Cancelled"/> only).</summary>
public static class InvoiceStates
{
    /// <summary>Being written: no number yet, everything can be changed.</summary>
    public const string Draft = "draft";

    /// <summary>Issued and fixed; nothing is paid.</summary>
    public const string Issued = "issued";

    /// <summary>A part is paid.</summary>
    public const string PartiallyPaid = "partiallyPaid";

    /// <summary>Nothing is open any more.</summary>
    public const string Paid = "paid";

    /// <summary>Taken back completely with credit notes.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>The states in which something of an invoice is still open.</summary>
    public static IReadOnlyList<string> Open { get; } = [Issued, PartiallyPaid];
}

/// <summary>The actions of an invoice; a credit note has <see cref="Issue"/> only, for an issued one is final.</summary>
public static class InvoiceActions
{
    /// <summary>Draft to issued: number, hash, PDF and e-invoice.</summary>
    public const string Issue = "issue";

    /// <summary>Takes back everything not credited yet with a credit note that is issued at once (needs a reason).</summary>
    public const string Cancel = "cancel";
}
