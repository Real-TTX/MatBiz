namespace MatBiz.Contracts.Purchasing;

/// <summary>The document types of the module <c>purchasing</c> (W-03) and the keys of their fields.</summary>
public static class PurchasingDocuments
{
    /// <summary>A purchase order: numbered and fixed when it is placed.</summary>
    public const string Order = "purchasing.order";

    /// <summary>A goods receipt: made from one purchase order, without prices for everybody.</summary>
    public const string Receipt = "purchasing.receipt";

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
}
