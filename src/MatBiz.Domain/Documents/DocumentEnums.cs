using System.Text.Json.Serialization;

namespace MatBiz.Domain.Documents;

/// <summary>What a document is in its chain: a regular one, the full counter document of one (cancellation) or a partial one (correction). Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DocumentKind>))]
public enum DocumentKind
{
    /// <summary>A document of its own (an invoice, a quote).</summary>
    Regular,

    /// <summary>Takes back every line of a regular document with negated quantities (Storno).</summary>
    Cancellation,

    /// <summary>Takes back some quantities of a regular document (Rechnungskorrektur, partial credit note).</summary>
    Correction,
}

/// <summary>
/// Where a document stands in its life: a draft (changeable, deletable), issued (fixed with number and hash; only its state fields change) or
/// cancelled (issued and taken back). Every state of a document type belongs to one phase. Stored and sent as text.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<DocumentPhase>))]
public enum DocumentPhase
{
    Draft,
    Issued,
    Cancelled,
}

/// <summary>What a transition of a document type does besides changing the state. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DocumentEffect>))]
public enum DocumentEffect
{
    /// <summary>Only the state changes; the phase stays.</summary>
    None,

    /// <summary>Fixes a draft: snapshot of the seller, number (when the type numbers at issue), hash; the document never changes again.</summary>
    Issue,

    /// <summary>Takes a document out of use, a draft or an issued one (an order withdrawn); its content and its number stay.</summary>
    Cancel,

    /// <summary>
    /// Takes an issued document back with a counter document over everything still open, issued in the same transaction with a number of its own
    /// (an invoice is cancelled, V-09): afterwards the document is cancelled, and whatever was taken from the documents before it is free again.
    /// </summary>
    Counter,
}

/// <summary>When a document type takes its number. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<NumberAt>))]
public enum NumberAt
{
    /// <summary>At issue, gapless in the transaction of the issue (invoices, credit notes, corrections, the default).</summary>
    Issued,

    /// <summary>When the draft is created (quotes, orders); a deleted draft leaves a gap.</summary>
    Created,
}

/// <summary>A line of a document: an item or service with quantity and price, or a line of text without an amount. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DocumentLineKind>))]
public enum DocumentLineKind
{
    Item,
    Text,
}

/// <summary>How two documents are linked. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DocumentLinkKind>))]
public enum DocumentLinkKind
{
    /// <summary>The second document follows the first (quote → order → invoice) and took quantities from it.</summary>
    Successor,

    /// <summary>The second document takes the first back (cancellation, correction).</summary>
    Counter,
}

/// <summary>The colour a state is shown in (a badge of MatUi). Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DocumentTone>))]
public enum DocumentTone
{
    Neutral,
    Info,
    Success,
    Warning,
    Danger,
}
