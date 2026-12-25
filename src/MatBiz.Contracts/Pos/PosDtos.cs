using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Pos;

namespace MatBiz.Contracts.Pos;

/// <summary>A till.</summary>
public sealed record PosRegisterDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    public required string Name { get; init; }

    /// <summary>The short code, once per company: closings and signatures name it.</summary>
    public required string Code { get; init; }

    /// <summary>The location the goods leave from; null for the default one.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>Its name; null while the stock is off.</summary>
    public string? LocationName { get; init; }

    public bool IsActive { get; init; }

    /// <summary>The open shift; null when the till is closed.</summary>
    public Guid? OpenShiftId { get; init; }

    /// <summary>What was counted when the till was closed the last time: what lies in it now.</summary>
    public decimal? LastCounted { get; init; }
}

/// <summary>What a till is set up with.</summary>
public sealed record PosRegisterInput
{
    /// <summary>The id the client chose for a new till: the same call again answers with it.</summary>
    public Guid? Id { get; init; }

    public string? Name { get; init; }

    public string? Code { get; init; }

    public Guid? LocationId { get; init; }

    public bool IsActive { get; init; } = true;
}

/// <summary>A quick key: an item that is sold with one tap.</summary>
public sealed record PosKeyDto
{
    public required Guid Id { get; init; }

    public required Guid ItemId { get; init; }

    /// <summary>The text on the key; the name of the item without one of its own.</summary>
    public required string Label { get; init; }

    /// <summary>The text somebody gave it; null for the name of the item.</summary>
    public string? OwnLabel { get; init; }

    /// <summary>The group it stands in; null for none.</summary>
    public string? Group { get; init; }

    public int SortOrder { get; init; }

    /// <summary>Whether every till has it.</summary>
    public bool EveryRegister { get; init; }

    public string? ItemNumber { get; init; }

    /// <summary>The name of the item; null when it is gone.</summary>
    public string? ItemName { get; init; }

    /// <summary>The gross price for one; null when the item has none.</summary>
    public decimal? Price { get; init; }

    /// <summary>Whether the item can be sold here: it is there and in use, and no used goods.</summary>
    public bool IsSellable { get; init; }

    /// <summary>The file of its picture.</summary>
    public Guid? ImageFileId { get; init; }
}

/// <summary>A quick key as somebody sets it up.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Label">A text of its own; null for the name of the item.</param>
/// <param name="Group">The group; null for none.</param>
/// <param name="SortOrder">The place in the group.</param>
/// <param name="EveryRegister">Whether every till has it.</param>
public sealed record PosKeyInput(Guid ItemId, string? Label = null, string? Group = null, int SortOrder = 0, bool EveryRegister = false)
{
    /// <summary>The key as it is stored; null for a new one.</summary>
    public Guid? Id { get; init; }
}

/// <summary>All quick keys of a till: those not named are gone, also the ones every till had.</summary>
/// <param name="Keys">The keys.</param>
/// <param name="Revision">The revision of the till the caller saw.</param>
public sealed record PosKeysInput(IReadOnlyList<PosKeyInput> Keys, long? Revision = null);

/// <summary>A shift: from the opening of a till to its closing.</summary>
public sealed record PosShiftDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    public required Guid RegisterId { get; init; }

    public string RegisterName { get; init; } = string.Empty;

    public TillShiftState State { get; init; }

    public string Currency { get; init; } = string.Empty;

    /// <summary>When it was opened (UTC).</summary>
    public DateTime OpenedAt { get; init; }

    public string? OpenedBy { get; init; }

    public decimal OpeningCash { get; init; }

    /// <summary>When it was closed (UTC).</summary>
    public DateTime? ClosedAt { get; init; }

    public string? ClosedBy { get; init; }

    /// <summary>The number of the closing at this till, without gaps from 1; null while it is open.</summary>
    public long? ClosingNumber { get; init; }

    /// <summary>What was sold, less what was cancelled.</summary>
    public decimal Total { get; init; }

    /// <summary>What should lie in the drawer: now, or when it was closed.</summary>
    public decimal ExpectedCash { get; init; }

    public decimal? CountedCash { get; init; }

    /// <summary>What was counted less what was expected.</summary>
    public decimal? Difference { get; init; }

    /// <summary>How many sales, cancellations and moves of cash it has: who closes it says what they saw (<see cref="PosCloseInput.Entries"/>).</summary>
    public int Entries { get; init; }
}

/// <summary>What opens a shift.</summary>
/// <param name="OpeningCash">What lies in the drawer.</param>
/// <param name="Id">The id the client chose: the same call again opens nothing more.</param>
public sealed record PosOpenInput(decimal OpeningCash, Guid? Id = null);

/// <summary>What closes a shift.</summary>
/// <param name="CountedCash">What was counted in the drawer.</param>
/// <param name="Entries">How many sales, cancellations and moves of cash the one who counted saw; when more came since, the closing is refused (<c>shift_moved</c>). Null checks nothing.</param>
public sealed record PosCloseInput(decimal CountedCash, int? Entries = null);

/// <summary>Cash that is put into the drawer or taken out of it.</summary>
/// <param name="Kind">Which way.</param>
/// <param name="Amount">How much, more than 0.</param>
/// <param name="Reason">What for.</param>
/// <param name="Id">The id the client chose: the same call again moves nothing more.</param>
public sealed record PosCashInput(CashMoveKind Kind, decimal Amount, string? Reason, Guid? Id = null);

/// <summary>A move of cash.</summary>
/// <param name="Id">The move.</param>
/// <param name="Kind">Which way.</param>
/// <param name="Amount">How much.</param>
/// <param name="Reason">What for.</param>
/// <param name="At">When (UTC).</param>
/// <param name="By">Who.</param>
public sealed record PosCashDto(Guid Id, CashMoveKind Kind, decimal Amount, string Reason, DateTime At, string? By);

/// <summary>The sum of a way to pay in a report.</summary>
/// <param name="Kind">The way.</param>
/// <param name="Label">Its name.</param>
/// <param name="Count">How many payments.</param>
/// <param name="Amount">Their sum, less what went back.</param>
public sealed record PosTenderSumDto(TenderKind Kind, string Label, int Count, decimal Amount);

/// <summary>Net and tax of a tax case and rate.</summary>
/// <param name="TaxCase">The tax case.</param>
/// <param name="Label">Its name.</param>
/// <param name="Percent">The rate.</param>
/// <param name="Net">Net.</param>
/// <param name="Tax">Tax.</param>
/// <param name="Gross">Gross.</param>
public sealed record PosTaxDto(string TaxCase, string Label, decimal Percent, decimal Net, decimal Tax, decimal Gross);

/// <summary>What a shift took in: worked out while it is open, as it was written down once it is closed.</summary>
public sealed record PosShiftReportDto
{
    public required PosShiftDto Shift { get; init; }

    public int Sales { get; init; }

    public int Cancellations { get; init; }

    /// <summary>The number of the first receipt.</summary>
    public string? FirstNumber { get; init; }

    /// <summary>The number of the last receipt.</summary>
    public string? LastNumber { get; init; }

    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    /// <summary>What rounding to the coins of the country added.</summary>
    public decimal Rounding { get; init; }

    /// <summary>What was sold, less what was cancelled.</summary>
    public decimal Total { get; init; }

    public IReadOnlyList<PosTenderSumDto> Payments { get; init; } = [];

    public IReadOnlyList<PosTaxDto> Taxes { get; init; } = [];

    /// <summary>The cash of the sales, less what went back.</summary>
    public decimal CashSales { get; init; }

    public decimal Deposits { get; init; }

    public decimal Withdrawals { get; init; }

    public IReadOnlyList<PosCashDto> Moves { get; init; } = [];

    /// <summary>Whether receipts of the shift are only practice.</summary>
    public bool IsTraining { get; init; }
}

/// <summary>What is sold and how it is paid. Every figure comes from the server: a price is only named when somebody typed it.</summary>
public sealed record PosSaleInput
{
    public Guid RegisterId { get; init; }

    /// <summary>The customer; null for the one of the settings, or none.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>When the first item was taken (UTC); null for now.</summary>
    public DateTime? StartedAt { get; init; }

    /// <summary>What the customer was told to pay: when it is another amount now (a price changed), the sale is refused (<c>total_changed</c>). Null checks nothing.</summary>
    public decimal? Total { get; init; }

    public IReadOnlyList<PosSaleLineInput> Lines { get; init; } = [];

    public IReadOnlyList<PosTenderInput> Payments { get; init; } = [];
}

/// <summary>An item in a sale.</summary>
public sealed record PosSaleLineInput
{
    public Guid ItemId { get; init; }

    /// <summary>How many, more than 0.</summary>
    public decimal Quantity { get; init; } = 1m;

    /// <summary>A gross price somebody typed; null for the one of the item.</summary>
    public decimal? UnitPrice { get; init; }

    /// <summary>The discount in percent, 0 to 100.</summary>
    public decimal DiscountPercent { get; init; }

    /// <summary>What modules ask for at the line (serial numbers, batches), by the id of the extension.</summary>
    public IReadOnlyDictionary<string, JsonElement>? Extensions { get; init; }
}

/// <summary>Money somebody hands over.</summary>
/// <param name="Kind">How.</param>
/// <param name="Amount">How much; cash may be more than is asked for.</param>
/// <param name="Reference">The number of a voucher or a card slip.</param>
public sealed record PosTenderInput(TenderKind Kind, decimal Amount, string? Reference = null);

/// <summary>What a sale would be: nothing is saved and no number is used.</summary>
public sealed record PosQuoteDto
{
    public string Currency { get; init; } = string.Empty;

    /// <summary>The lines, in the order of the input.</summary>
    public IReadOnlyList<PosQuoteLineDto> Lines { get; init; } = [];

    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Rounding { get; init; }

    /// <summary>What is to be paid.</summary>
    public decimal Total { get; init; }

    public IReadOnlyList<PosTaxDto> Taxes { get; init; } = [];

    /// <summary>What the tax cases say on the receipt.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>What is still to be paid with the payments so far.</summary>
    public decimal Missing { get; init; }

    /// <summary>What goes back.</summary>
    public decimal Change { get; init; }

    /// <summary>What a customer is likely to hand over.</summary>
    public IReadOnlyList<decimal> Suggestions { get; init; } = [];

    /// <summary>Why the payments do not fit; null when they do or there are none.</summary>
    public string? PaymentProblem { get; init; }

    /// <summary>What stops the sale besides its lines.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    /// <summary>Whether the sale can be paid: nothing stops it but the money.</summary>
    public bool CanPay { get; init; }
}

/// <summary>A line of a quote.</summary>
public sealed record PosQuoteLineDto
{
    public Guid ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public required string Name { get; init; }

    public string? Unit { get; init; }

    public decimal Quantity { get; init; }

    public decimal UnitPrice { get; init; }

    /// <summary>Whether somebody typed the price.</summary>
    public bool IsTyped { get; init; }

    public decimal DiscountPercent { get; init; }

    public decimal TaxPercent { get; init; }

    public decimal Amount { get; init; }

    /// <summary>What modules ask for at the line, with its values.</summary>
    public IReadOnlyList<DocumentLineExtensionField> Fields { get; init; } = [];

    /// <summary>What stops the sale at this line.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];
}

/// <summary>A payment of a sale.</summary>
/// <param name="Kind">How.</param>
/// <param name="Label">Its name.</param>
/// <param name="Amount">What it pays of the sale; negative when it goes back.</param>
/// <param name="Given">What was handed over (cash: before the change).</param>
/// <param name="Reference">The number of a voucher or a card slip.</param>
public sealed record PosPaymentDto(TenderKind Kind, string Label, decimal Amount, decimal Given, string? Reference);

/// <summary>A sale in a list.</summary>
public record PosSaleListItem
{
    /// <summary>The sale, and its receipt among the documents.</summary>
    public required Guid Id { get; init; }

    public TillSaleKind Kind { get; init; }

    /// <summary>The number of the receipt.</summary>
    public required string Number { get; init; }

    public required Guid RegisterId { get; init; }

    public string RegisterName { get; init; } = string.Empty;

    public required Guid ShiftId { get; init; }

    public Guid? ContactId { get; init; }

    public string? ContactName { get; init; }

    /// <summary>When (UTC).</summary>
    public DateTime FinishedAt { get; init; }

    public required string Currency { get; init; }

    /// <summary>What was paid; negative for a cancellation.</summary>
    public decimal Total { get; init; }

    public IReadOnlyList<PosPaymentDto> Payments { get; init; } = [];

    /// <summary>The sale a cancellation takes back.</summary>
    public Guid? OriginalId { get; init; }

    public string? OriginalNumber { get; init; }

    /// <summary>The cancellation that took it back; null while it stands.</summary>
    public Guid? CancelledById { get; init; }

    public string? CancelledByNumber { get; init; }

    /// <summary>Whether the receipt says that it is only practice.</summary>
    public bool IsTraining { get; init; }
}

/// <summary>A sale with everything on its receipt.</summary>
public sealed record PosSaleDto : PosSaleListItem
{
    /// <summary>Who sold it.</summary>
    public string? Cashier { get; init; }

    /// <summary>When the first item was taken (UTC).</summary>
    public DateTime StartedAt { get; init; }

    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Rounding { get; init; }

    /// <summary>What was handed over.</summary>
    public decimal Tendered { get; init; }

    public decimal Change { get; init; }

    /// <summary>Why it was cancelled (at the cancellation).</summary>
    public string? Reason { get; init; }

    public IReadOnlyList<DocumentLineDto> Lines { get; init; } = [];

    public IReadOnlyList<PosTaxDto> Taxes { get; init; } = [];

    /// <summary>What the tax cases say on the receipt.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Whether its goods still wait to be booked in the stock.</summary>
    public bool StockPending { get; init; }

    /// <summary>Whether the one who reads may cancel it.</summary>
    public bool CanCancel { get; init; }
}

/// <summary>What cancels a sale.</summary>
/// <param name="Reason">Why.</param>
public sealed record PosCancelInput(string? Reason);
