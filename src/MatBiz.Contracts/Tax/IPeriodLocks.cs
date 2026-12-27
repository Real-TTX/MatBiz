namespace MatBiz.Contracts.Tax;

/// <summary>
/// The months that are closed for good (S-03, module <c>tax</c>). The document core asks for every document that is issued; a module whose bookings are no documents (payments, stock) asks itself, inside
/// the transaction that books (<c>PeriodGuard.HoldAsync</c> of the kernel): a booking dated in a closed month is refused with <c>period_locked</c>. While <c>tax</c> is off the kernel's empty implementation answers: nothing is locked.
/// </summary>
public interface IPeriodLocks
{
    /// <summary>The last day that is locked in the company of the actor; null when nothing is.</summary>
    Task<DateOnly?> LockedUntilAsync(CancellationToken ct = default);

    /// <summary>Whether <paramref name="date"/> lies in a locked month.</summary>
    Task<bool> IsLockedAsync(DateOnly date, CancellationToken ct = default);
}
