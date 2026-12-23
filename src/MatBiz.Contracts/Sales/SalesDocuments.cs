using MatBiz.Contracts.Documents;

namespace MatBiz.Contracts.Sales;

/// <summary>
/// The document types of the module sales (V-06): their ids, states, actions and fields by name, for other modules and clients that never
/// reference <c>MatBiz.Sales</c>. Both are read and written through <c>IDocuments</c> (or their API); there is no other place they are stored in.
/// </summary>
public static class SalesDocuments
{
    /// <summary>The document type (and kind of record) of a quote.</summary>
    public const string Quote = "sales.quote";

    /// <summary>The document type (and kind of record) of an order.</summary>
    public const string Order = "sales.order";

    /// <summary>The document type (and kind of record) of a delivery note (W-02). It carries no prices, for nobody.</summary>
    public const string Delivery = "sales.delivery";

    /// <summary>The field of the head of an order for the day the customer wants it (a date, <c>DocumentDto.Fields</c>).</summary>
    public const string DeliveryDate = "deliveryDate";

    /// <summary>The field of the head of a delivery note for the way it goes (a text).</summary>
    public const string ShippingMethod = "shippingMethod";

    /// <summary>The field of the head of a delivery note for the number of the parcel (a text).</summary>
    public const string TrackingNumber = "trackingNumber";

    /// <summary>The field of the head of a delivery note for the number of packages (a number).</summary>
    public const string Packages = "packages";

    /// <summary>The field of the head of a delivery note for its weight in kilograms (a number).</summary>
    public const string Weight = "weight";
}

/// <summary>What <c>POST quotes/{appId}/order</c> takes: nothing for everything that is open, or lines of the quote with their quantities.</summary>
/// <param name="Lines">The lines of the quote and how much of each; null or empty for everything still open.</param>
/// <param name="Id">The id the order gets, chosen by the client: asked twice with the same id, the first order is answered again.</param>
public sealed record QuoteToOrderInput(IReadOnlyList<SuccessorLineInput>? Lines = null, Guid? Id = null);

/// <summary>The states of a quote.</summary>
public static class QuoteStates
{
    /// <summary>Being written: it has its number and can still be changed.</summary>
    public const string Draft = "draft";

    /// <summary>The customer has it; it is fixed.</summary>
    public const string Sent = "sent";

    /// <summary>The customer said yes.</summary>
    public const string Accepted = "accepted";

    /// <summary>The customer said no.</summary>
    public const string Rejected = "rejected";
}

/// <summary>The actions of a quote.</summary>
public static class QuoteActions
{
    /// <summary>Draft to sent: fixes the quote.</summary>
    public const string Send = "send";

    /// <summary>Sent to accepted.</summary>
    public const string Accept = "accept";

    /// <summary>Sent to rejected (a reason may be given).</summary>
    public const string Reject = "reject";
}

/// <summary>The states of an order.</summary>
public static class OrderStates
{
    /// <summary>Being written: it has its number and can still be changed.</summary>
    public const string Open = "open";

    /// <summary>Agreed with the customer; it is fixed.</summary>
    public const string Confirmed = "confirmed";

    /// <summary>A part of it is delivered (W-02); its delivery notes set this state, no action does.</summary>
    public const string PartlyDelivered = "partlyDelivered";

    /// <summary>Everything is delivered (W-02); its delivery notes set this state, no action does.</summary>
    public const string Delivered = "delivered";

    /// <summary>Done.</summary>
    public const string Completed = "completed";

    /// <summary>Given up, before or after it was confirmed.</summary>
    public const string Cancelled = "cancelled";
}

/// <summary>The actions of an order.</summary>
public static class OrderActions
{
    /// <summary>Open to confirmed: fixes the order.</summary>
    public const string Confirm = "confirm";

    /// <summary>Confirmed, partly delivered or delivered to completed.</summary>
    public const string Complete = "complete";

    /// <summary>Open or confirmed to cancelled (needs a reason).</summary>
    public const string Cancel = "cancel";
}

/// <summary>The states of a delivery note.</summary>
public static class DeliveryStates
{
    /// <summary>Being written: it can still be changed.</summary>
    public const string Draft = "draft";

    /// <summary>The goods are on their way; it is fixed.</summary>
    public const string Issued = "issued";

    /// <summary>Taken back: its quantities are open again on the order.</summary>
    public const string Cancelled = "cancelled";
}

/// <summary>The actions of a delivery note.</summary>
public static class DeliveryActions
{
    /// <summary>Draft to issued: fixes the delivery note and gives it its number.</summary>
    public const string Issue = "issue";

    /// <summary>Issued to cancelled (needs a reason).</summary>
    public const string Cancel = "cancel";
}
