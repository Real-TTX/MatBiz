using MatBiz.Kernel.Data;

namespace MatBiz.Kernel.Numbers;

/// <summary>
/// The one service that hands out numbers (invoices, quotes, orders, contacts, items …), in the company of <c>IBizHost.Actor</c>. A number is
/// taken with a single statement in the caller's transaction: two records saved at the same moment never get the same number, the second
/// waits until the first transaction ends, and a transaction that fails gives its number back. Gapless per range and period.
/// </summary>
public interface INumbers
{
    /// <summary>
    /// Takes the next number of <paramref name="range"/> for <paramref name="date"/> (the date decides the period of a pattern with the year or
    /// the month) on the connection and in the open transaction of <paramref name="db"/>, the context the caller saves its record with.
    /// A number that is already in use (<see cref="INumberUsage"/>) is skipped, at most 1000 times.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="db"/> has no open transaction (a failed save would not give the number back).</exception>
    /// <exception cref="MatBiz.Contracts.BizException"><c>no_company</c>, <c>not_found</c> (no such range is on in the company), <c>numbers_in_use</c>.</exception>
    Task<string> NextAsync(BizDbContext db, string range, DateOnly date, CancellationToken ct = default);

    /// <summary>The same as <see cref="NextAsync"/> with how the number was counted, for a record that keeps it: a pattern may change, the counter of a number does not.</summary>
    /// <exception cref="InvalidOperationException">As <see cref="NextAsync"/>.</exception>
    /// <exception cref="MatBiz.Contracts.BizException">As <see cref="NextAsync"/>.</exception>
    Task<TakenNumber> TakeAsync(BizDbContext db, string range, DateOnly date, CancellationToken ct = default);

    /// <summary>The number <see cref="NextAsync"/> would give now for <paramref name="date"/>, without taking it (the draft of a record).</summary>
    /// <exception cref="MatBiz.Contracts.BizException"><c>no_company</c>, <c>not_found</c>.</exception>
    Task<string> PeekAsync(string range, DateOnly date, CancellationToken ct = default);
}

/// <summary>A number that was taken, and how it was counted.</summary>
/// <param name="Number">The number.</param>
/// <param name="Counter">The counter it was made of.</param>
/// <param name="Period">The period in which that counter counts (<c>2026</c>, <c>2026-10</c>); empty for one that never starts again.</param>
public sealed record TakenNumber(string Number, long Counter, string Period);

/// <summary>
/// The seam of the module that owns a range: whether numbers are on a record already (typed by hand, left by an earlier pattern). Register it
/// with <c>services.AddNumberUsage&lt;T&gt;()</c> (scoped, so it may read the module's context of the same call). Without it, a range never
/// skips a number and never goes back.
/// </summary>
public interface INumberUsage
{
    /// <summary>The key of the range it answers for (<c>contacts.contact</c>).</summary>
    string Range { get; }

    /// <summary>Whether a record carries one of <paramref name="numbers"/>; deleted records count too (their numbers are on old documents).</summary>
    Task<bool> AnyInUseAsync(IReadOnlyList<string> numbers, CancellationToken ct);
}
