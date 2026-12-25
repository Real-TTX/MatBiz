namespace MatBiz.Contracts.Used;

/// <summary>The rights of the module <c>used</c>.</summary>
public static class UsedRights
{
    /// <summary>Reading condition, serial number and state of used goods; never what they cost.</summary>
    public const string Read = "used.read";

    /// <summary>Changing what is known of a piece.</summary>
    public const string Write = "used.write";

    /// <summary>Writing, issuing and cancelling purchase vouchers.</summary>
    public const string Voucher = "used.voucher";

    /// <summary>Seeing purchase prices, vouchers and margins of used goods.</summary>
    public const string Margin = "used.margin";
}

/// <summary>
/// The document type of the module <c>used</c>: what a piece was bought for, from whom and when. It is written through <c>IDocuments</c> like every other document;
/// whoever reads one needs <see cref="UsedRights.Margin"/>, for it is all about purchase prices.
/// </summary>
public static class UsedDocuments
{
    /// <summary>The document type (and kind of record) of a purchase voucher.</summary>
    public const string Voucher = "used.voucher";

    /// <summary>The field that says whether the seller is a private person (yes or no).</summary>
    public const string SellerIsPrivate = "sellerIsPrivate";

    /// <summary>The field with what the seller declares and signs.</summary>
    public const string Declaration = "declaration";
}

/// <summary>The states of a purchase voucher.</summary>
public static class VoucherStates
{
    /// <summary>Being written: no number yet, no piece has its price.</summary>
    public const string Draft = "draft";

    /// <summary>Issued: numbered and fixed, the pieces have their purchase price.</summary>
    public const string Issued = "issued";

    /// <summary>Taken back: the pieces have the purchase price from before.</summary>
    public const string Cancelled = "cancelled";
}

/// <summary>The actions of a purchase voucher.</summary>
public static class VoucherActions
{
    /// <summary>Draft to issued.</summary>
    public const string Issue = "issue";

    /// <summary>Issued to cancelled, with a reason.</summary>
    public const string Cancel = "cancel";
}

/// <summary>The other names clients and modules use.</summary>
public static class UsedNames
{
    /// <summary>The value list of the conditions.</summary>
    public const string ConditionLookup = "used.condition";

    /// <summary>The kind of record of a piece; its id is that of the item.</summary>
    public const string ItemRecord = "used.item";

    /// <summary>The page of the margins; it takes <c>period</c> (<c>month</c>, <c>quarter</c>, <c>year</c>), <c>from</c> and <c>by</c>.</summary>
    public const string MarginPage = "/used/Margins";

    /// <summary>The extension of the lines of sales documents: condition and serial number as they stood when the document was written.</summary>
    public const string PieceExtension = "used.piece";

    /// <summary>The serial number in the data of <see cref="PieceExtension"/>: text, missing when the piece has none.</summary>
    public const string PieceSerial = "serialNumber";
}
