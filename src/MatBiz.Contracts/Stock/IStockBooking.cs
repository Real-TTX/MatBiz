using System.Text.Json;

namespace MatBiz.Contracts.Stock;

/// <summary>
/// The write contract of the module <c>stock</c>: other modules (production, service, point of sale, rental) book goods in and out for what
/// happened with them. It asks for no right: the module that calls answers for who may do what leads here. While the module is off
/// <see cref="Available"/> is false and nothing is booked.
/// </summary>
public interface IStockBooking
{
    /// <summary>Whether the module is on in the company.</summary>
    bool Available { get; }

    /// <summary>
    /// Books <paramref name="lines"/> in one transaction, all or nothing, exactly once: a second call with the same source and the same
    /// <paramref name="key"/> books nothing, also when both come at the same moment. Lines of items the stock keeps no count of (services) are left
    /// out.
    /// </summary>
    /// <param name="source">Where the goods come from or go to.</param>
    /// <param name="key">What makes the booking unique for its source: the id of the event, or a step (<c>out</c>, <c>return-2</c>); 1 to 100 characters.</param>
    /// <param name="lines">The lines; the same item may come twice (two serial numbers).</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>unknown_item</c>, <c>unknown_location</c> (also one of another company), <c>quantity</c>,
    /// <c>below_zero</c> (only without <see cref="StockSource.AllowNegative"/>).</exception>
    Task<StockBookingResult> BookAsync(StockSource source, string key, IReadOnlyList<StockBookingLine> lines, CancellationToken ct = default);
}

/// <summary>Where a booking comes from.</summary>
/// <param name="ReferenceType">The kind of record (<c>production.order</c>); its page is linked in the journal.</param>
/// <param name="ReferenceId">The record.</param>
/// <param name="ReferenceLabel">What the journal shows for it (<c>FA-2026-0007</c>).</param>
public sealed record StockSource(string ReferenceType, Guid ReferenceId, string? ReferenceLabel = null)
{
    /// <summary>The day of the movements; null for today.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>The location; null for the default one.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>Whether a location may fall below zero: what happened, happened (the default).</summary>
    public bool AllowNegative { get; init; } = true;
}

/// <summary>A line of a booking.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Quantity">What comes in (positive) or goes out (negative).</param>
/// <param name="UnitCost">What a unit of a receipt cost (net); it moves the average. Null leaves it.</param>
/// <param name="Extensions">The data of the extensions of the line (K-13), by the id of the extension: kept with the movement.</param>
public sealed record StockBookingLine(Guid ItemId, decimal Quantity, decimal? UnitCost = null, IReadOnlyDictionary<string, JsonElement>? Extensions = null)
{
    /// <summary>The location of this line; null for the one of the source.</summary>
    public Guid? LocationId { get; init; }

    public string? Note { get; init; }
}

/// <summary>What <see cref="IStockBooking.BookAsync"/> did.</summary>
/// <param name="Booked">False when the same source and key were booked before: nothing happened.</param>
/// <param name="MovementIds">The movements, in the order of the lines (without those left out); empty when nothing was booked.</param>
public sealed record StockBookingResult(bool Booked, IReadOnlyList<Guid> MovementIds);
