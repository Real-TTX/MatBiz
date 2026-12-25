namespace MatBiz.Contracts.Bank;

/// <summary>The events of the module bank, all of version 1.</summary>
public static class BankEvents
{
    /// <summary>A statement file was taken over (<see cref="BankStatementEvent"/>), also when it brought nothing new.</summary>
    public const string StatementImported = "bank.statement.imported";

    /// <summary>A movement was assigned, by a person or by itself (<see cref="BankTransactionEvent"/>); also when only a part of it is.</summary>
    public const string TransactionMatched = "bank.transaction.matched";

    /// <summary>An assignment of a movement was taken back (<see cref="BankTransactionEvent"/>).</summary>
    public const string TransactionUnmatched = "bank.transaction.unmatched";
}

/// <summary>The names other modules and clients use.</summary>
public static class BankNames
{
    /// <summary>The source of the payments the module books.</summary>
    public const string PaymentSource = "bank";

    /// <summary>The kind of record of a movement.</summary>
    public const string TransactionRecord = "bank.transaction";

    /// <summary>The kind of record of an account.</summary>
    public const string AccountRecord = "bank.account";
}

/// <summary>The rights of the module.</summary>
public static class BankRights
{
    /// <summary>Reading accounts and movements.</summary>
    public const string Read = "bank.read";

    /// <summary>Taking over statement files.</summary>
    public const string Import = "bank.import";

    /// <summary>Assigning, taking back, setting aside.</summary>
    public const string Match = "bank.match";

    /// <summary>Creating and changing accounts.</summary>
    public const string Manage = "bank.manage";
}

/// <summary>What <see cref="BankEvents.StatementImported"/> says.</summary>
public sealed record BankStatementEvent
{
    /// <summary>The import.</summary>
    public required Guid ImportId { get; init; }

    public required Guid AccountId { get; init; }

    public BankStatementFormat Source { get; init; }

    public int Total { get; init; }

    public int Added { get; init; }

    public int Duplicates { get; init; }

    /// <summary>The closing balance of the account; null when it is not known.</summary>
    public decimal? Balance { get; init; }

    public DateOnly? BalanceDate { get; init; }

    public required string Currency { get; init; }
}

/// <summary>The state of a movement after a change, never the change. The payments themselves are told by the modules that booked them.</summary>
public sealed record BankTransactionEvent
{
    public required Guid TransactionId { get; init; }

    public required Guid AccountId { get; init; }

    public DateOnly BookingDate { get; init; }

    /// <summary>Signed: money that came in is positive.</summary>
    public decimal Amount { get; init; }

    public required string Currency { get; init; }

    public BankTransactionState State { get; init; }

    /// <summary>What of it is assigned (without a sign).</summary>
    public decimal Assigned { get; init; }

    public bool Automatic { get; init; }

    /// <summary>What it pays now.</summary>
    public IReadOnlyList<BankTransactionEventAllocation> Allocations { get; init; } = [];
}

/// <summary>What a movement pays, in an event.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="DocumentId">The invoice.</param>
/// <param name="DocumentNumber">Its number.</param>
/// <param name="Amount">What of the movement went to it.</param>
/// <param name="PaymentId">The booking at the invoice.</param>
public sealed record BankTransactionEventAllocation(BankItemKind Kind, Guid DocumentId, string? DocumentNumber, decimal Amount, Guid? PaymentId);
