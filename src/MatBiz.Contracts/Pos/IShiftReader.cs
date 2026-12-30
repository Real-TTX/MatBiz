namespace MatBiz.Contracts.Pos;

/// <summary>What a shift sold in one month of the company, in its time.</summary>
/// <param name="LastSale">The day of its last receipt in the month.</param>
/// <param name="Total">What was sold, less what was cancelled.</param>
/// <param name="Rounding">What rounding to the coins of the country added.</param>
/// <param name="Payments">What was paid per method.</param>
/// <param name="Taxes">What was sold per tax case and rate.</param>
public sealed record PosShiftMonthDto(DateOnly LastSale, decimal Total, decimal Rounding, IReadOnlyList<PosTenderSumDto> Payments, IReadOnlyList<PosTaxDto> Taxes);

/// <summary>A closed shift for the bookkeeping.</summary>
/// <param name="Report">What its closing wrote down.</param>
/// <param name="Months">What it sold month by month, the first one first, when it sold in another month than the one it was closed in; empty for every other shift.</param>
public sealed record PosClosedShiftDto(PosShiftReportDto Report, IReadOnlyList<PosShiftMonthDto> Months);

/// <summary>
/// The closed shifts of the tills for the bookkeeping (E-11). It works in the company of the actor and checks no right: the caller checks its own. While the module is off the kernel's empty implementation
/// answers: <see cref="Available"/> is false and nothing is found.
/// </summary>
public interface IShiftReader
{
    /// <summary>Whether the module is on in the company.</summary>
    bool Available { get; }

    /// <summary>The closed shifts that were closed or sold something in a time, as their closing wrote them down, the first closed first.</summary>
    /// <param name="fromUtc">From when on (UTC).</param>
    /// <param name="beforeUtc">Until before when (UTC).</param>
    /// <param name="ct">The cancellation.</param>
    Task<IReadOnlyList<PosClosedShiftDto>> ClosedAsync(DateTime fromUtc, DateTime beforeUtc, CancellationToken ct = default);

    /// <summary>One of them; null for one that is open or not there.</summary>
    Task<PosClosedShiftDto?> FindClosedAsync(Guid id, CancellationToken ct = default);

    /// <summary>Whether a shift that is still open sold something in a time; practice does not count.</summary>
    Task<bool> OpenSoldAsync(DateTime fromUtc, DateTime beforeUtc, CancellationToken ct = default);
}
