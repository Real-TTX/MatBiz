namespace MatBiz.Contracts.Pos;

/// <summary>
/// The closed shifts of the tills for the bookkeeping (E-11). It works in the company of the actor and checks no right: the caller checks its own. While the module is off the kernel's empty implementation
/// answers: <see cref="Available"/> is false and nothing is found.
/// </summary>
public interface IShiftReader
{
    /// <summary>Whether the module is on in the company.</summary>
    bool Available { get; }

    /// <summary>The shifts closed in a time, as their closing wrote them down, the first closed first.</summary>
    /// <param name="fromUtc">From when on (UTC).</param>
    /// <param name="beforeUtc">Until before when (UTC).</param>
    /// <param name="ct">The cancellation.</param>
    Task<IReadOnlyList<PosShiftReportDto>> ClosedAsync(DateTime fromUtc, DateTime beforeUtc, CancellationToken ct = default);

    /// <summary>One of them; null for one that is open or not there.</summary>
    Task<PosShiftReportDto?> FindClosedAsync(Guid id, CancellationToken ct = default);
}
