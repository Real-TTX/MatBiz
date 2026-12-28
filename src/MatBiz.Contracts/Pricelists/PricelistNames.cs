namespace MatBiz.Contracts.Pricelists;

/// <summary>The rights of the module <c>pricelists</c>.</summary>
public static class PricelistRights
{
    /// <summary>Reading price lists, their prices and whom they are for, and where goods lie.</summary>
    public const string Read = "pricelists.read";

    /// <summary>Changing price lists, their prices and assignments, and importing them.</summary>
    public const string Write = "pricelists.write";

    /// <summary>Seeing and setting the credit limit and the delivery block of customers.</summary>
    public const string Credit = "pricelists.credit";

    /// <summary>Confirming an order the credit limit or a delivery block refuses.</summary>
    public const string OverrideLimit = "pricelists.override_limit";

    /// <summary>Changing the storage bins and which item lies where.</summary>
    public const string Bins = "pricelists.bins";

    /// <summary>Exporting the prices of a list.</summary>
    public const string Export = "pricelists.export";
}

/// <summary>The other names clients and modules use.</summary>
public static class PricelistNames
{
    /// <summary>The kind of record of a price list.</summary>
    public const string ListRecord = "pricelists.list";

    /// <summary>The kind of record of a storage bin.</summary>
    public const string BinRecord = "pricelists.bin";

    /// <summary>The import and export of the prices of the lists.</summary>
    public const string LinesTransfer = "pricelists.lines";

    /// <summary>The source of a price from a price list (<c>PriceOffer.Source</c>, <see cref="PriceQuoteDto.Source"/>).</summary>
    public const string PriceSource = "pricelists.list";
}

/// <summary>The codes an order gets because of the credit of its customer (<c>DocumentProblemDto.Code</c>).</summary>
public static class CreditProblems
{
    /// <summary>With the order the customer is over the credit limit.</summary>
    public const string LimitExceeded = "credit_limit_exceeded";

    /// <summary>Nothing is delivered to the customer.</summary>
    public const string DeliveryBlocked = "delivery_blocked";

    /// <summary>Whether the order is within the limit is not known: something is missing in the sum.</summary>
    public const string Unknown = "credit_unknown";
}

/// <summary>The values of the setting <c>pricelists.creditLimitMode</c>.</summary>
public static class CreditLimitModes
{
    /// <summary>An order over the limit shows a hint.</summary>
    public const string Warn = "warn";

    /// <summary>An order over the limit is not confirmed, but for whoever may override it.</summary>
    public const string Block = "block";

    /// <summary>The limit is not checked; a delivery block shows a hint.</summary>
    public const string Off = "off";
}
