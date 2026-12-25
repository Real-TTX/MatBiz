namespace MatBiz.Contracts.Tracking;

/// <summary>
/// The read contract of the module <c>tracking</c> (E-02): how an item is tracked and which numbers a line of a document moved. While the module is off (or not
/// installed) the kernel's empty implementation answers: <see cref="Available"/> is false, nothing is tracked. It works in the company of the actor and asks for
/// no right of the module, the caller checks its own.
/// </summary>
public interface ITrackingReader
{
    /// <summary>Whether the module is on in the company.</summary>
    bool Available { get; }

    /// <summary>How the item is tracked; <see cref="TrackingMode.None"/> for one that is not.</summary>
    Task<TrackingMode> ModeAsync(Guid itemId, CancellationToken ct = default);

    /// <summary>The numbers the stock moved for a line of a document, without those that were taken back; empty while nothing moved.</summary>
    Task<IReadOnlyList<TrackedNumberDto>> NumbersOfLineAsync(Guid documentId, Guid lineId, CancellationToken ct = default);
}

/// <summary>A serial number or a part of a batch.</summary>
/// <param name="Mode">Serial number or batch.</param>
/// <param name="Id">The serial number or the batch.</param>
/// <param name="Number">Its number.</param>
/// <param name="Quantity">How much of it, without a sign.</param>
/// <param name="BestBefore">The best before date of the batch.</param>
public sealed record TrackedNumberDto(TrackingMode Mode, Guid Id, string Number, decimal Quantity, DateOnly? BestBefore);
