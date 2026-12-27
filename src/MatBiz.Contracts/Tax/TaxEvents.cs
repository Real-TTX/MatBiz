using MatBiz.Domain.Datev;

namespace MatBiz.Contracts.Tax;

/// <summary>The events of the module tax, all of version 1.</summary>
public static class TaxEvents
{
    /// <summary>A VAT return was finalized: the first one of a period or a corrected one (<see cref="TaxReturnEvent"/>).</summary>
    public const string ReturnFinalized = "tax.return.finalized";

    /// <summary>An export for DATEV was made (<see cref="DatevExportedEvent"/>).</summary>
    public const string DatevExported = "tax.datev.exported";

    /// <summary>A month was closed for good (<see cref="PeriodLockedEvent"/>).</summary>
    public const string PeriodLocked = "tax.period.locked";
}

/// <summary>A month that was closed for good (S-03).</summary>
/// <param name="Id">The closing.</param>
/// <param name="Year">The year.</param>
/// <param name="Month">The month.</param>
/// <param name="Documents">How many documents were issued in it.</param>
/// <param name="Digest">The digest over them.</param>
public sealed record PeriodLockedEvent(Guid Id, int Year, int Month, int Documents, string Digest);

/// <summary>A VAT return that was finalized.</summary>
public sealed record TaxReturnEvent
{
    /// <summary>The return.</summary>
    public required Guid Id { get; init; }

    /// <summary>The period, <c>2026-11</c> or <c>2026-Q4</c>.</summary>
    public required string Period { get; init; }

    /// <summary>The first day of the period.</summary>
    public DateOnly From { get; init; }

    /// <summary>The last day of the period.</summary>
    public DateOnly To { get; init; }

    /// <summary>0 for the first return of the period, then the number of the correction.</summary>
    public int Sequence { get; init; }

    /// <summary>The year of the form.</summary>
    public int FormYear { get; init; }

    public required string Currency { get; init; }

    /// <summary>The tax the company owes.</summary>
    public decimal OutputTax { get; init; }

    /// <summary>The tax it takes off.</summary>
    public decimal InputTax { get; init; }

    /// <summary>What it pays; negative when it gets money back.</summary>
    public decimal Payable { get; init; }
}

/// <summary>An export for DATEV that was made: what it holds, never the file.</summary>
/// <param name="Id">The export.</param>
/// <param name="From">The first day.</param>
/// <param name="To">The last day.</param>
/// <param name="Sources">What it took.</param>
/// <param name="Records">How many documents and payments.</param>
/// <param name="Bookings">How many bookings.</param>
public sealed record DatevExportedEvent(Guid Id, DateOnly From, DateOnly To, IReadOnlyList<DatevSource> Sources, int Records, int Bookings);
