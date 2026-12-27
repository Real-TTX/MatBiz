using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Tax;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBiz.Kernel.Data;

/// <summary>
/// Keeps a booking and the closing of its month apart (S-03). Whoever books with a date asks here inside the transaction that books: until it ends the month cannot be closed, and once the month is
/// closed the answer is no. The hold belongs to the month, so closing November never holds up who books in December.
/// </summary>
public static class PeriodGuard
{
    /// <summary>The code of a booking that is refused because its month is closed.</summary>
    public const string Locked = "period_locked";

    /// <summary>How long the closing of a month waits for the bookings in it.</summary>
    private const string Patience = "10s";

    /// <summary>Holds the month of <paramref name="day"/> for the running transaction of <paramref name="db"/>.</summary>
    /// <param name="locks">The closed months.</param>
    /// <param name="db">The context whose transaction books.</param>
    /// <param name="day">The day of the booking.</param>
    /// <param name="ct">The cancellation.</param>
    /// <returns>Whether the month is open: false when it is closed and nothing may be booked in it.</returns>
    /// <exception cref="InvalidOperationException">There is no transaction: the hold would be gone at once.</exception>
    public static async Task<bool> HoldAsync(this IPeriodLocks locks, BizDbContext db, DateOnly day, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(locks);
        ArgumentNullException.ThrowIfNull(db);
        await db.HoldKeyAsync(KeyOf(day), shared: true, ct);
        return !await locks.IsLockedAsync(day, ct);
    }

    /// <summary>
    /// Holds the month of <paramref name="day"/> alone, for the one who closes it: every booking in it is over, and the next one waits for the answer. It does not wait for ever, for a booking that
    /// works over several connections could wait for it in turn.
    /// </summary>
    /// <exception cref="BizException"><c>busy</c>: somebody books in the month right now.</exception>
    public static async Task CloseAsync(BizDbContext db, DateOnly day, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        await db.Database.ExecuteSqlAsync($"SELECT set_config('lock_timeout', {Patience}, true)", ct);
        try
        {
            await db.HoldKeyAsync(KeyOf(day), shared: false, ct);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            throw new BizException("busy", "kernel.Error.PeriodBusy");
        }

        await db.Database.ExecuteSqlAsync($"SELECT set_config('lock_timeout', '0', true)", ct);
    }

    /// <summary>The key of the month of <paramref name="day"/> (<see cref="BizDbContext.HoldKeyAsync"/>).</summary>
    internal static string KeyOf(DateOnly day) => "period:" + day.ToString("yyyy-MM", CultureInfo.InvariantCulture);
}
