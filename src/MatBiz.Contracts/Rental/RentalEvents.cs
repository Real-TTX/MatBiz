using MatBiz.Domain.Rental;

namespace MatBiz.Contracts.Rental;

/// <summary>The events of the module rental, all of version 1. None says who the customer is by name, or why something was given up.</summary>
public static class RentalEvents
{
    /// <summary>The units of a contract are held for its days (<see cref="RentalContractEvent"/>).</summary>
    public const string Reserved = "rental.contract.reserved";

    /// <summary>Units of a contract were handed out (<see cref="RentalContractEvent"/>).</summary>
    public const string HandedOut = "rental.contract.handed-out";

    /// <summary>Units of a contract came back (<see cref="RentalContractEvent"/>).</summary>
    public const string Returned = "rental.contract.returned";

    /// <summary>Rent of a contract became the draft of an invoice (<see cref="RentalBilledEvent"/>).</summary>
    public const string Billed = "rental.contract.billed";
}

/// <summary>The names other modules and clients use.</summary>
public static class RentalNames
{
    /// <summary>The kind of record of a contract; also the reference of its movements in the stock.</summary>
    public const string ContractRecord = "rental.contract";

    /// <summary>The kind of record of a unit.</summary>
    public const string UnitRecord = "rental.unit";
}

/// <summary>A contract as it is after what happened.</summary>
public sealed record RentalContractEvent
{
    public required Guid Id { get; init; }

    public required string Number { get; init; }

    public RentalStatus Status { get; init; }

    /// <summary>The customer (a contact).</summary>
    public Guid ContactId { get; init; }

    public DateOnly FromDate { get; init; }

    public DateOnly ToDate { get; init; }

    public IReadOnlyList<RentalEventLine> Lines { get; init; } = [];
}

/// <summary>A line of a <see cref="RentalContractEvent"/>.</summary>
/// <param name="Id">The line.</param>
/// <param name="UnitId">The unit.</param>
/// <param name="UnitNumber">Its number.</param>
/// <param name="Quantity">How many pieces.</param>
/// <param name="FromDate">The first day.</param>
/// <param name="ToDate">The last day.</param>
/// <param name="HandedOutOn">The day it was handed out; null while it was not.</param>
/// <param name="ReturnedOn">The day it came back; null while it did not.</param>
/// <param name="ReturnState">How it came back.</param>
public sealed record RentalEventLine(
    Guid Id, Guid UnitId, string UnitNumber, int Quantity, DateOnly FromDate, DateOnly ToDate, DateOnly? HandedOutOn, DateOnly? ReturnedOn, RentalReturnState? ReturnState);

/// <summary>Rent that became the draft of an invoice.</summary>
public sealed record RentalBilledEvent
{
    /// <summary>The contract.</summary>
    public required Guid Id { get; init; }

    public required string Number { get; init; }

    public Guid ContactId { get; init; }

    /// <summary>The draft.</summary>
    public Guid InvoiceId { get; init; }

    /// <summary>The first day that was billed; null when only something kept of the deposit was.</summary>
    public DateOnly? FromDate { get; init; }

    /// <summary>The last day that was billed.</summary>
    public DateOnly? ToDate { get; init; }

    /// <summary>The rent on it without tax.</summary>
    public decimal Amount { get; init; }

    public required string Currency { get; init; }
}
