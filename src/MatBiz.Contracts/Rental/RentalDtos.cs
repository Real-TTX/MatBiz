using MatBiz.Domain.Rental;

namespace MatBiz.Contracts.Rental;

// The module "Vermietung" (id rental, E-12): units that are rented out, contracts with their lines, the deposit and what of the rent stands on which invoice. All prices are
// without tax. Days are whole days of the company's time zone, both ends included. What is null is not known: it is never taken for 0.

/// <summary>Something that is rented out: one piece, or several alike.</summary>
public sealed record RentalUnitDto
{
    /// <summary>The id of the unit (its <c>AppId</c>).</summary>
    public required Guid Id { get; init; }

    /// <summary>The revision: give it back when changing or deleting.</summary>
    public long Revision { get; init; }

    /// <summary>The number (<c>M-00001</c>), given by the server.</summary>
    public required string Number { get; init; }

    public required string Name { get; init; }

    /// <summary>The article of the module items its pieces are booked as in the stock; null for none.</summary>
    public Guid? ItemId { get; init; }

    /// <summary>The number and name of <see cref="ItemId"/> when the unit was saved last.</summary>
    public string? ItemName { get; init; }

    public string? SerialNumber { get; init; }

    /// <summary>How many pieces there are.</summary>
    public int Quantity { get; init; }

    /// <summary>How many of them cannot be rented out: damaged or missing.</summary>
    public int OutOfService { get; init; }

    /// <summary>What a piece costs a day without tax; 0 is free of charge.</summary>
    public decimal DayPrice { get; init; }

    /// <summary>What it costs for seven days; null for no price of its own.</summary>
    public decimal? WeekPrice { get; init; }

    /// <summary>What it costs for a month; null for no price of its own.</summary>
    public decimal? MonthPrice { get; init; }

    /// <summary>The deposit that is suggested for a piece; null for none said.</summary>
    public decimal? Deposit { get; init; }

    /// <summary>The currency of the company.</summary>
    public required string Currency { get; init; }

    /// <summary>In what condition it is.</summary>
    public string? Condition { get; init; }

    /// <summary>Whether it can be rented out; false for one that is blocked.</summary>
    public bool IsAvailable { get; init; }

    /// <summary>How many pieces are free today.</summary>
    public int FreeToday { get; init; }

    public string? Notes { get; init; }

    public DateTime Created { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>What makes a unit.</summary>
public sealed record RentalUnitInput
{
    /// <summary>The id the client chose for a new unit; null lets the server choose.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision the client saw; null does not check.</summary>
    public long? Revision { get; init; }

    public string? Name { get; init; }

    /// <summary>An article of the module items that is kept in the stock.</summary>
    public Guid? ItemId { get; init; }

    public string? SerialNumber { get; init; }

    /// <summary>How many pieces there are, 1 to 9999.</summary>
    public int Quantity { get; init; } = 1;

    /// <summary>How many of them cannot be rented out.</summary>
    public int OutOfService { get; init; }

    /// <summary>What a piece costs a day without tax; needed, 0 is free of charge.</summary>
    public decimal? DayPrice { get; init; }

    public decimal? WeekPrice { get; init; }

    public decimal? MonthPrice { get; init; }

    /// <summary>The deposit that is suggested for a piece; null says none, 0 that there is none.</summary>
    public decimal? Deposit { get; init; }

    public string? Condition { get; init; }

    public bool IsAvailable { get; init; } = true;

    public string? Notes { get; init; }
}

/// <summary>What is free between two days.</summary>
/// <param name="FromDate">The first day.</param>
/// <param name="ToDate">The last day.</param>
/// <param name="Units">The units, by their number.</param>
/// <param name="Total">How many units there are; more than <paramref name="Units"/> when only a page of them was asked for.</param>
public sealed record AvailabilityDto(DateOnly FromDate, DateOnly ToDate, IReadOnlyList<UnitAvailabilityDto> Units, int Total);

/// <summary>A unit in <see cref="AvailabilityDto"/>.</summary>
public sealed record UnitAvailabilityDto
{
    /// <summary>The unit.</summary>
    public required Guid Id { get; init; }

    public required string Number { get; init; }

    public required string Name { get; init; }

    public int Quantity { get; init; }

    public int OutOfService { get; init; }

    /// <summary>Whether it can be rented out; one that is blocked has nothing free.</summary>
    public bool IsAvailable { get; init; }

    /// <summary>How many pieces are free on every day asked for.</summary>
    public int Free { get; init; }

    /// <summary>The contracts that take pieces on these days, by their first day.</summary>
    public IReadOnlyList<UnitUseDto> Uses { get; init; } = [];
}

/// <summary>A contract that takes pieces of a unit.</summary>
public sealed record UnitUseDto
{
    /// <summary>The contract.</summary>
    public required Guid ContractId { get; init; }

    public required string ContractNumber { get; init; }

    public string? ContactName { get; init; }

    /// <summary>The first day the pieces are taken.</summary>
    public DateOnly FromDate { get; init; }

    /// <summary>The last day the pieces are taken; what is out and late is taken until today.</summary>
    public DateOnly ToDate { get; init; }

    public int Quantity { get; init; }

    /// <summary>Whether they were handed out.</summary>
    public bool IsOut { get; init; }

    /// <summary>Whether they should have been back.</summary>
    public bool IsLate { get; init; }
}

/// <summary>The address of the customer as the contract has it.</summary>
public sealed record RentalAddressDto(string? Addition, string? Street, string? PostalCode, string? City, string? CountryCode);

/// <summary>A rental contract. A list has it without its lines, the deposit and the notes.</summary>
public sealed record RentalContractDto
{
    /// <summary>The id of the contract (its <c>AppId</c>).</summary>
    public required Guid Id { get; init; }

    /// <summary>The revision: give it back when changing or deleting.</summary>
    public long Revision { get; init; }

    /// <summary>The number (<c>MV-2026-0001</c>), given by the server.</summary>
    public required string Number { get; init; }

    public RentalStatus Status { get; init; }

    /// <summary>The states that can follow now.</summary>
    public IReadOnlyList<RentalStatus> NextStatuses { get; init; } = [];

    /// <summary>The customer (a contact).</summary>
    public Guid ContactId { get; init; }

    /// <summary>The name of the customer; as long as the contract is a draft the one of now.</summary>
    public string? ContactName { get; init; }

    /// <summary>The address of the customer; null in a list.</summary>
    public RentalAddressDto? Address { get; init; }

    /// <summary>The first day of the first line; without lines the day asked for.</summary>
    public DateOnly FromDate { get; init; }

    /// <summary>The last day of the last line.</summary>
    public DateOnly ToDate { get; init; }

    public RentalCycle Cycle { get; init; }

    /// <summary>Whether something is out that should have been back.</summary>
    public bool IsLate { get; init; }

    /// <summary>How many lines there are.</summary>
    public int LineCount { get; init; }

    /// <summary>What all lines cost without tax for all of their days.</summary>
    public decimal Rent { get; init; }

    /// <summary>What of <see cref="Rent"/> stands on no invoice yet, whenever it is due.</summary>
    public decimal Unbilled { get; init; }

    /// <summary>The day until which everything is billed; null while nothing is.</summary>
    public DateOnly? BilledUntil { get; init; }

    /// <summary>The currency of the company.</summary>
    public required string Currency { get; init; }

    /// <summary>The deposit that was agreed; null takes <see cref="SuggestedDeposit"/>.</summary>
    public decimal? AgreedDeposit { get; init; }

    /// <summary>What the units suggest as a deposit; null when one of them says nothing.</summary>
    public decimal? SuggestedDeposit { get; init; }

    /// <summary>What of the deposit is held now.</summary>
    public decimal HeldDeposit { get; init; }

    /// <summary>
    /// Whether something that is billed was taken out of its invoice or draft: it counts as billed until somebody opens it again (<c>POST reopen</c>). False in a list and once the contract is closed.
    /// </summary>
    public bool HasMissing { get; init; }

    /// <summary>Why it was given up.</summary>
    public string? CancelReason { get; init; }

    public string? Notes { get; init; }

    /// <summary>The lines; empty in a list.</summary>
    public IReadOnlyList<RentalLineDto> Lines { get; init; } = [];

    /// <summary>What happened to the deposit; empty in a list.</summary>
    public IReadOnlyList<DepositDto> Deposits { get; init; } = [];

    /// <summary>What stands on invoices and their drafts; empty in a list and for who may not read invoices.</summary>
    public IReadOnlyList<RentalBillingDto> Billings { get; init; } = [];

    public DateTime Created { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>What makes a contract. Its lines have calls of their own once it exists (<see cref="RentalLineInput"/>).</summary>
public sealed record RentalContractInput
{
    /// <summary>The id the client chose for a new contract; null lets the server choose.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision the client saw; null does not check.</summary>
    public long? Revision { get; init; }

    /// <summary>The customer, a contact of the module contacts. Once units are held it stays.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>
    /// The first day; null for today, or as it was. When the contract starts on another day and stays as long as it was, all of its lines move by as many days. When its length changes,
    /// lines that start on its first day move with it, and one that would lie outside is refused (<c>period</c>).
    /// </summary>
    public DateOnly? FromDate { get; init; }

    /// <summary>The last day; null for <see cref="FromDate"/>, or as it was. When the length changes, lines that end on the last day of the contract move with it: so a contract is made longer.</summary>
    public DateOnly? ToDate { get; init; }

    /// <summary>When the rent is billed; null takes the setting <c>rental.defaultBillingCycle</c>, or leaves it as it was.</summary>
    public RentalCycle? Cycle { get; init; }

    /// <summary>The deposit that was agreed; null takes what the units suggest.</summary>
    public decimal? AgreedDeposit { get; init; }

    public string? Notes { get; init; }

    /// <summary>The lines of a new contract; a contract that exists refuses them (<c>lines_separate</c>).</summary>
    public IReadOnlyList<RentalLineInput>? Lines { get; init; }
}

/// <summary>A unit on a contract.</summary>
public sealed record RentalLineDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    /// <summary>The unit.</summary>
    public required Guid UnitId { get; init; }

    public required string UnitNumber { get; init; }

    public required string UnitName { get; init; }

    public int Quantity { get; init; }

    public DateOnly FromDate { get; init; }

    public DateOnly ToDate { get; init; }

    /// <summary>What a piece costs a day without tax, as the contract has it.</summary>
    public decimal DayPrice { get; init; }

    public decimal? WeekPrice { get; init; }

    public decimal? MonthPrice { get; init; }

    /// <summary>The deposit the unit suggested for a piece; null for none said.</summary>
    public decimal? Deposit { get; init; }

    /// <summary>What a piece costs for all of the days without tax.</summary>
    public decimal PiecePrice { get; init; }

    /// <summary>What the line costs without tax.</summary>
    public decimal Amount { get; init; }

    /// <summary>The day it was handed out; null while it was not.</summary>
    public DateOnly? HandedOutOn { get; init; }

    /// <summary>The day it came back; null while it did not.</summary>
    public DateOnly? ReturnedOn { get; init; }

    public RentalReturnState? ReturnState { get; init; }

    /// <summary>How many of the pieces are damaged or missing.</summary>
    public int AffectedQuantity { get; init; }

    public string? ReturnNote { get; init; }

    /// <summary>Whether it is out and should have been back.</summary>
    public bool IsLate { get; init; }

    /// <summary>The last day of it that stands on an invoice; null for none.</summary>
    public DateOnly? BilledUntil { get; init; }
}

/// <summary>What makes a line of a contract.</summary>
public sealed record RentalLineInput
{
    /// <summary>The id the client chose for a new line: one the contract has already is not made again. Null lets the server choose.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision of the line the client saw; null does not check.</summary>
    public long? Revision { get; init; }

    public Guid? UnitId { get; init; }

    public int Quantity { get; init; } = 1;

    /// <summary>The first day; null for the one of the contract.</summary>
    public DateOnly? FromDate { get; init; }

    /// <summary>The last day; null for the one of the contract.</summary>
    public DateOnly? ToDate { get; init; }
}

/// <summary>Hands out units of a contract.</summary>
/// <param name="LineIds">The lines; null for all that were not handed out.</param>
/// <param name="Revision">The revision that was read; null does not check.</param>
public sealed record HandOutInput(IReadOnlyList<Guid>? LineIds = null, long? Revision = null);

/// <summary>Takes back units of a contract.</summary>
public sealed record ReturnInput
{
    /// <summary>The revision of the contract the client saw; null does not check.</summary>
    public long? Revision { get; init; }

    /// <summary>The day they came back, not after today; null for today.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>
    /// The last day the rent is charged for; null for the day that was agreed, or the day they came back when that is later. A line that starts later is charged for its first day.
    /// </summary>
    public DateOnly? ChargeUntil { get; init; }

    /// <summary>What came back; null for all that is out, in order.</summary>
    public IReadOnlyList<ReturnLineInput>? Lines { get; init; }
}

/// <summary>How a line came back.</summary>
/// <param name="LineId">The line.</param>
/// <param name="State">In order, damaged or missing.</param>
/// <param name="AffectedQuantity">How many of its pieces are damaged or missing; null for all.</param>
/// <param name="Note">What was seen.</param>
/// <param name="Block">Whether damaged pieces cannot be rented out until somebody says so. Missing ones never can.</param>
public sealed record ReturnLineInput(Guid LineId, RentalReturnState State = RentalReturnState.Ok, int? AffectedQuantity = null, string? Note = null, bool Block = false);

/// <summary>Gives a contract up before anything was handed out.</summary>
/// <param name="Reason">Why.</param>
/// <param name="Revision">The revision that was read; null does not check.</param>
public sealed record RentalCancelInput(string? Reason = null, long? Revision = null);

/// <summary>Closes a contract whose units are back.</summary>
/// <param name="Revision">The revision that was read; null does not check.</param>
/// <param name="WaiveRent">Closes it although some of its rent, or of the deposit that was kept, stands on no invoice. Without it that is refused: <c>unbilled</c>.</param>
public sealed record RentalCloseInput(long? Revision = null, bool WaiveRent = false);

/// <summary>A change that was made against <paramref name="Revision"/>.</summary>
/// <param name="Revision">The revision that was read; null does not check.</param>
public sealed record RentalRevisionInput(long? Revision = null);

/// <summary>Something that happened to the deposit of a contract.</summary>
public sealed record DepositDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    public RentalDepositKind Kind { get; init; }

    /// <summary>How much; of a deposit that is kept with its tax inside.</summary>
    public decimal Amount { get; init; }

    public DateOnly Date { get; init; }

    /// <summary>How it was paid (cash, transfer).</summary>
    public string? Method { get; init; }

    /// <summary>Why it is kept.</summary>
    public string? Reason { get; init; }

    /// <summary>The tax case a person chose for it when it goes into the next invoice; null when it does not.</summary>
    public string? InvoiceTaxCase { get; init; }

    /// <summary>Whether it stands on an invoice or its draft.</summary>
    public bool IsBilled { get; init; }

    /// <summary>The invoice (or draft) it stands on; null for none, and for who may not read invoices.</summary>
    public Guid? InvoiceId { get; init; }

    /// <summary>Whether somebody took it out of that invoice.</summary>
    public bool IsMissing { get; init; }
}

/// <summary>Money of a deposit that came, went back or is kept.</summary>
public sealed record DepositInput
{
    /// <summary>The id the client chose: one the contract has already is not booked again. Null lets the server choose.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision of the contract the client saw; null does not check.</summary>
    public long? Revision { get; init; }

    public RentalDepositKind Kind { get; init; }

    public decimal Amount { get; init; }

    /// <summary>The day, not after today; null for today.</summary>
    public DateOnly? Date { get; init; }

    public string? Method { get; init; }

    /// <summary>Needed for <see cref="RentalDepositKind.Retained"/>.</summary>
    public string? Reason { get; init; }

    /// <summary>
    /// Puts what is kept into the next invoice draft of the contract with this tax case; null does not. No case is suggested: whether it is compensation or a payment for a service is
    /// for a person to say.
    /// </summary>
    public string? InvoiceTaxCase { get; init; }
}

/// <summary>Days of a line that stand on an invoice or its draft.</summary>
public sealed record RentalBillingDto
{
    /// <summary>The line.</summary>
    public required Guid LineId { get; init; }

    public required string UnitName { get; init; }

    public DateOnly FromDate { get; init; }

    public DateOnly ToDate { get; init; }

    /// <summary>What they cost without tax when the draft was made.</summary>
    public decimal Amount { get; init; }

    public Guid InvoiceId { get; init; }

    /// <summary>The number of the invoice; null while it is a draft.</summary>
    public string? InvoiceNumber { get; init; }

    /// <summary>Whether somebody took them out of that invoice.</summary>
    public bool IsMissing { get; init; }
}

/// <summary>What of a contract can be billed.</summary>
public sealed record RentalDueDto
{
    /// <summary>The contract.</summary>
    public required Guid ContractId { get; init; }

    public required string Number { get; init; }

    public string? ContactName { get; init; }

    public DateOnly Until { get; init; }

    /// <summary>The rent of <see cref="Sections"/> without tax.</summary>
    public decimal Amount { get; init; }

    /// <summary>What was kept of the deposit and goes along, with its tax inside; it waits for the last invoice when some follow (<see cref="Following"/>).</summary>
    public decimal Retained { get; init; }

    /// <summary>The rent without tax that is due as well and needs an invoice of its own after this one, because another tax rate applies to its days; 0 for none.</summary>
    public decimal Following { get; init; }

    public required string Currency { get; init; }

    public IReadOnlyList<RentalSectionDto> Sections { get; init; } = [];
}

/// <summary>Days of a line that can be billed.</summary>
public sealed record RentalSectionDto(Guid LineId, string UnitName, int Quantity, DateOnly FromDate, DateOnly ToDate, decimal Amount);

/// <summary>Bills the rent of a contract.</summary>
/// <param name="Until">What is over on this day is billed; null for today, and for everything once all is back.</param>
/// <param name="Revision">The revision that was read; null does not check.</param>
/// <param name="Again">
/// Bills although another invoice (or draft) names the contract as its reference already, a copy of one that was cancelled for instance. Without it that is refused:
/// <c>invoice_exists</c>.
/// </param>
public sealed record RentalBillInput(DateOnly? Until = null, long? Revision = null, bool Again = false);

/// <summary>The draft the rent stands on.</summary>
/// <param name="Contract">The contract.</param>
/// <param name="InvoiceId">The draft.</param>
/// <param name="Existing">Whether it was there already and nothing new was due.</param>
public sealed record RentalBillResultDto(RentalContractDto Contract, Guid InvoiceId, bool Existing);

/// <summary>What there is to do.</summary>
/// <param name="ReturnsToday">Contracts with something that comes back today.</param>
/// <param name="Late">Contracts with something that should have been back.</param>
/// <param name="HandOutsToday">Contracts with something to hand out today or since before.</param>
/// <param name="Due">Contracts with rent that can be billed.</param>
public sealed record RentalSummaryDto(int ReturnsToday, int Late, int HandOutsToday, int Due);
