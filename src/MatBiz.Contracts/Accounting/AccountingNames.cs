using MatBiz.Domain.Accounting;

namespace MatBiz.Contracts.Accounting;

/// <summary>The names of the module <c>accounting</c> (E-11) others speak about.</summary>
public static class AccountingNames
{
    /// <summary>The kind of record of an entry of the journal.</summary>
    public const string Entry = "accounting.entry";

    /// <summary>The kind of record of an account.</summary>
    public const string Account = "accounting.account";
}

/// <summary>The rights of the module. The books show wages and the result of the company: no default role below a manager has any of them.</summary>
public static class AccountingRights
{
    /// <summary>Seeing the journal, the accounts and the reports.</summary>
    public const string Read = "accounting.read";

    /// <summary>Booking by hand, undoing entries and settling what is not booked.</summary>
    public const string Book = "accounting.book";

    /// <summary>Setting the books up and changing accounts.</summary>
    public const string Manage = "accounting.manage";

    /// <summary>Closing months for good.</summary>
    public const string Close = "accounting.close";

    /// <summary>Taking journal and reports out as files.</summary>
    public const string Export = "accounting.export";
}

/// <summary>The events of the module. Whoever may not read the books (<see cref="AccountingRights.Read"/>) does not see them.</summary>
public static class AccountingEvents
{
    /// <summary>An entry was booked, by hand, from a record or to undo another one (<see cref="JournalEntryEvent"/>).</summary>
    public const string EntryPosted = "accounting.entry.posted";

    /// <summary>The books of a month were closed for good (<see cref="BooksClosedEvent"/>).</summary>
    public const string PeriodClosed = "accounting.period.closed";
}

/// <summary>What <see cref="AccountingEvents.EntryPosted"/> says.</summary>
public sealed record JournalEntryEvent
{
    public required Guid Id { get; init; }

    public required string Number { get; init; }

    public DateOnly EntryDate { get; init; }

    public string Text { get; init; } = string.Empty;

    public EntrySource Source { get; init; }

    /// <summary>The kind of the record it was made of; null for one by hand.</summary>
    public string? ReferenceType { get; init; }

    public Guid? ReferenceId { get; init; }

    public string? ReferenceLabel { get; init; }

    /// <summary>The entry it undoes; null for none.</summary>
    public Guid? ReversesId { get; init; }

    /// <summary>The sum of either side.</summary>
    public decimal Total { get; init; }

    public string Currency { get; init; } = string.Empty;
}

/// <summary>What <see cref="AccountingEvents.PeriodClosed"/> says.</summary>
/// <param name="Year">The year.</param>
/// <param name="Month">The month.</param>
/// <param name="Until">Its last day: nothing is booked until then any more.</param>
public sealed record BooksClosedEvent(int Year, int Month, DateOnly Until);
